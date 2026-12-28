namespace Prosvet.Platform;

/// <summary>
/// Replaces a folder with a staged copy using sibling .new / .old folders.
/// The old folder is restored if the new one cannot be moved into place.
/// </summary>
public static class FolderSwap
{
    public const string VersionMarker = ".prosvet-version";

    public static void Recover(string target) => Recover(target, Directory.Move, DeleteDirectory);

    public static string CreateStaging(string target)
    {
        Recover(target);
        var newPath = target + ".new";
        if (Directory.Exists(newPath)) DeleteDirectory(newPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.CreateDirectory(newPath);
        return newPath;
    }

    public static void Commit(string target, bool preserveUserLists) =>
        Commit(target, preserveUserLists, Directory.Move, DeleteDirectory, CopyUserLists);

    internal static void Recover(string target, Action<string, string> move, Action<string> deleteDirectory)
    {
        var oldPath = target + ".old";
        var newPath = target + ".new";
        var hasTarget = Directory.Exists(target);
        var hasOld = Directory.Exists(oldPath);
        var hasNew = Directory.Exists(newPath);

        if (!hasTarget)
        {
            if (hasOld)
            {
                // The swap stopped after the old folder was moved away: put it back.
                if (hasNew) deleteDirectory(newPath);
                move(oldPath, target);
            }
            else if (hasNew)
            {
                // No old folder exists, so the staging copy is unverified and can be dropped.
                deleteDirectory(newPath);
            }
            return;
        }

        if (hasOld) deleteDirectory(oldPath);
        if (hasNew) deleteDirectory(newPath);
    }

    internal static void Commit(string target, bool preserveUserLists, Action<string, string> move,
        Action<string> deleteDirectory, Action<string, string> preserveLists)
    {
        var newPath = target + ".new";
        var oldPath = target + ".old";
        if (!Directory.Exists(target))
        {
            if (Directory.Exists(oldPath)) move(oldPath, target);
        }
        else if (Directory.Exists(oldPath))
        {
            deleteDirectory(oldPath);
        }
        if (!Directory.Exists(newPath))
            throw new DirectoryNotFoundException($"Staging folder '{newPath}' does not exist.");

        var hadOld = Directory.Exists(target);
        if (hadOld)
        {
            if (preserveUserLists) preserveLists(target, newPath);
            move(target, oldPath);
        }

        try
        {
            move(newPath, target);
        }
        catch
        {
            if (hadOld && Directory.Exists(oldPath) && !Directory.Exists(target))
            {
                try
                {
                    move(oldPath, target);
                }
                catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException)
                {
                    // The old copy stays as <name>.old and Recover puts it back on the next run.
                }
            }
            throw;
        }

        if (hadOld && Directory.Exists(oldPath))
        {
            try
            {
                deleteDirectory(oldPath);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                // A leftover old copy is harmless; Recover removes it on the next run.
            }
        }
    }

    public static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
        }
        Directory.Delete(path, recursive: true);
    }

    private static void CopyUserLists(string oldRoot, string newRoot)
    {
        var oldLists = Path.Combine(oldRoot, "lists");
        if (!Directory.Exists(oldLists)) return;

        var userLists = Directory.GetFiles(oldLists, "*-user.txt", SearchOption.TopDirectoryOnly);
        if (userLists.Length == 0) return;

        var newLists = Path.Combine(newRoot, "lists");
        Directory.CreateDirectory(newLists);
        foreach (var file in userLists)
            File.Copy(file, Path.Combine(newLists, Path.GetFileName(file)), overwrite: true);
    }
}

internal static class FileTree
{
    public static void CopyDirectory(string source, string destination, CancellationToken ct = default)
    {
        if (!Directory.Exists(source))
            throw new DirectoryNotFoundException($"Folder '{source}' does not exist.");
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, directory);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}

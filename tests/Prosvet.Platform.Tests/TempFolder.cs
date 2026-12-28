using Prosvet.Platform;

namespace Prosvet.Platform.Tests;

internal sealed class TempFolder : IDisposable
{
    public string Root { get; }

    public TempFolder()
    {
        Root = Path.Combine(Path.GetTempPath(), "ProsvetPlatformTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Write(string relativePath, string content)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public string Dir(string relativePath)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try
        {
            FolderSwap.DeleteDirectory(Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of the test's own temp folder.
        }
    }
}

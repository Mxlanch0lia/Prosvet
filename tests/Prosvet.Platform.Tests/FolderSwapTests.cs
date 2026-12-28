namespace Prosvet.Platform.Tests;

public sealed class FolderSwapTests
{
    [Fact]
    public void Commit_ReplacesFolderAndRemovesOldAndNew()
    {
        using var temp = new TempFolder();
        var target = temp.Dir("zapret");
        File.WriteAllText(Path.Combine(target, "old.txt"), "old");
        var staging = FolderSwap.CreateStaging(target);
        File.WriteAllText(Path.Combine(staging, "new.txt"), "new");

        FolderSwap.Commit(target, preserveUserLists: false);

        Assert.True(File.Exists(Path.Combine(target, "new.txt")));
        Assert.False(File.Exists(Path.Combine(target, "old.txt")));
        Assert.False(Directory.Exists(target + ".old"));
        Assert.False(Directory.Exists(target + ".new"));
    }

    [Fact]
    public void Commit_RollsBackWhenNewFolderCannotBeMovedIntoPlace()
    {
        using var temp = new TempFolder();
        var target = temp.Dir("zapret");
        File.WriteAllText(Path.Combine(target, "old.txt"), "old");
        var staging = FolderSwap.CreateStaging(target);
        File.WriteAllText(Path.Combine(staging, "new.txt"), "new");

        var moveCount = 0;
        Action<string, string> failingMove = (from, to) =>
        {
            moveCount++;
            if (moveCount == 2) throw new IOException("simulated move failure");
            Directory.Move(from, to);
        };

        var error = Assert.Throws<IOException>(() =>
            FolderSwap.Commit(target, preserveUserLists: false, failingMove, FolderSwap.DeleteDirectory,
                (_, _) => { }));

        Assert.Contains("simulated move failure", error.Message);
        Assert.True(File.Exists(Path.Combine(target, "old.txt")));
        Assert.False(File.Exists(Path.Combine(target, "new.txt")));
        Assert.True(File.Exists(Path.Combine(staging, "new.txt")));
        Assert.False(Directory.Exists(target + ".old"));
    }

    [Fact]
    public void Commit_KeepsUserListsOnUpgrade()
    {
        using var temp = new TempFolder();
        var target = temp.Dir("zapret");
        temp.Write("zapret/lists/list-general.txt", "old default");
        temp.Write("zapret/lists/list-general-user.txt", "my-site.ru");
        temp.Write("zapret/lists/ipset-exclude-user.txt", "203.0.113.113/32");
        var staging = FolderSwap.CreateStaging(target);
        temp.Write("zapret.new/lists/list-general.txt", "new default");
        temp.Write("zapret.new/general.bat", "new general");

        FolderSwap.Commit(target, preserveUserLists: true);

        Assert.Equal("new default", File.ReadAllText(Path.Combine(target, "lists", "list-general.txt")));
        Assert.Equal("my-site.ru",
            File.ReadAllText(Path.Combine(target, "lists", "list-general-user.txt")));
        Assert.Equal("203.0.113.113/32",
            File.ReadAllText(Path.Combine(target, "lists", "ipset-exclude-user.txt")));
        Assert.True(File.Exists(Path.Combine(target, "general.bat")));
    }

    [Fact]
    public void Recover_RestoresOldFolderWhenTargetIsMissing()
    {
        using var temp = new TempFolder();
        var target = Path.Combine(temp.Root, "zapret");
        temp.Write("zapret.old/old.txt", "old");
        temp.Write("zapret.new/stale.txt", "stale");

        FolderSwap.Recover(target);

        Assert.True(File.Exists(Path.Combine(target, "old.txt")));
        Assert.False(File.Exists(Path.Combine(target, "stale.txt")));
        Assert.False(Directory.Exists(target + ".old"));
        Assert.False(Directory.Exists(target + ".new"));
    }

    [Fact]
    public void Recover_RemovesLeftoversWhenTargetExists()
    {
        using var temp = new TempFolder();
        var target = temp.Dir("zapret");
        temp.Write("zapret/current.txt", "current");
        temp.Write("zapret.old/old.txt", "old");
        temp.Write("zapret.new/new.txt", "new");

        FolderSwap.Recover(target);

        Assert.True(File.Exists(Path.Combine(target, "current.txt")));
        Assert.False(Directory.Exists(target + ".old"));
        Assert.False(Directory.Exists(target + ".new"));
    }
}

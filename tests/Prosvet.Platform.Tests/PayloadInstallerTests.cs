using Prosvet.Core;
using Prosvet.Platform;

namespace Prosvet.Platform.Tests;

public sealed class PayloadInstallerTests
{
    [Fact]
    public async Task EnsureAsync_CopiesBothPartsAndWritesMarkers()
    {
        using var temp = new TempFolder();
        var bundle = CreateBundle(temp, "1.0.0", "1.12.0");
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        var installer = new PayloadInstaller(paths, bundle);

        await installer.EnsureAsync();

        Assert.Equal("1.0.0", File.ReadAllText(Path.Combine(paths.Zapret, ".prosvet-version")));
        Assert.Equal("1.12.0", File.ReadAllText(Path.Combine(paths.Telegram, ".prosvet-version")));
        Assert.True(File.Exists(Path.Combine(paths.Zapret, "general.bat")));
        Assert.True(File.Exists(Path.Combine(paths.Telegram, "python.exe")));
        Assert.False(Directory.Exists(paths.Zapret + ".new"));
        Assert.False(Directory.Exists(paths.Zapret + ".old"));
        Assert.False(Directory.Exists(paths.Telegram + ".new"));
    }

    [Fact]
    public async Task EnsureAsync_UpgradeReplacesFilesButKeepsUserLists()
    {
        using var temp = new TempFolder();
        var bundle = CreateBundle(temp, "1.0.0", "1.12.0");
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        await new PayloadInstaller(paths, bundle).EnsureAsync();
        temp.Write("data/zapret/lists/list-general-user.txt", "my-site.ru");
        temp.Write("data/zapret/lists/list-exclude-user.txt", "other-site.ru");

        File.WriteAllText(Path.Combine(bundle, "zapret", "general.bat"), "new general");
        File.WriteAllText(Path.Combine(bundle, "zapret", "lists", "list-general.txt"), "new default list");
        File.WriteAllText(Path.Combine(bundle, "versions.json"),
            "{\"zapret\":\"2.0.0\",\"telegram\":\"1.12.0\"}");

        await new PayloadInstaller(paths, bundle).EnsureAsync();

        Assert.Equal("2.0.0", File.ReadAllText(Path.Combine(paths.Zapret, ".prosvet-version")));
        Assert.Equal("new general", File.ReadAllText(Path.Combine(paths.Zapret, "general.bat")));
        Assert.Equal("new default list",
            File.ReadAllText(Path.Combine(paths.Zapret, "lists", "list-general.txt")));
        Assert.Equal("my-site.ru",
            File.ReadAllText(Path.Combine(paths.Zapret, "lists", "list-general-user.txt")));
        Assert.Equal("other-site.ru",
            File.ReadAllText(Path.Combine(paths.Zapret, "lists", "list-exclude-user.txt")));
        Assert.False(Directory.Exists(paths.Zapret + ".old"));
    }

    [Fact]
    public async Task EnsureAsync_NeverDowngradesNewerInstalledZapret()
    {
        using var temp = new TempFolder();
        var bundle = CreateBundle(temp, "2.0.0", "1.12.0");
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        await new PayloadInstaller(paths, bundle).EnsureAsync();

        File.WriteAllText(Path.Combine(bundle, "zapret", "general.bat"), "downgraded");
        File.WriteAllText(Path.Combine(bundle, "versions.json"),
            "{\"zapret\":\"1.0.0\",\"telegram\":\"1.12.0\"}");
        await new PayloadInstaller(paths, bundle).EnsureAsync();

        Assert.Equal("2.0.0", File.ReadAllText(Path.Combine(paths.Zapret, ".prosvet-version")));
        Assert.Equal("general", File.ReadAllText(Path.Combine(paths.Zapret, "general.bat")));
    }

    [Fact]
    public async Task EnsureAsync_MissingBundleThrowsUserFacingException()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        var installer = new PayloadInstaller(paths, Path.Combine(temp.Root, "no-payload"));

        var error = await Assert.ThrowsAsync<UserFacingException>(() => installer.EnsureAsync());

        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task EnsureAsync_RecoversInterruptedSwapBeforeCheckingVersions()
    {
        using var temp = new TempFolder();
        var bundle = CreateBundle(temp, "1.0.0", "1.12.0");
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        temp.Write("data/zapret.old/.prosvet-version", "1.0.0");
        temp.Write("data/zapret.old/general.bat", "restored old");

        await new PayloadInstaller(paths, bundle).EnsureAsync();

        Assert.True(File.Exists(Path.Combine(paths.Zapret, "general.bat")));
        Assert.Equal("restored old", File.ReadAllText(Path.Combine(paths.Zapret, "general.bat")));
        Assert.False(Directory.Exists(paths.Zapret + ".old"));
    }

    [Fact]
    public async Task EnsureAsync_RestoresFilesRemovedByAntivirus()
    {
        using var temp = new TempFolder();
        var bundle = CreateBundle(temp, "2.0.0", "1.12.0");
        foreach (var name in new[] { "winws2.exe", "WinDivert64.sys", "WinDivert.dll", "cygwin1.dll" })
            temp.Write($"payload/zapret/bin/{name}", name);
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        await new PayloadInstaller(paths, bundle).EnsureAsync();
        temp.Write("data/zapret/lists/list-general-user.txt", "my-site.ru");
        var engine = Path.Combine(paths.Zapret, "bin", "winws2.exe");
        File.Delete(engine);

        await new PayloadInstaller(paths, bundle).EnsureAsync();

        Assert.True(File.Exists(engine));
        Assert.Equal("my-site.ru", File.ReadAllText(Path.Combine(paths.Zapret, "lists", "list-general-user.txt")));
    }

    private static string CreateBundle(TempFolder temp, string zapretVersion, string telegramVersion)
    {
        var bundle = temp.Dir("payload");
        temp.Write("payload/versions.json",
            $"{{\"zapret\":\"{zapretVersion}\",\"telegram\":\"{telegramVersion}\"}}");
        temp.Write("payload/zapret/general.bat", "general");
        temp.Write("payload/zapret/lists/list-general.txt", "default list");
        temp.Write("payload/telegram/python.exe", "fake python");
        temp.Write("payload/telegram/app/proxy/__init__.py", string.Empty);
        return bundle;
    }
}

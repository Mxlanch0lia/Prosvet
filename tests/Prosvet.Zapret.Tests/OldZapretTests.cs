using System.Text;
using Prosvet.Core;

namespace Prosvet.Zapret.Tests;

public sealed class OldZapretTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\zapret\\bin\\winws2.exe\" --chdir \"C:\\zapret\"", "C:\\Program Files\\zapret\\bin\\winws2.exe")]
    [InlineData("C:\\Program Files\\zapret\\bin\\winws2.exe --chdir C:\\zapret", "C:\\Program Files\\zapret\\bin\\winws2.exe")]
    [InlineData("C:\\zapret\\bin\\winws.exe --wf-tcp=80,443", "C:\\zapret\\bin\\winws.exe")]
    [InlineData("\"C:\\Users\\Иван\\zapret\\bin\\winws2.exe\" --chdir x", "C:\\Users\\Иван\\zapret\\bin\\winws2.exe")]
    [InlineData("C:\\Users\\Иван\\zapret\\bin\\winws2.exe --chdir x", "C:\\Users\\Иван\\zapret\\bin\\winws2.exe")]
    [InlineData("  \"C:\\zapret\\bin\\winws2.exe\"  ", "C:\\zapret\\bin\\winws2.exe")]
    [InlineData("%SystemRoot%\\zapret\\bin\\winws2.exe --chdir x", "%SystemRoot%\\zapret\\bin\\winws2.exe")]
    public void ParseExePathReadsQuotedAndUnquotedPaths(string imagePath, string expected)
    {
        var expanded = Environment.ExpandEnvironmentVariables(expected);

        Assert.Equal(expanded, OldZapretFinder.ParseExePath(imagePath));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"C:\\zapret\\bin\\winws2.exe --chdir x")]
    [InlineData("\"\"")]
    [InlineData("--chdir C:\\zapret")]
    [InlineData("C:\\zapret\\bin\\winws2.exe.bak --chdir x")]
    [InlineData("C:\\zapret\\bin\\other.exe --chdir x")]
    public void ParseExePathReturnsNullForBrokenInput(string? imagePath)
    {
        Assert.Null(OldZapretFinder.ParseExePath(imagePath));
    }

    [Fact]
    public void ReadNormalizesStrategyForV2()
    {
        using var temp = new TempDir();

        Assert.Equal("general", OldZapretFinder.Read(temp.Path, "winws2.exe", "  general.bat ", false).Strategy);
        Assert.Equal("general", OldZapretFinder.Read(temp.Path, "winws2.exe", "general.BAT", false).Strategy);
        Assert.Equal("general (ALT2)", OldZapretFinder.Read(temp.Path, "winws2.exe", " general (ALT2).bat", false).Strategy);
        Assert.Equal("general", OldZapretFinder.Read(temp.Path, "WINWS2.EXE", "general", false).Strategy);
        Assert.Equal(new string('a', 100),
            OldZapretFinder.Read(temp.Path, "winws2.exe", new string('a', 100), false).Strategy);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".bat")]
    [InlineData(" .bat ")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a:b")]
    [InlineData("a*b")]
    [InlineData("a?b")]
    public void ReadRejectsBadStrategy(string? strategy)
    {
        using var temp = new TempDir();

        Assert.Null(OldZapretFinder.Read(temp.Path, "winws2.exe", strategy, false).Strategy);
    }

    [Fact]
    public void ReadRejectsTooLongStrategy()
    {
        using var temp = new TempDir();

        Assert.Null(OldZapretFinder.Read(temp.Path, "winws2.exe", new string('a', 101), false).Strategy);
        Assert.Null(OldZapretFinder.Read(temp.Path, "winws2.exe", new string('a', 101) + ".bat", false).Strategy);
        Assert.Equal(new string('a', 100),
            OldZapretFinder.Read(temp.Path, "winws2.exe", new string('a', 100) + ".bat", false).Strategy);
    }

    [Fact]
    public void ReadMissingFilesUsesDefaults()
    {
        using var temp = new TempDir();

        var old = OldZapretFinder.Read(temp.Path, "winws2.exe", "general.bat", true);

        Assert.Equal(new OldZapret("general", GameMode.Off, null, [], true), old);
    }

    [Fact]
    public void ReadV1IgnoresStrategyAndYouTubeModeButKeepsGamesAndSites()
    {
        using var temp = new TempDir();
        Write(temp.Path, Path.Combine("utils", "game_filter.enabled"), "mode=all\r\n");
        Write(temp.Path, Path.Combine("utils", "youtube_ws.enabled"), "mode=ws-fake\r\n");
        Write(temp.Path, Path.Combine("lists", "list-general-user.txt"), "site.ru\r\n");

        var old = OldZapretFinder.Read(temp.Path, "winws.exe", "general.bat", false);

        Assert.Null(old.Strategy);
        Assert.Null(old.YouTubeMode);
        Assert.Equal(GameMode.On, old.Games);
        Assert.Equal(["site.ru"], old.Sites);
        Assert.False(old.StartsWithWindows);
    }

    [Theory]
    [InlineData("mode=all\r\ntcp=1024-65535\r\nudp=1024-65535\r\n", GameMode.On)]
    [InlineData("mode=tcp\r\ntcp=1024-65535\r\n", GameMode.On)]
    [InlineData("mode=udp\r\n", GameMode.On)]
    [InlineData("mode=ALL", GameMode.On)]
    [InlineData(" mode = tcp ", GameMode.On)]
    [InlineData("mode=disabled\r\ntcp=1024-65535\r\nudp=1024-65535\r\n", GameMode.Off)]
    [InlineData("all", GameMode.On)]
    [InlineData("tcp\r\n", GameMode.On)]
    [InlineData("udp\n", GameMode.On)]
    [InlineData("ALL", GameMode.On)]
    [InlineData("disabled", GameMode.Off)]
    [InlineData("mode=something", GameMode.Off)]
    [InlineData("tcp=1024-65535", GameMode.Off)]
    [InlineData("", GameMode.Off)]
    [InlineData("garbage", GameMode.Off)]
    [InlineData("mode=all\r\nmode=disabled", GameMode.Off)]
    public void ReadParsesGameFilterFormats(string content, GameMode expected)
    {
        using var temp = new TempDir();
        Write(temp.Path, Path.Combine("utils", "game_filter.enabled"), content);

        var old = OldZapretFinder.Read(temp.Path, "winws2.exe", null, false);

        Assert.Equal(expected, old.Games);
    }

    [Theory]
    [InlineData("mode=ws-disorder\r\n", "ws-disorder")]
    [InlineData("mode=ws-fake-2\n", "ws-fake-2")]
    [InlineData(" mode=disabled \r\n", "disabled")]
    [InlineData("other=1\r\nmode=ws-fake\r\nmode=ws-disorder2\r\n", "ws-disorder2")]
    [InlineData("mode=WS-FAKE", null)]
    [InlineData("mode=", null)]
    [InlineData("mode=-bad", null)]
    [InlineData("mode=bad_mode", null)]
    [InlineData("mode=bad mode", null)]
    [InlineData("garbage", null)]
    [InlineData("", null)]
    public void ReadParsesYouTubeMode(string content, string? expected)
    {
        using var temp = new TempDir();
        Write(temp.Path, Path.Combine("utils", "youtube_ws.enabled"), content);

        var old = OldZapretFinder.Read(temp.Path, "winws2.exe", null, false);

        Assert.Equal(expected, old.YouTubeMode);
    }

    [Fact]
    public void ReadSitesSkipsCommentsGarbagePlaceholderAndDuplicates()
    {
        using var temp = new TempDir();
        Write(temp.Path, Path.Combine("lists", "list-general-user.txt"),
            "# comment\r\n" +
            "https://www.Site.RU:443/page?x=1\r\n" +
            "domain.example.abc\r\n" +
            "*.Example.COM\r\n" +
            "site.ru # inline comment\r\n" +
            "not a site\r\n" +
            "bad_host.ru\r\n" +
            "http://\r\n" +
            "\r\n" +
            "ПРИМЕР.РФ\r\n" +
            "пример.рф\r\n" +
            "EXAMPLE.COM\r\n" +
            "sub.example.org.\r\n");

        var old = OldZapretFinder.Read(temp.Path, "winws2.exe", null, false);

        Assert.Equal(["site.ru", "example.com", "xn--e1afmkfd.xn--p1ai", "sub.example.org"], old.Sites);
    }

    [Fact]
    public void ReadSitesStripsUtf8Bom()
    {
        using var temp = new TempDir();
        var path = Path.Combine(temp.Path, "lists", "list-general-user.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "site.ru\r\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var old = OldZapretFinder.Read(temp.Path, "winws2.exe", null, false);

        Assert.Equal(["site.ru"], old.Sites);
    }

    [Fact]
    public void ReadSitesCapsAtFiveThousand()
    {
        using var temp = new TempDir();
        var text = new StringBuilder();
        for (var i = 0; i < 5005; i++) text.Append("s").Append(i).Append(".example.com\r\n");
        Write(temp.Path, Path.Combine("lists", "list-general-user.txt"), text.ToString());

        var old = OldZapretFinder.Read(temp.Path, "winws2.exe", null, false);

        Assert.Equal(5000, old.Sites.Count);
        Assert.Equal("s0.example.com", old.Sites[0]);
        Assert.Equal("s4999.example.com", old.Sites[^1]);
    }

    [Fact]
    public void ReadIgnoresOversizeFiles()
    {
        using var temp = new TempDir();
        var padding = new string('#', 1024 * 1024);
        Write(temp.Path, Path.Combine("lists", "list-general-user.txt"), "site.ru\r\n" + padding);
        Write(temp.Path, Path.Combine("utils", "game_filter.enabled"), "mode=all\r\n" + padding);
        Write(temp.Path, Path.Combine("utils", "youtube_ws.enabled"), "mode=ws-fake\r\n" + padding);

        var old = OldZapretFinder.Read(temp.Path, "winws2.exe", "general", true);

        Assert.Empty(old.Sites);
        Assert.Equal(GameMode.Off, old.Games);
        Assert.Null(old.YouTubeMode);
        Assert.True(old.StartsWithWindows);
    }

    private static void Write(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }
}

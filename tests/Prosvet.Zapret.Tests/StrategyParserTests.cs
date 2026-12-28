using System.Text;
using Prosvet.Core;

namespace Prosvet.Zapret.Tests;

public sealed class StrategyParserTests
{
    [Theory]
    [InlineData(GameMode.Off, "12")]
    [InlineData(GameMode.On, "1024-65535")]
    public async Task BuildsCommandLineWithContinuationAndPlaceholders(GameMode game, string expectedGame)
    {
        using var temp = new TempDir();
        var paths = new AppPaths(temp.Path);
        var zapret = Path.Combine(temp.Path, "zapret");
        var bat = Path.Combine(zapret, "general (ALT2).bat");
        Directory.CreateDirectory(zapret);
        await File.WriteAllTextAsync(bat, """
            @echo off
            set "BIN=%~dp0bin\"
            start "zapret: test" /min "%BIN%winws2.exe" --tcp=%GameFilterTCP% ^
              --game=%GameFilter% --udp=%gamefilterudp% ^

               ^
              --lua=@"%LUA%blobs.lua" --bin="%BIN%WinDivert.dll" ^

              --lists="%LISTS%list.txt" --yt=%YoutubeWSOptions% ^
              --ws=%YoutubeWSProfile%
            echo this line must not be included
            """, Encoding.UTF8);

        var args = StrategyParser.BuildCommandLine(bat, paths.Zapret, game, "--yt-options", "--ws-profile");

        var bin = Path.Combine(zapret, "bin") + Path.DirectorySeparatorChar;
        var lists = Path.Combine(zapret, "lists") + Path.DirectorySeparatorChar;
        var lua = Path.Combine(zapret, "lua") + Path.DirectorySeparatorChar;
        var expected =
            $"--tcp={expectedGame} --game={expectedGame} --udp={expectedGame} " +
            $"--lua=@\"{lua}blobs.lua\" --bin=\"{bin}WinDivert.dll\" " +
            $"--lists=\"{lists}list.txt\" --yt=--yt-options --ws=--ws-profile";
        Assert.Equal(expected, args);
    }

    [Fact]
    public async Task StartLineAndMarkerAreCaseInsensitive()
    {
        using var temp = new TempDir();
        var paths = new AppPaths(temp.Path);
        var bat = Path.Combine(temp.Path, "general.bat");
        await File.WriteAllTextAsync(bat, """
            START "x" /min "C:\zapret\BIN\WINWS2.EXE" --lua-init=@"%LUA%a.lua"
            """, Encoding.UTF8);

        var args = StrategyParser.BuildCommandLine(bat, paths.Zapret, GameMode.Off, "", "");

        var lua = Path.Combine(temp.Path, "zapret", "lua") + Path.DirectorySeparatorChar;
        Assert.Equal($"--lua-init=@\"{lua}a.lua\"", args);
    }

    [Fact]
    public async Task MissingCommandThrowsAndNamesStrategy()
    {
        using var temp = new TempDir();
        var paths = new AppPaths(temp.Path);
        var bat = Path.Combine(temp.Path, "broken (ALT10).bat");
        await File.WriteAllTextAsync(bat, "@echo off\r\necho no command here\r\n", Encoding.UTF8);

        var error = Assert.Throws<UserFacingException>(() =>
            StrategyParser.BuildCommandLine(bat, paths.Zapret, GameMode.Off, "", ""));

        Assert.Contains("broken (ALT10)", error.Message);
    }

    [Fact]
    public async Task UnknownPlaceholderThrowsAndNamesStrategy()
    {
        using var temp = new TempDir();
        var paths = new AppPaths(temp.Path);
        var bat = Path.Combine(temp.Path, "general (BAD).bat");
        await File.WriteAllTextAsync(bat,
            "start \"x\" /min \"C:\\zapret\\winws2.exe\" --unknown=%NotKnown%", Encoding.UTF8);

        var error = Assert.Throws<UserFacingException>(() =>
            StrategyParser.BuildCommandLine(bat, paths.Zapret, GameMode.Off, "", ""));

        Assert.Contains("general (BAD)", error.Message);
        Assert.Contains("%NotKnown%", error.Message);
    }

    [Fact]
    public async Task EmptyYoutubeOptionsLeaveArgumentsUsable()
    {
        using var temp = new TempDir();
        var paths = new AppPaths(temp.Path);
        var bat = Path.Combine(temp.Path, "general.bat");
        await File.WriteAllTextAsync(bat, """
            start "x" /min "C:\zapret\winws2.exe" --a=1 %YoutubeWSOptions% ^
            --b=%YoutubeWSProfile% --c=2
            """, Encoding.UTF8);

        var args = StrategyParser.BuildCommandLine(bat, paths.Zapret, GameMode.Off, "", "");

        Assert.DoesNotContain("%", args);
        Assert.Contains("--a=1", args);
        Assert.Contains("--c=2", args);
    }
}

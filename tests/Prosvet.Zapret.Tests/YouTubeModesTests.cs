using System.Text;

namespace Prosvet.Zapret.Tests;

public sealed class YouTubeModesTests
{
    [Fact]
    public void ParsesModesFromRealServiceBat()
    {
        var modes = YouTubeModes.Parse(Path.Combine(TestPaths.PayloadZapret, "service.bat"));

        Assert.Equal("ws-disorder", modes.DefaultMode);
        Assert.Equal(4, modes.Modes.Count);
        Assert.Equal(["disabled", "ws-fake", "ws-disorder", "ws-disorder2"], modes.Modes.Select(m => m.Id));

        Assert.Equal("Выключен", modes.Resolve("disabled").Title);
        Assert.Equal("С подменой", modes.Resolve("ws-fake").Title);
        Assert.Equal("Обычный", modes.Resolve("ws-disorder").Title);
        Assert.Equal("Обычный 2", modes.Resolve("ws-disorder2").Title);

        var disabled = modes.Resolve("disabled");
        Assert.Equal("", disabled.Options);
        Assert.Equal("", disabled.Profile);

        var disorder = modes.Resolve("ws-disorder");
        Assert.Equal(
            "--wf-tcp-empty=1 --ipcache-hostname=1 " +
            "--lua-init=@\"..\\lua\\wssize-compensate.lua\" " +
            "--lua-init=@\"..\\lua\\wssize-retry.lua\"",
            disorder.Options);
        Assert.StartsWith("--name=GooglevideoWS ", disorder.Profile);
        Assert.Contains("--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero", disorder.Profile);
        Assert.EndsWith(" --new", disorder.Profile);

        var fake = modes.Resolve("ws-fake");
        Assert.EndsWith(" --blob=gz:0x00000000", fake.Options);
        Assert.Contains("--lua-desync=fake:blob=gz:tcp_seq=-10000:tcp_ack=-66000:ip_id=zero:repeats=5", fake.Profile);
    }

    [Fact]
    public void UnknownModeFallsBackToDefault()
    {
        var modes = YouTubeModes.Parse(Path.Combine(TestPaths.PayloadZapret, "service.bat"));

        Assert.Equal("ws-disorder", modes.Resolve("no-such-mode").Id);
        Assert.Equal("ws-disorder", modes.Resolve(null).Id);
        Assert.Equal("ws-disorder2", modes.Resolve("WS-DISORDER2").Id);
    }

    [Fact]
    public void MissingServiceBatOffersOnlyDisabled()
    {
        var modes = YouTubeModes.Parse(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "service.bat"));

        var only = Assert.Single(modes.Modes);
        Assert.Equal("disabled", only.Id);
        Assert.Equal("Выключен", only.Title);
        Assert.Equal("", only.Options);
        Assert.Equal("", only.Profile);
        Assert.Equal("disabled", modes.DefaultMode);
        Assert.Equal("disabled", modes.Resolve("ws-fake").Id);
    }

    [Fact]
    public async Task UnparseableServiceBatOffersOnlyDisabled()
    {
        using var temp = new TempDir();
        var bat = Path.Combine(temp.Path, "service.bat");
        await File.WriteAllTextAsync(bat, "@echo off\r\nrem nothing useful\r\n", Encoding.UTF8);

        var modes = YouTubeModes.Parse(bat);

        var only = Assert.Single(modes.Modes);
        Assert.Equal("disabled", only.Id);
        Assert.Equal("disabled", modes.DefaultMode);
    }

    [Fact]
    public async Task CustomModesAndUnknownTitleUseId()
    {
        using var temp = new TempDir();
        var bat = Path.Combine(temp.Path, "service.bat");
        await File.WriteAllTextAsync(bat, """
            @echo off
            if not exist "%YoutubeWSFile%" set "YoutubeWSRequestedMode=ws-custom"
            call :youtube_ws_mode disabled
            call :youtube_ws_mode ws-custom "--lua-desync=one" "--blob=x"
            set "YoutubeWSOptions=--base=1 --lua-init=@"..\lua\a.lua""
            if defined YoutubeWSExtra set "YoutubeWSOptions=%YoutubeWSOptions% %YoutubeWSExtra%"
            set "YoutubeWSProfile=--name=Test %YoutubeWSActions% --new"
            """, Encoding.UTF8);

        var modes = YouTubeModes.Parse(bat);

        Assert.Equal("ws-custom", modes.DefaultMode);
        Assert.Equal(2, modes.Modes.Count);
        var custom = modes.Resolve("ws-custom");
        Assert.Equal("ws-custom", custom.Title);
        Assert.Equal("--base=1 --lua-init=@\"..\\lua\\a.lua\" --blob=x", custom.Options);
        Assert.Equal("--name=Test --lua-desync=one --new", custom.Profile);
    }
}

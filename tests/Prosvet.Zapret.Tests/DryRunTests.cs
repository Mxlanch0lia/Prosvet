using System.Collections.Concurrent;
using Prosvet.Core;

namespace Prosvet.Zapret.Tests;

public sealed class ZapretCopyFixture : IDisposable
{
    public string Root { get; }
    public AppPaths Paths { get; }

    public ZapretCopyFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "ProsvetTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        CopyDirectory(TestPaths.PayloadZapret, Path.Combine(Root, "zapret"));
        Paths = new AppPaths(Root);
        BypassService.EnsureUserLists(Paths.Zapret);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}

public sealed class DryRunTests : IClassFixture<ZapretCopyFixture>
{
    private readonly ZapretCopyFixture _fixture;

    public DryRunTests(ZapretCopyFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task EveryGeneralBatWithEveryGameAndYouTubeModePassesDryRun()
    {
        var paths = _fixture.Paths;
        var modes = YouTubeModes.Parse(Path.Combine(paths.Zapret, "service.bat"));
        var bats = Directory.GetFiles(paths.Zapret, "general*.bat");
        Assert.NotEmpty(bats);
        Assert.Equal(4, modes.Modes.Count);

        // winws2 refuses a second instance with the same WinDivert filter, and all strategies share
        // the wf filter inside one game mode. Two game modes have different wf filters, so run
        // one lane per mode in parallel and keep the runs inside a lane sequential.
        var failures = new ConcurrentBag<string>();
        await Task.WhenAll(new[] { GameMode.Off, GameMode.On }.Select(game => Task.Run(async () =>
        {
            foreach (var bat in bats)
            {
                foreach (var mode in modes.Modes)
                {
                    try
                    {
                        var args = StrategyParser.BuildCommandLine(
                            bat, paths.Zapret, game, mode.Options, mode.Profile);
                        var (exitCode, output) = await TestPaths.RunDryRunAsync(paths.Zapret, args);
                        if (exitCode != 0)
                        {
                            failures.Add(
                                $"{Path.GetFileName(bat)} game={game} mode={mode.Id}: exit={exitCode}\n{output}");
                        }
                    }
                    catch (Exception e)
                    {
                        failures.Add($"{Path.GetFileName(bat)} game={game} mode={mode.Id}: {e.Message}");
                    }
                }
            }
        })));

        Assert.True(failures.IsEmpty, string.Join("\n---\n", failures));
    }

    [Fact]
    public void ShippedStrategiesAreCompatibleAndUnknownParameterIsNot()
    {
        Assert.True(BypassService.CheckCompatible(_fixture.Paths.Zapret));

        using var temp = new TempDir();
        Assert.False(BypassService.CheckCompatible(temp.Path));
        File.WriteAllText(System.IO.Path.Combine(temp.Path, "general.bat"),
            "start \"zapret\" /min \"%BIN%winws2.exe\" --new=%BrandNewThing%\r\n");
        Assert.False(BypassService.CheckCompatible(temp.Path));
    }

    [Fact]
    public async Task BrokenArgumentFailsTheSameDryRunHelper()
    {
        var paths = _fixture.Paths;
        var bat = Path.Combine(paths.Zapret, "general.bat");
        var modes = YouTubeModes.Parse(Path.Combine(paths.Zapret, "service.bat"));
        var mode = modes.Resolve(modes.DefaultMode);
        var validArgs = StrategyParser.BuildCommandLine(bat, paths.Zapret, GameMode.Off, mode.Options, mode.Profile);

        var (goodExit, _) = await TestPaths.RunDryRunAsync(paths.Zapret, validArgs);
        var (badExit, _) = await TestPaths.RunDryRunAsync(paths.Zapret, validArgs + " --definitely-unknown-option=1");

        Assert.Equal(0, goodExit);
        Assert.NotEqual(0, badExit);
    }
}

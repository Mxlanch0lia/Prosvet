using Prosvet.Core;

namespace Prosvet.Zapret.Tests;

public sealed class StrategyPickerTests
{
    private static Strategy[] Strategies(params string[] ids) =>
        ids.Select(id => new Strategy(id, $@"C:\zapret\{id}.bat")).ToArray();

    private static Func<string, TlsVersion, string?, bool> ScoreRule(
        int baseline, Dictionary<string, int> scores, bool internet)
    {
        var pairs = Targets.Probe
            .SelectMany(url => new[] { (Url: url, Tls: TlsVersion.Tls12), (Url: url, Tls: TlsVersion.Tls13) })
            .ToList();
        return (url, tls, mode) =>
        {
            if (url is "https://ya.ru" or "https://www.microsoft.com") return internet;
            var key = mode ?? "baseline";
            var score = key == "baseline" ? baseline : scores.GetValueOrDefault(key, 0);
            var index = pairs.IndexOf((url, tls));
            return index >= 0 && index < score;
        };
    }

    [Fact]
    public async Task FirstFullScoreStopsSearch()
    {
        var bypass = new FakeBypass(Strategies("s1", "s2", "s3"));
        var prober = new FakeProber(bypass,
            ScoreRule(0, new() { ["s1"] = 14, ["s2"] = 14, ["s3"] = 14 }, internet: true));
        var picker = new StrategyPicker(bypass, prober);
        var progress = new ListProgress();

        var result = await picker.PickAsync(progress, CancellationToken.None);

        Assert.Equal(PickOutcome.Found, result.Outcome);
        Assert.Equal("s1", result.Best?.Id);
        Assert.Equal(14, result.Score);
        Assert.Equal(14, result.MaxScore);
        Assert.Equal(["s1"], bypass.StartOrder);
        Assert.False(bypass.IsOn);
        Assert.Single(progress.Items);
    }

    [Fact]
    public async Task TieGoesToEarlierStrategy()
    {
        var bypass = new FakeBypass(Strategies("s1", "s2"));
        var prober = new FakeProber(bypass, ScoreRule(0, new() { ["s1"] = 7, ["s2"] = 7 }, internet: true));
        var picker = new StrategyPicker(bypass, prober);

        var result = await picker.PickAsync(null, CancellationToken.None);

        Assert.Equal(PickOutcome.Found, result.Outcome);
        Assert.Equal("s1", result.Best?.Id);
        Assert.Equal(7, result.Score);
        Assert.Equal(["s1", "s2"], bypass.StartOrder);
        Assert.False(bypass.IsOn);
    }

    [Fact]
    public async Task BaselineFullScoreMeansNotNeeded()
    {
        var bypass = new FakeBypass(Strategies("s1", "s2"));
        var prober = new FakeProber(bypass, ScoreRule(14, new() { ["s1"] = 14 }, internet: true));
        var picker = new StrategyPicker(bypass, prober);

        var result = await picker.PickAsync(null, CancellationToken.None);

        Assert.Equal(PickOutcome.NotNeeded, result.Outcome);
        Assert.Null(result.Best);
        Assert.Equal(14, result.Score);
        Assert.Empty(bypass.StartOrder);
        Assert.False(bypass.IsOn);
    }

    [Fact]
    public async Task BaselineZeroAndNoOutsideSitesMeansNoInternet()
    {
        var bypass = new FakeBypass(Strategies("s1"));
        var prober = new FakeProber(bypass, ScoreRule(0, new() { ["s1"] = 14 }, internet: false));
        var picker = new StrategyPicker(bypass, prober);

        var result = await picker.PickAsync(null, CancellationToken.None);

        Assert.Equal(PickOutcome.NoInternet, result.Outcome);
        Assert.Null(result.Best);
        Assert.Equal(0, result.Score);
        Assert.Empty(bypass.StartOrder);
        Assert.False(bypass.IsOn);
        Assert.Contains(prober.Calls, c => c.Url == "https://ya.ru");
        Assert.Contains(prober.Calls, c => c.Url == "https://www.microsoft.com");
    }

    [Fact]
    public async Task NoStrategyBeatsBaselineMeansNothingWorks()
    {
        var bypass = new FakeBypass(Strategies("s1", "s2"));
        var prober = new FakeProber(bypass, ScoreRule(3, new() { ["s1"] = 3, ["s2"] = 2 }, internet: true));
        var picker = new StrategyPicker(bypass, prober);

        var result = await picker.PickAsync(null, CancellationToken.None);

        Assert.Equal(PickOutcome.NothingWorks, result.Outcome);
        Assert.Null(result.Best);
        Assert.Equal(3, result.Score);
        Assert.Equal(["s1", "s2"], bypass.StartOrder);
        Assert.False(bypass.IsOn);
    }

    [Fact]
    public async Task CancellationLeavesBypassOff()
    {
        var bypass = new FakeBypass(Strategies("s1"));
        var prober = new FakeProber(bypass, ScoreRule(0, new() { ["s1"] = 14 }, internet: true));
        var picker = new StrategyPicker(bypass, prober);
        using var cts = new CancellationTokenSource();
        var task = picker.PickAsync(null, cts.Token);

        await Task.Delay(150);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(bypass.IsOn);
        Assert.True(bypass.StopCount > 0);
    }

    [Fact]
    public async Task ThreeStartFailuresThrowWithStartError()
    {
        var bypass = new FakeBypass(Strategies("s1", "s2", "s3", "s4"));
        bypass.FailStart.UnionWith(["s1", "s2", "s3"]);
        var prober = new FakeProber(bypass, ScoreRule(0, new(), internet: true));
        var picker = new StrategyPicker(bypass, prober);

        var error = await Assert.ThrowsAsync<UserFacingException>(() =>
            picker.PickAsync(null, CancellationToken.None));

        Assert.Contains("s3", error.Message);
        Assert.Equal(["s1", "s2", "s3"], bypass.StartOrder);
        Assert.False(bypass.IsOn);
    }

    [Fact]
    public async Task LogSaysWhatEachStrategyOpened()
    {
        using var temp = new TempDir();
        var log = Path.Combine(temp.Path, "logs", "pick.log");
        var bypass = new FakeBypass(Strategies("s1", "s2"));
        bypass.FailStart.Add("s1");
        var prober = new FakeProber(bypass, ScoreRule(0, new() { ["s2"] = 13 }, internet: true));

        await new StrategyPicker(bypass, prober, log).PickAsync(null, CancellationToken.None);

        var lines = await File.ReadAllLinesAsync(log);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("без обхода: 0 из 14. Не открылись: www.youtube.com TLS 1.3", lines[1]);
        Assert.StartsWith("s1: не запустился.", lines[2]);
        Assert.Equal("s2: 13 из 14. Не открылись: updates.discord.com TLS 1.3", lines[3]);
    }

    private sealed class ListProgress : IProgress<PickProgress>
    {
        public List<PickProgress> Items { get; } = [];

        public void Report(PickProgress value) => Items.Add(value);
    }

    private sealed class FakeBypass(Strategy[] strategies) : IBypassControl
    {
        public IReadOnlyList<Strategy> Strategies => strategies;
        public string? LastStartError { get; private set; }
        public HashSet<string> FailStart { get; } = [];
        public List<string> StartOrder { get; } = [];
        public string? Current { get; private set; }
        public bool IsOn => Current is not null;
        public int StopCount { get; private set; }

        public Task<bool> StartWithAsync(Strategy strategy, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            LastStartError = null;
            StartOrder.Add(strategy.Id);
            if (FailStart.Contains(strategy.Id))
            {
                Current = null;
                LastStartError = $"Ошибка запуска {strategy.Id}";
                return Task.FromResult(false);
            }
            Current = strategy.Id;
            return Task.FromResult(true);
        }

        public Task StopAsync()
        {
            StopCount++;
            Current = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProber(FakeBypass bypass, Func<string, TlsVersion, string?, bool> rule) : IProber
    {
        public List<(string Url, TlsVersion Tls, string? Mode)> Calls { get; } = [];

        public Task<bool> ProbeAsync(string url, TlsVersion tls, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (Calls) Calls.Add((url, tls, bypass.Current));
            return Task.FromResult(rule(url, tls, bypass.Current));
        }
    }
}

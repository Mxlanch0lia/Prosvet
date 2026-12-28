using Prosvet.Core;

namespace Prosvet.Zapret;

internal interface IBypassControl
{
    IReadOnlyList<Strategy> Strategies { get; }
    string? LastStartError { get; }
    Task<bool> StartWithAsync(Strategy strategy, CancellationToken ct);
    Task StopAsync();
}

internal sealed class BypassControlAdapter : IBypassControl
{
    private readonly BypassService _service;

    public BypassControlAdapter(BypassService service)
    {
        _service = service;
    }

    public IReadOnlyList<Strategy> Strategies => _service.Strategies;
    public string? LastStartError => _service.LastStartError;
    public Task<bool> StartWithAsync(Strategy strategy, CancellationToken ct) => _service.StartWithAsync(strategy, ct);
    public Task StopAsync() => _service.StopAsync();
}

public sealed class StrategyPicker : IStrategyPicker
{
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(500);
    private static readonly string[] InternetTargets = ["https://ya.ru", "https://www.microsoft.com"];

    private readonly IBypassControl _bypass;
    private readonly IProber _prober;

    public StrategyPicker(BypassService bypass) : this(new BypassControlAdapter(bypass), new Prober())
    {
    }

    internal StrategyPicker(IBypassControl bypass, IProber prober)
    {
        _bypass = bypass;
        _prober = prober;
    }

    public async Task<PickResult> PickAsync(IProgress<PickProgress>? progress, CancellationToken ct)
    {
        var maxScore = Targets.Probe.Length * 2;
        try
        {
            await _bypass.StopAsync().ConfigureAwait(false);

            var baseline = await ScoreAsync(ct).ConfigureAwait(false);
            if (baseline == maxScore)
            {
                return new PickResult(PickOutcome.NotNeeded, null, baseline, maxScore);
            }

            if (baseline == 0)
            {
                var internetChecks = await Task.WhenAll(
                    InternetTargets.Select(url => ProbeUrlAsync(url, ct))).ConfigureAwait(false);
                if (internetChecks.All(ok => !ok))
                {
                    return new PickResult(PickOutcome.NoInternet, null, 0, maxScore);
                }
            }

            var strategies = _bypass.Strategies;
            var total = strategies.Count;
            var bestScore = baseline;
            Strategy? best = null;
            var failuresWhileNoneStarted = 0;
            var anyStarted = false;

            for (var i = 0; i < total; i++)
            {
                ct.ThrowIfCancellationRequested();
                var strategy = strategies[i];
                progress?.Report(new PickProgress(i + 1, total, strategy, best, bestScore, maxScore));

                var started = await _bypass.StartWithAsync(strategy, ct).ConfigureAwait(false);
                if (!started)
                {
                    if (!anyStarted)
                    {
                        failuresWhileNoneStarted++;
                        if (failuresWhileNoneStarted >= 3)
                        {
                            var error = _bypass.LastStartError
                                ?? "Не удалось запустить обход. Запустите проверку компьютера в настройках.";
                            throw new UserFacingException(error);
                        }
                    }
                    continue;
                }

                anyStarted = true;
                int score;
                try
                {
                    await Task.Delay(SettleDelay, ct).ConfigureAwait(false);
                    score = await ScoreAsync(ct).ConfigureAwait(false);
                }
                finally
                {
                    await _bypass.StopAsync().ConfigureAwait(false);
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = strategy;
                }

                if (score == maxScore)
                {
                    return new PickResult(PickOutcome.Found, strategy, score, maxScore);
                }
            }

            if (bestScore > baseline && best is not null)
            {
                return new PickResult(PickOutcome.Found, best, bestScore, maxScore);
            }

            return new PickResult(PickOutcome.NothingWorks, null, bestScore, maxScore);
        }
        finally
        {
            await _bypass.StopAsync().ConfigureAwait(false);
        }
    }

    private async Task<int> ScoreAsync(CancellationToken ct)
    {
        var probes = new List<Task<bool>>(Targets.Probe.Length * 2);
        foreach (var url in Targets.Probe)
        {
            probes.Add(_prober.ProbeAsync(url, TlsVersion.Tls13, ct));
            probes.Add(_prober.ProbeAsync(url, TlsVersion.Tls12, ct));
        }

        var results = await Task.WhenAll(probes).ConfigureAwait(false);
        return results.Count(ok => ok);
    }

    private async Task<bool> ProbeUrlAsync(string url, CancellationToken ct)
    {
        if (await _prober.ProbeAsync(url, TlsVersion.Tls13, ct).ConfigureAwait(false)) return true;
        return await _prober.ProbeAsync(url, TlsVersion.Tls12, ct).ConfigureAwait(false);
    }
}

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
    private readonly string? _logFile;

    /// <param name="logFile">Rewritten by every search: what each strategy opened.</param>
    public StrategyPicker(BypassService bypass, string? logFile = null)
        : this(new BypassControlAdapter(bypass), new Prober(), logFile)
    {
    }

    internal StrategyPicker(IBypassControl bypass, IProber prober, string? logFile = null)
    {
        _logFile = logFile;
        _bypass = bypass;
        _prober = prober;
    }

    public async Task<PickResult> PickAsync(IProgress<PickProgress>? progress, CancellationToken ct)
    {
        var maxScore = Targets.Probe.Length * 2;
        StartLog();
        try
        {
            await _bypass.StopAsync().ConfigureAwait(false);

            var baseline = await ScoreAsync("без обхода", ct).ConfigureAwait(false);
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
                    Log($"{strategy.Id}: не запустился. {_bypass.LastStartError}");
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
                    score = await ScoreAsync(strategy.Id, ct).ConfigureAwait(false);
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

    private async Task<int> ScoreAsync(string name, CancellationToken ct)
    {
        var probes = new List<Task<bool>>(Targets.Probe.Length * 2);
        foreach (var url in Targets.Probe)
        {
            probes.Add(_prober.ProbeAsync(url, TlsVersion.Tls13, ct));
            probes.Add(_prober.ProbeAsync(url, TlsVersion.Tls12, ct));
        }

        var results = await Task.WhenAll(probes).ConfigureAwait(false);
        var failed = results
            .Select((ok, i) => (ok, What: $"{new Uri(Targets.Probe[i / 2]).Host} TLS 1.{(i % 2 == 0 ? 3 : 2)}"))
            .Where(r => !r.ok).Select(r => r.What).ToArray();
        var score = results.Length - failed.Length;
        Log($"{name}: {score} из {results.Length}" + (failed.Length > 0 ? $". Не открылись: {string.Join(", ", failed)}" : ""));
        return score;
    }

    private void StartLog()
    {
        if (_logFile is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logFile)!);
            File.WriteAllText(_logFile, $"{AppInfo.Name} {AppInfo.Version}, {DateTime.Now:yyyy-MM-dd HH:mm}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The search works without its log.
        }
    }

    private void Log(string line)
    {
        if (_logFile is null) return;
        try
        {
            File.AppendAllText(_logFile, line + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The search works without its log.
        }
    }

    private async Task<bool> ProbeUrlAsync(string url, CancellationToken ct)
    {
        if (await _prober.ProbeAsync(url, TlsVersion.Tls13, ct).ConfigureAwait(false)) return true;
        return await _prober.ProbeAsync(url, TlsVersion.Tls12, ct).ConfigureAwait(false);
    }
}

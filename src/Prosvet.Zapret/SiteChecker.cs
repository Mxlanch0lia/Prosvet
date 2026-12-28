using Prosvet.Core;

namespace Prosvet.Zapret;

public sealed class SiteChecker : ISiteChecker
{
    private readonly IProber _prober;

    public SiteChecker() : this(new Prober())
    {
    }

    internal SiteChecker(IProber prober)
    {
        _prober = prober;
    }

    public async Task<IReadOnlyList<SiteCheck>> CheckAsync(CancellationToken ct)
    {
        var youtube = CheckSiteAsync(Targets.YouTube, ct);
        var discord = CheckSiteAsync(Targets.Discord, ct);
        var telegram = CheckSiteAsync(Targets.Telegram, ct);

        var states = await Task.WhenAll(youtube, discord, telegram).ConfigureAwait(false);
        return
        [
            new SiteCheck("YouTube", states[0]),
            new SiteCheck("Discord", states[1]),
            new SiteCheck("Telegram", states[2]),
        ];
    }

    private async Task<SiteState> CheckSiteAsync(string[] targets, CancellationToken ct)
    {
        var results = await Task.WhenAll(targets.Select(target => ProbeTargetAsync(target, ct))).ConfigureAwait(false);
        return results.All(ok => ok) ? SiteState.Ok : SiteState.Blocked;
    }

    private async Task<bool> ProbeTargetAsync(string url, CancellationToken ct)
    {
        if (await _prober.ProbeAsync(url, TlsVersion.Tls13, ct).ConfigureAwait(false)) return true;
        return await _prober.ProbeAsync(url, TlsVersion.Tls12, ct).ConfigureAwait(false);
    }
}

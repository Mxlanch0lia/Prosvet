using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeSiteChecker : ISiteChecker
{
    public async Task<IReadOnlyList<SiteCheck>> CheckAsync(CancellationToken ct)
    {
        await Task.Delay(250, ct).ConfigureAwait(false);
        return
        [
            new SiteCheck("YouTube", SiteState.Ok),
            new SiteCheck("Discord", SiteState.Ok),
            new SiteCheck("Telegram", SiteState.Blocked),
        ];
    }
}

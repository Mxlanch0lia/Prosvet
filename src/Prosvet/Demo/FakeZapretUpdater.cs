using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeZapretUpdater : IZapretUpdater
{
    public string InstalledVersion { get; private set; } = "2.0.0";

    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        await Task.Delay(300, ct).ConfigureAwait(false);
        return null;
    }

    public async Task InstallAsync(UpdateInfo update, IProgress<double> progress, CancellationToken ct)
    {
        for (var i = 1; i <= 5; i++)
        {
            await Task.Delay(100, ct).ConfigureAwait(false);
            progress.Report(i / 5.0);
        }
        InstalledVersion = update.Version;
    }
}

using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeStrategyPicker : IStrategyPicker
{
    public Strategy ThirdStrategy { get; } = new("general (ALT3)", "general (ALT3).bat");

    public PickResult Result { get; set; } = new(PickOutcome.Found, new Strategy("general (ALT3)", "general (ALT3).bat"), 14, 14);

    public bool HoldAtThirdStep { get; set; }

    public async Task<PickResult> PickAsync(IProgress<PickProgress> progress, CancellationToken ct)
    {
        var current = ThirdStrategy;
        if (HoldAtThirdStep)
        {
            progress.Report(new PickProgress(3, 24, current, current, 11, 14));
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        }

        for (var i = 1; i <= 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress.Report(new PickProgress(i, 24, current, i >= 2 ? current : null, i >= 2 ? 11 : 0, 14));
            await Task.Delay(50, ct).ConfigureAwait(false);
        }

        return Result;
    }
}

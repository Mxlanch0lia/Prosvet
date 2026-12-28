using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeAutostart : IAutostart
{
    private readonly Lock _gate = new();
    private bool _enabled;

    public bool IsEnabled
    {
        get { lock (_gate) return _enabled; }
    }

    public Task RefreshAsync() => Task.CompletedTask;

    public async Task SetAsync(bool enabled)
    {
        await Task.Delay(100).ConfigureAwait(false);
        lock (_gate) _enabled = enabled;
    }
}

public sealed class FakePayloadInstaller : IPayloadInstaller
{
    public Task EnsureAsync(CancellationToken ct) => Task.CompletedTask;
}

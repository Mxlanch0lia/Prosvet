using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeTelegramService : ITelegramService
{
    private readonly Lock _gate = new();
    private ServiceState _state = ServiceState.Off;

    public ServiceState State
    {
        get { lock (_gate) return _state; }
    }

    public string? Error => null;

    public string Link { get; } =
        "tg://proxy?server=127.0.0.1&port=1443&secret=dd0123456789abcdef0123456789abcdef";

    public bool IsTelegramInstalled => true;

    public event EventHandler? Changed;

    public void SetInitial(ServiceState state)
    {
        lock (_gate) _state = state;
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_state is ServiceState.On or ServiceState.Starting) return;
            _state = ServiceState.Starting;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            await Task.Delay(300, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            SetState(ServiceState.Off);
            return;
        }
        SetState(ServiceState.On);
    }

    public async Task StopAsync()
    {
        lock (_gate)
        {
            if (_state is ServiceState.Off or ServiceState.Stopping) return;
            _state = ServiceState.Stopping;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        await Task.Delay(180).ConfigureAwait(false);
        SetState(ServiceState.Off);
    }

    public void OpenInTelegram()
    {
    }

    private void SetState(ServiceState state)
    {
        lock (_gate) _state = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeBypassService : IBypassService
{
    private readonly Lock _gate = new();
    private readonly List<Strategy> _strategies;
    private ServiceState _state = ServiceState.Off;
    private string? _error;

    public FakeBypassService()
    {
        _strategies = [new Strategy("general", "general.bat")];
        _strategies.Add(new Strategy("general (ALT)", "general (ALT).bat"));
        for (var i = 2; i <= 23; i++)
            _strategies.Add(new Strategy($"general (ALT{i})", $"general (ALT{i}).bat"));
    }

    public ServiceState State
    {
        get { lock (_gate) return _state; }
    }

    public string? Error
    {
        get { lock (_gate) return _error; }
    }

    public IReadOnlyList<Strategy> Strategies => _strategies;

    public IReadOnlyList<(string Id, string Title)> YouTubeModes { get; } =
    [
        ("default", "Обычный"),
        ("no_throttle", "Без ограничения скорости"),
        ("compat", "Совместимый"),
    ];

    public string DefaultYouTubeMode => "default";

    public event EventHandler? Changed;

    public void SetInitial(ServiceState state, string? error = null)
    {
        lock (_gate)
        {
            _state = state;
            _error = error;
        }
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_state is ServiceState.On or ServiceState.Starting) return;
            _state = ServiceState.Starting;
            _error = null;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            await Task.Delay(350, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            SetState(ServiceState.Off, null);
            return;
        }
        SetState(ServiceState.On, null);
    }

    public async Task StopAsync()
    {
        bool wasOn;
        lock (_gate)
        {
            wasOn = _state is ServiceState.On or ServiceState.Starting or ServiceState.Failed;
            if (!wasOn || _state is ServiceState.Off or ServiceState.Stopping) return;
            _state = ServiceState.Stopping;
            _error = null;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        await Task.Delay(200).ConfigureAwait(false);
        SetState(ServiceState.Off, null);
    }

    public void Reload()
    {
    }

    public async Task RestartIfOnAsync()
    {
        if (State != ServiceState.On) return;
        SetState(ServiceState.Stopping, null);
        await Task.Delay(150).ConfigureAwait(false);
        SetState(ServiceState.Starting, null);
        await Task.Delay(250).ConfigureAwait(false);
        SetState(ServiceState.On, null);
    }

    public IReadOnlyList<Conflict> FindConflicts() => [];

    public Task RemoveConflictsAsync(IEnumerable<Conflict> conflicts) => Task.CompletedTask;

    private void SetState(ServiceState state, string? error)
    {
        lock (_gate)
        {
            _state = state;
            _error = error;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

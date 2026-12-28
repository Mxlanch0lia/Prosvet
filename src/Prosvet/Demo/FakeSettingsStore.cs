using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeSettingsStore(AppSettings initial) : ISettingsStore
{
    private readonly Lock _gate = new();
    public AppSettings Current { get; private set; } = initial;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_gate)
        {
            var next = change(Current);
            if (next != Current) Current = next;
        }
    }
}

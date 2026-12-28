using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeOldSetupImporter : IOldSetupImporter
{
    public OldSetup? Setup { get; set; }

    public OldSetup? Find() => Setup;
    public Task ImportAsync(OldSetup setup, bool startWithWindows) => Task.Delay(400);
    public void Decline() => Setup = null;
}

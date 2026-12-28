using Prosvet.ViewModels;

namespace Prosvet.Demo;

public static class DemoSetup
{
    public static async Task ApplyAsync(ShellViewModel shell, DemoScenario scenario)
    {
        switch (scenario)
        {
            case DemoScenario.Settings:
                shell.OpenSettings();
                break;
            case DemoScenario.Sites:
                shell.OpenSites();
                break;
            case DemoScenario.Diagnostics:
                shell.OpenDiagnosticsFromSettings();
                break;
            case DemoScenario.First:
                shell.OpenPickFirst(false);
                break;
            case DemoScenario.Picking:
            {
                var pick = shell.OpenPickFirst(false);
                _ = pick.StartPickAsync();
                await Task.Delay(80);
                break;
            }
            case DemoScenario.Picked:
            case DemoScenario.NotNeeded:
            {
                var pick = shell.OpenPickFirst(false);
                await pick.StartPickAsync();
                break;
            }
            case DemoScenario.Found:
                shell.ShowOldSetupForDemo();
                break;
            case DemoScenario.On:
            case DemoScenario.Exit:
                await shell.Main.CheckSitesAsync();
                if (scenario == DemoScenario.Exit) shell.AskExit();
                break;
            default:
                shell.ShowMain();
                break;
        }
    }
}

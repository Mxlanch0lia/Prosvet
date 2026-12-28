using System.IO;
using Prosvet.Core;

namespace Prosvet.Demo;

public enum DemoScenario
{
    Off,
    On,
    Failed,
    Picking,
    Picked,
    NotNeeded,
    Settings,
    Sites,
    Diagnostics,
    First,
    Found,
    Exit,
}

public static class DemoParse
{
    public static bool Parse(string value, out DemoScenario scenario)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "off": scenario = DemoScenario.Off; return true;
            case "on": scenario = DemoScenario.On; return true;
            case "failed": scenario = DemoScenario.Failed; return true;
            case "picking": scenario = DemoScenario.Picking; return true;
            case "picked": scenario = DemoScenario.Picked; return true;
            case "notneeded": scenario = DemoScenario.NotNeeded; return true;
            case "settings": scenario = DemoScenario.Settings; return true;
            case "sites": scenario = DemoScenario.Sites; return true;
            case "diagnostics": scenario = DemoScenario.Diagnostics; return true;
            case "first": scenario = DemoScenario.First; return true;
            case "found": scenario = DemoScenario.Found; return true;
            case "exit": scenario = DemoScenario.Exit; return true;
            default: scenario = DemoScenario.Off; return false;
        }
    }
}

public static class DemoEnvironment
{
    public static AppPaths Paths { get; } =
        new(Path.Combine(Path.GetTempPath(), "ProsvetDemo"));
}

public static class DemoServices
{
    public static Services Create(DemoScenario scenario)
    {
        var strategy = scenario == DemoScenario.Off || scenario == DemoScenario.First
            ? null
            : "general (ALT3)";
        var settings = new AppSettings
        {
            Strategy = strategy,
            BypassWasOn = scenario is DemoScenario.On or DemoScenario.Exit,
            TelegramWasOn = scenario is DemoScenario.On or DemoScenario.Exit,
            TelegramPortUsed = scenario is not (DemoScenario.Off or DemoScenario.First),
            RestoreOnStart = true,
            TrayHintShown = true,
        };

        var bypass = new FakeBypassService();
        if (scenario is DemoScenario.On or DemoScenario.Exit) bypass.SetInitial(ServiceState.On);
        else if (scenario == DemoScenario.Failed)
        {
            bypass.SetInitial(ServiceState.Failed,
                "Не удалось запустить обход. Нажмите «Проверить доступ» или откройте проверку компьютера в настройках.");
        }

        var telegram = new FakeTelegramService();
        if (scenario is DemoScenario.On or DemoScenario.Exit) telegram.SetInitial(ServiceState.On);

        var picker = new FakeStrategyPicker();
        if (scenario == DemoScenario.Picking) picker.HoldAtThirdStep = true;
        else if (scenario == DemoScenario.Picked)
            picker.Result = new PickResult(PickOutcome.Found, picker.ThirdStrategy, 11, 14);
        else if (scenario == DemoScenario.NotNeeded)
            picker.Result = new PickResult(PickOutcome.NotNeeded, null, 0, 14);

        var oldSetup = new FakeOldSetupImporter();
        if (scenario == DemoScenario.Found)
        {
            oldSetup.Setup = new OldSetup(
                new OldZapret("general (ALT3)", GameMode.Off, null,
                    new[] { "example.ru", "example.org", "example.net", "example.com", "example.io" },
                    true),
                new OldTelegramProxy(1443, "0123456789abcdef0123456789abcdef", true));
        }

        return new Services(
            new FakeSettingsStore(settings),
            bypass,
            picker,
            new FakeSiteChecker(),
            new FakeUserSites(),
            telegram,
            new FakeZapretUpdater(),
            new FakeDiagnostics(),
            new FakeAutostart(),
            new FakePayloadInstaller(),
            oldSetup);
    }
}

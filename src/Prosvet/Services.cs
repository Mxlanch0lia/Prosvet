using System.IO;
using System.Net.Http;
using Prosvet.Core;
using Prosvet.Platform;
using Prosvet.Zapret;

namespace Prosvet;

public sealed class Services(
    ISettingsStore settings,
    IBypassService bypass,
    IStrategyPicker picker,
    ISiteChecker siteChecker,
    IUserSites userSites,
    ITelegramService telegram,
    IZapretUpdater updater,
    IDiagnostics diagnostics,
    IAutostart autostart,
    IPayloadInstaller payloadInstaller,
    IOldSetupImporter oldSetup)
{
    public ISettingsStore Settings { get; } = settings;
    public IBypassService Bypass { get; } = bypass;
    public IStrategyPicker Picker { get; } = picker;
    public ISiteChecker SiteChecker { get; } = siteChecker;
    public IUserSites UserSites { get; } = userSites;
    public ITelegramService Telegram { get; } = telegram;
    public IZapretUpdater Updater { get; } = updater;
    public IDiagnostics Diagnostics { get; } = diagnostics;
    public IAutostart Autostart { get; } = autostart;
    public IPayloadInstaller PayloadInstaller { get; } = payloadInstaller;
    public IOldSetupImporter OldSetup { get; } = oldSetup;

    /// <summary>The caller has already made <paramref name="paths"/>.Root safe with <see cref="SecureDirectory"/>.</summary>
    public static Services CreateReal(AppPaths paths)
    {
        var settings = new SettingsStore(paths.Settings);
        var bypass = new BypassService(paths, settings);
        var sites = new UserSites(paths);
        var autostart = new Autostart(paths, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        return new Services(
            settings,
            bypass,
            new StrategyPicker(bypass, Path.Combine(paths.Logs, "pick.log")),
            new SiteChecker(),
            sites,
            new TelegramService(paths, settings),
            new ZapretUpdater(paths, new SocketsHttpHandler(), () => bypass.State is not (ServiceState.Off or ServiceState.Failed),
                BypassService.CheckCompatible),
            new Diagnostics(paths, bypass.FindConflicts),
            autostart,
            new PayloadInstaller(paths, AppPaths.BundledPayload),
            new OldSetupImporter(settings, bypass, sites, autostart,
                new OldZapretFinder(paths.Root), new OldTelegramProxyFinder()));
    }

#if DEBUG
    public static Services CreateDemo() => Demo.DemoServices.Create(Demo.DemoScenario.Off);

    public static Services CreateDemo(Demo.DemoScenario scenario) => Demo.DemoServices.Create(scenario);
#endif
}

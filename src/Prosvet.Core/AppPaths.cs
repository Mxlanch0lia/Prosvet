namespace Prosvet.Core;

/// <summary>
/// Everything the app runs or stores lives under one protected folder in ProgramData.
/// The path has no Cyrillic letters or spaces (winws2 breaks on them), whatever the Windows user is called.
/// </summary>
public sealed class AppPaths(string root)
{
    public string Root { get; } = root;

    /// <summary>zapret-discord-youtube: *.bat, bin, lists, lua.</summary>
    public string Zapret => Path.Combine(Root, "zapret");

    /// <summary>Embedded Python with the tg-ws-proxy core.</summary>
    public string Telegram => Path.Combine(Root, "telegram");

    /// <summary>Copy of the app that the autostart task runs.</summary>
    public string InstalledApp => Path.Combine(Root, "app");

    public string Logs => Path.Combine(Root, "logs");
    public string Settings => Path.Combine(Root, "settings.json");

    /// <summary>Third-party files shipped next to the exe.</summary>
    public static string BundledPayload => Path.Combine(AppContext.BaseDirectory, "payload");

    public static AppPaths Default()
    {
#if DEBUG
        // Release builds must ignore this: the app is elevated, and a user-level variable must not redirect it.
        if (Environment.GetEnvironmentVariable("PROSVET_DATA") is { Length: > 0 } dev)
            return new AppPaths(Path.GetFullPath(dev));
#endif
        return new AppPaths(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppInfo.Id));
    }
}

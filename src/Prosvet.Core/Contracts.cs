namespace Prosvet.Core;

/// <summary>An error whose Russian message can be shown to the user as is: what happened and what to do.</summary>
public class UserFacingException(string message, Exception? inner = null) : Exception(message, inner);

public enum ServiceState { Off, Starting, On, Stopping, Failed }

/// <summary>Something with an on/off switch. <see cref="Changed"/> may be raised on any thread.</summary>
public interface ISwitchable
{
    ServiceState State { get; }

    /// <summary>Russian text for the user; set only in <see cref="ServiceState.Failed"/>.</summary>
    string? Error { get; }
    event EventHandler? Changed;

    /// <summary>Does nothing if already on. Failures end in <see cref="ServiceState.Failed"/>, they are not thrown.</summary>
    Task StartAsync(CancellationToken ct = default);
    Task StopAsync();
}

public sealed record Strategy(string Id, string FilePath)
{
    /// <summary>"general" → "Стандартный", "general (ALT3)" → "ALT3".</summary>
    public string DisplayName =>
        Id.Equals("general", StringComparison.OrdinalIgnoreCase) ? "Стандартный"
        : Id.StartsWith("general (", StringComparison.OrdinalIgnoreCase) && Id.EndsWith(')') ? Id[9..^1]
        : Id;
}

/// <summary>Other zapret copies or bypass tools that stop ours from working.</summary>
public sealed record Conflict(string Name, string Description, bool CanRemove);

/// <summary>Bypass for Discord, YouTube and the user's own sites (winws2).</summary>
public interface IBypassService : ISwitchable
{
    IReadOnlyList<Strategy> Strategies { get; }

    /// <summary>Id and Russian title of every YouTube video mode the installed zapret offers.</summary>
    IReadOnlyList<(string Id, string Title)> YouTubeModes { get; }
    string DefaultYouTubeMode { get; }

    /// <summary>Re-reads strategies after an update.</summary>
    void Reload();

    /// <summary>Applies changed settings if the bypass is on.</summary>
    Task RestartIfOnAsync();
    IReadOnlyList<Conflict> FindConflicts();
    Task RemoveConflictsAsync(IEnumerable<Conflict> conflicts);
}

public sealed record PickProgress(int Index, int Total, Strategy Current, Strategy? Best, int BestScore, int MaxScore);

public enum PickOutcome
{
    /// <summary>A strategy opened at least one site that was blocked before.</summary>
    Found,
    /// <summary>Every site opens without a bypass on this network.</summary>
    NotNeeded,
    NothingWorks,
    NoInternet,
}

public sealed record PickResult(PickOutcome Outcome, Strategy? Best, int Score, int MaxScore);

public interface IStrategyPicker
{
    /// <summary>
    /// Tries strategies one by one and stops at the first that opens everything. Leaves the bypass off
    /// and does not save the choice: the caller does. Restores nothing on cancellation except "off".
    /// </summary>
    Task<PickResult> PickAsync(IProgress<PickProgress> progress, CancellationToken ct);
}

public enum SiteState { Unknown, Checking, Ok, Blocked }

public sealed record SiteCheck(string Name, SiteState State);

public interface ISiteChecker
{
    /// <summary>YouTube, Discord, Telegram, in this order.</summary>
    Task<IReadOnlyList<SiteCheck>> CheckAsync(CancellationToken ct);
}

/// <summary>Domains the user added on top of the zapret lists.</summary>
public interface IUserSites
{
    IReadOnlyList<string> Load();

    /// <summary>Accepts what people paste (https://www.site.ru/page) and stores plain domains.
    /// Throws <see cref="UserFacingException"/> naming the first line that is not a site.</summary>
    void Save(IEnumerable<string> lines);
}

public interface ITelegramService : ISwitchable
{
    /// <summary>tg://proxy?... with the current port and secret.</summary>
    string Link { get; }
    bool IsTelegramInstalled { get; }

    /// <summary>Opens the link in Telegram without passing on our administrator rights.</summary>
    void OpenInTelegram();
}

public sealed record UpdateInfo(string Version, string PageUrl);

public interface IZapretUpdater
{
    string InstalledVersion { get; }

    /// <summary>Null when the installed version is current. Throws <see cref="UserFacingException"/> when offline.</summary>
    Task<UpdateInfo?> CheckAsync(CancellationToken ct);

    /// <summary>The bypass must be off. Keeps user lists; on any failure the old version stays.</summary>
    Task InstallAsync(UpdateInfo update, IProgress<double> progress, CancellationToken ct);
}

public enum Severity { Ok, Warning, Problem }

/// <param name="FixTitle">Button text when <paramref name="Fix"/> is set.</param>
public sealed record DiagnosticItem(string Title, Severity Severity, string Message,
    string? FixTitle = null, Func<Task>? Fix = null);

public interface IDiagnostics
{
    Task<IReadOnlyList<DiagnosticItem>> RunAsync(CancellationToken ct);
}

public interface IAutostart
{
    bool IsEnabled { get; }
    Task SetAsync(bool enabled);

    /// <summary>Updates the copy that Windows starts if this program is newer.</summary>
    Task RefreshAsync();
}

/// <summary>Unpacks bundled third-party files on first run or after an app update.</summary>
public interface IPayloadInstaller
{
    Task EnsureAsync(CancellationToken ct);
}

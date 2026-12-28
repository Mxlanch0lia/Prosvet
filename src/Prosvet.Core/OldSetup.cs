namespace Prosvet.Core;

/// <summary>A separate zapret-discord-youtube that is installed as a service or runs right now.</summary>
/// <param name="Strategy">Bat file name without extension. Null if unknown or made for zapret 1 (winws.exe),
/// whose strategies share names with ours but work differently.</param>
/// <param name="YouTubeMode">Null means the default.</param>
/// <param name="Sites">The user's own domains, already checked and normalized.</param>
public sealed record OldZapret(string? Strategy, GameMode Games, string? YouTubeMode, IReadOnlyList<string> Sites,
    bool StartsWithWindows);

/// <summary>A separate TgWsProxy whose link Telegram already knows.</summary>
/// <param name="Secret">32 lower-case hex characters.</param>
public sealed record OldTelegramProxy(int Port, string Secret, bool StartsWithWindows);

public sealed record OldSetup(OldZapret? Zapret, OldTelegramProxy? Telegram)
{
    public bool StartsWithWindows => Zapret?.StartsWithWindows == true || Telegram?.StartsWithWindows == true;
}

/// <summary>Only looks. Everything it reads can be written by any program, so nothing is trusted unchecked.</summary>
public interface IOldZapretFinder
{
    OldZapret? Find();
}

public interface IOldTelegramProxyFinder
{
    OldTelegramProxy? Find();

    /// <summary>Closes TgWsProxy and takes it out of Windows startup; its files and settings stay.
    /// Throws <see cref="UserFacingException"/> if it keeps running.</summary>
    Task RemoveAsync();
}

public interface IOldSetupImporter
{
    /// <summary>Null when there is nothing to offer or the user has already answered.</summary>
    OldSetup? Find();

    /// <summary>Copies the settings, then turns the old programs off. Does not start anything of ours: what should
    /// run is left in BypassWasOn and TelegramWasOn. Can be repeated after a <see cref="UserFacingException"/>.</summary>
    Task ImportAsync(OldSetup setup, bool startWithWindows);

    /// <summary>The user does not want it; never offer again.</summary>
    void Decline();
}

public sealed class OldSetupImporter(ISettingsStore settings, IBypassService bypass, IUserSites sites,
    IAutostart autostart, IOldZapretFinder zapretFinder, IOldTelegramProxyFinder telegramFinder) : IOldSetupImporter
{
    public OldSetup? Find()
    {
        if (settings.Current.OldSetupAnswered) return null;
        // Once our own link is in Telegram, another port and secret would break it.
        var telegram = settings.Current.TelegramPortUsed ? null : telegramFinder.Find();
        var setup = new OldSetup(zapretFinder.Find(), telegram);
        return setup is { Zapret: null, Telegram: null } ? null : setup;
    }

    public async Task ImportAsync(OldSetup setup, bool startWithWindows)
    {
        // Settings first: removing the old service also removes the only record of its strategy.
        if (setup.Zapret is { } zapret)
        {
            var strategy = bypass.Strategies
                .FirstOrDefault(s => s.Id.Equals(zapret.Strategy, StringComparison.OrdinalIgnoreCase))?.Id;
            var mode = bypass.YouTubeModes
                .Where(m => m.Id.Equals(zapret.YouTubeMode, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.Id).FirstOrDefault();
            if (zapret.Sites.Count > 0)
                sites.Save(sites.Load().Union(zapret.Sites, StringComparer.OrdinalIgnoreCase).ToList());
            settings.Update(s => s with
            {
                Strategy = strategy ?? s.Strategy,
                Games = zapret.Games,
                YouTubeMode = mode == bypass.DefaultYouTubeMode ? null : mode,
                BypassWasOn = (strategy ?? s.Strategy) is not null,
            });
        }
        if (setup.Telegram is { } telegram)
        {
            settings.Update(s => s with
            {
                TelegramPort = telegram.Port,
                TelegramSecret = telegram.Secret,
                TelegramPortUsed = true,
                TelegramWasOn = true,
            });
        }

        if (setup.Zapret is not null)
        {
            var conflicts = await Task.Run(bypass.FindConflicts).ConfigureAwait(false);
            await bypass.RemoveConflictsAsync(conflicts.Where(c => c.CanRemove)).ConfigureAwait(false);
        }
        if (setup.Telegram is not null) await telegramFinder.RemoveAsync().ConfigureAwait(false);
        if (startWithWindows) await autostart.SetAsync(true).ConfigureAwait(false);
        Decline();
    }

    public void Decline() => settings.Update(s => s with { OldSetupAnswered = true });
}

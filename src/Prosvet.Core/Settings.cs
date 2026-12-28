using System.Text.Json;
using System.Text.Json.Serialization;

namespace Prosvet.Core;

public enum GameMode { Off, On }

public sealed record AppSettings
{
    /// <summary>Strategy id (bat file name without extension); null until one is picked.</summary>
    public string? Strategy { get; init; }
    public GameMode Games { get; init; } = GameMode.Off;

    /// <summary>Mode name from service.bat; null means the default of the installed zapret version.</summary>
    public string? YouTubeMode { get; init; }

    /// <summary>What was on when the app last ran; used by <see cref="RestoreOnStart"/>.</summary>
    public bool BypassWasOn { get; init; }
    public bool TelegramWasOn { get; init; }
    public bool RestoreOnStart { get; init; } = true;

    public int TelegramPort { get; init; } = 1443;

    /// <summary>The proxy already ran on <see cref="TelegramPort"/>, so Telegram may have a link with it saved.</summary>
    public bool TelegramPortUsed { get; init; }

    /// <summary>32 hex characters, generated once so that the link saved in Telegram keeps working.</summary>
    public string? TelegramSecret { get; init; }

    /// <summary>The "still running in the tray" hint was shown.</summary>
    public bool TrayHintShown { get; init; }

    /// <summary>The offer to take over settings from separately installed programs was answered.</summary>
    public bool OldSetupAnswered { get; init; }
}

public interface ISettingsStore
{
    AppSettings Current { get; }
    void Update(Func<AppSettings, AppSettings> change);
}

public sealed class SettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _file;
    private readonly Lock _gate = new();

    public AppSettings Current { get; private set; }

    public SettingsStore(string file)
    {
        _file = file;
        Current = Load(file);
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_gate)
        {
            var next = change(Current);
            if (next == Current) return;
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
            File.Move(temp, _file, overwrite: true);
            Current = next;
        }
    }

    private static AppSettings Load(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }
}

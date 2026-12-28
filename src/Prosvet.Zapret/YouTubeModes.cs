using System.Text;

namespace Prosvet.Zapret;

internal sealed record YouTubeMode(string Id, string Title, string Options, string Profile);

/// <summary>YouTube WS modes parsed from service.bat so a zapret update can change them.</summary>
internal sealed class YouTubeModes
{
    private const string ModeDirective = "call :youtube_ws_mode";

    private static readonly YouTubeModes DisabledOnly = new(
        [new YouTubeMode("disabled", TitleFor("disabled"), "", "")],
        "disabled");

    public IReadOnlyList<YouTubeMode> Modes { get; }
    public string DefaultMode { get; }

    private YouTubeModes(IReadOnlyList<YouTubeMode> modes, string defaultMode)
    {
        Modes = modes;
        DefaultMode = defaultMode;
    }

    public static YouTubeModes Parse(string serviceBatPath)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(serviceBatPath, Encoding.UTF8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return DisabledOnly;
        }

        string? optionsTemplate = null;
        string? appendTemplate = null;
        string? profileTemplate = null;
        string? requestedDefault = null;
        var definitions = new List<(string Id, string Actions, string Extra)>();

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("::", StringComparison.Ordinal)) continue;

            if (TryParseSetStatement(line, "YoutubeWSOptions", out var optionsValue))
            {
                if (optionsValue.Contains("%YoutubeWSExtra%", StringComparison.OrdinalIgnoreCase))
                {
                    appendTemplate ??= optionsValue;
                }
                else if (optionsValue.StartsWith("--", StringComparison.Ordinal))
                {
                    optionsTemplate ??= optionsValue;
                }
                continue;
            }

            if (TryParseSetStatement(line, "YoutubeWSProfile", out var profileValue) &&
                profileValue.StartsWith("--", StringComparison.Ordinal))
            {
                profileTemplate ??= profileValue;
                continue;
            }

            if (line.StartsWith("if not exist", StringComparison.OrdinalIgnoreCase) &&
                TryParseSetStatement(line, "YoutubeWSRequestedMode", out var defaultFromLine))
            {
                requestedDefault = defaultFromLine.Trim();
                continue;
            }

            if (line.StartsWith(ModeDirective, StringComparison.OrdinalIgnoreCase) &&
                (line.Length == ModeDirective.Length || char.IsWhiteSpace(line[ModeDirective.Length])))
            {
                var tokens = Tokenize(line[ModeDirective.Length..]);
                if (tokens.Count > 0 && tokens[0].Length > 0)
                {
                    definitions.Add((
                        tokens[0],
                        tokens.Count > 1 ? tokens[1] : "",
                        tokens.Count > 2 ? tokens[2] : ""));
                }
            }
        }

        if (optionsTemplate is null || appendTemplate is null || profileTemplate is null ||
            requestedDefault is null || definitions.Count == 0)
        {
            return DisabledOnly;
        }

        var hasDisabled = definitions.Any(d => d.Id.Equals("disabled", StringComparison.OrdinalIgnoreCase));
        var modes = new List<YouTubeMode>(definitions.Count + 1);
        if (!hasDisabled) modes.Add(new YouTubeMode("disabled", TitleFor("disabled"), "", ""));

        foreach (var (id, actions, extra) in definitions)
        {
            if (id.Equals("disabled", StringComparison.OrdinalIgnoreCase))
            {
                modes.Add(new YouTubeMode(id, TitleFor("disabled"), "", ""));
                continue;
            }

            var options = optionsTemplate;
            if (extra.Length > 0)
            {
                options = appendTemplate
                    .Replace("%YoutubeWSOptions%", optionsTemplate, StringComparison.OrdinalIgnoreCase)
                    .Replace("%YoutubeWSExtra%", extra, StringComparison.OrdinalIgnoreCase);
            }
            options = options.Trim();

            var profile = profileTemplate
                .Replace("%YoutubeWSActions%", actions, StringComparison.OrdinalIgnoreCase)
                .Trim();

            modes.Add(new YouTubeMode(id, TitleFor(id), options, profile));
        }

        var defaultMode = modes.FirstOrDefault(m => m.Id.Equals(requestedDefault, StringComparison.OrdinalIgnoreCase))?.Id
            ?? modes.FirstOrDefault(m => m.Id.Equals("disabled", StringComparison.OrdinalIgnoreCase))?.Id
            ?? modes[0].Id;

        return new YouTubeModes(modes, defaultMode);
    }

    public YouTubeMode Resolve(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var found = Modes.FirstOrDefault(m => m.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found is not null) return found;
        }
        return Modes.First(m => m.Id.Equals(DefaultMode, StringComparison.OrdinalIgnoreCase));
    }

    private static string TitleFor(string id) => id.ToLowerInvariant() switch
    {
        "disabled" => "Выключен",
        "ws-disorder" => "Обычный",
        "ws-disorder2" => "Обычный 2",
        "ws-fake" => "С подменой",
        _ => id,
    };

    private static bool TryParseSetStatement(string line, string name, out string value)
    {
        value = "";
        var marker = line.IndexOf("set \"", StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return false;
        var rest = line[(marker + 5)..].TrimEnd();
        if (rest.Length < 2 || !rest.EndsWith('"')) return false;
        var inner = rest[..^1];
        var equals = inner.IndexOf('=');
        if (equals <= 0) return false;
        if (!inner[..equals].Equals(name, StringComparison.OrdinalIgnoreCase)) return false;
        value = inner[(equals + 1)..];
        return true;
    }

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;

        foreach (var c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }

        if (hasToken) tokens.Add(current.ToString());
        return tokens;
    }
}

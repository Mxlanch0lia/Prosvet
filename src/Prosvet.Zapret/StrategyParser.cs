using System.Text;
using System.Text.RegularExpressions;
using Prosvet.Core;

namespace Prosvet.Zapret;

/// <summary>Builds the winws2.exe command line from a general*.bat file.</summary>
internal static class StrategyParser
{
    private const string ExeMarker = "winws2.exe\"";
    private static readonly Regex Placeholder = new("%[A-Za-z0-9_]+%", RegexOptions.CultureInvariant);

    public static string BuildCommandLine(
        string batPath, string zapretDir, GameMode games, string youtubeOptions, string youtubeProfile)
    {
        var name = Path.GetFileNameWithoutExtension(batPath);
        var lines = ReadLines(batPath, name);
        var (startIndex, markerEnd) = FindStartLine(lines);
        if (startIndex < 0)
        {
            throw new UserFacingException(
                $"Не удалось найти команду запуска в способе «{name}». Подберите другой способ.");
        }

        var parts = new List<string>();
        var current = lines[startIndex][markerEnd..];
        var next = startIndex + 1;
        while (true)
        {
            var withoutTrailing = current.TrimEnd();
            var continues = withoutTrailing.EndsWith('^');
            var segment = (continues ? withoutTrailing[..^1] : current).Trim();
            if (segment.Length > 0) parts.Add(segment);
            if (!continues) break;

            while (next < lines.Length && string.IsNullOrWhiteSpace(lines[next])) next++;
            if (next >= lines.Length) break;
            current = lines[next];
            next++;
        }

        var game = games == GameMode.On ? "1024-65535" : "12";
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["%BIN%"] = DirectoryWithSlash(zapretDir, "bin"),
            ["%LISTS%"] = DirectoryWithSlash(zapretDir, "lists"),
            ["%LUA%"] = DirectoryWithSlash(zapretDir, "lua"),
            ["%GameFilter%"] = game,
            ["%GameFilterTCP%"] = game,
            ["%GameFilterUDP%"] = game,
            ["%YoutubeWSOptions%"] = youtubeOptions,
            ["%YoutubeWSProfile%"] = youtubeProfile,
        };

        var command = string.Join(" ", parts);
        var result = Placeholder.Replace(command, match =>
            values.TryGetValue(match.Value, out var replacement) ? replacement : match.Value);

        var leftover = Placeholder.Match(result);
        if (leftover.Success)
        {
            throw new UserFacingException(
                $"Не удалось подготовить способ «{name}»: неизвестный параметр {leftover.Value}. Подберите другой способ.");
        }

        return result;
    }

    private static string[] ReadLines(string batPath, string name)
    {
        try
        {
            return File.ReadAllLines(batPath, Encoding.UTF8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new UserFacingException(
                $"Не удалось прочитать способ «{name}». Подберите другой способ.", e);
        }
    }

    private static (int Index, int MarkerEnd) FindStartLine(string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!line.StartsWith("start ", StringComparison.OrdinalIgnoreCase)) continue;
            var marker = line.IndexOf(ExeMarker, StringComparison.OrdinalIgnoreCase);
            if (marker >= 0) return (i, marker + ExeMarker.Length);
        }
        return (-1, 0);
    }

    private static string DirectoryWithSlash(string root, string child)
    {
        var full = Path.GetFullPath(Path.Combine(root, child));
        return Path.TrimEndingDirectorySeparator(full) + Path.DirectorySeparatorChar;
    }
}

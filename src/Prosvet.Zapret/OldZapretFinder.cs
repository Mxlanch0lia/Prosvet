using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Prosvet.Core;

namespace Prosvet.Zapret;

/// <param name="ownRoot">Our data folder; a winws2 that runs from it is ours.</param>
public sealed class OldZapretFinder : IOldZapretFinder
{
    private const string ServiceKeyPath = @"SYSTEM\CurrentControlSet\Services\zapret";
    private const string StrategyValueName = "zapret-discord-youtube";
    private const int MaxFileBytes = 1024 * 1024;
    private const int MaxSites = 5000;

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();
    private static readonly Regex YouTubeModeLine = new(@"^mode=[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant);

    private readonly string _ownPrefix;

    public OldZapretFinder(string ownRoot)
    {
        _ownPrefix = OwnPrefix(ownRoot);
    }

    public OldZapret? Find()
    {
        try
        {
            if (TryReadService(out var fromService)) return fromService;
            return FindRunning();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool TryReadService(out OldZapret? result)
    {
        result = null;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(ServiceKeyPath, writable: false);
            if (key is null) return false;

            var start = key.GetValue("Start");
            var startsWithWindows = start is int startValue && startValue == 2;
            var exePath = ParseExePath(key.GetValue("ImagePath") as string);
            var strategy = key.GetValue(StrategyValueName) as string;

            if (exePath is not null && TryLocate(exePath, out var folder, out var exeName))
            {
                result = Read(folder, exeName, strategy, startsWithWindows);
            }
            else
            {
                result = new OldZapret(null, GameMode.Off, null, [], startsWithWindows);
            }
            return true;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException
                                       or PlatformNotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    private OldZapret? FindRunning()
    {
        foreach (var processName in new[] { "winws2", "winws" })
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(processName);
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                continue;
            }

            try
            {
                foreach (var process in processes)
                {
                    string? exePath;
                    try
                    {
                        exePath = process.MainModule?.FileName;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (exePath is null || !TryLocate(exePath, out var folder, out var exeName)) continue;
                    return Read(folder, exeName, null, false);
                }
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }
        return null;
    }

    private bool TryLocate(string exePath, out string folder, out string exeName)
    {
        folder = "";
        exeName = "";
        string full;
        try
        {
            full = Path.GetFullPath(exePath);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            return false;
        }

        var name = Path.GetFileName(full);
        if (!name.Equals("winws2.exe", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("winws.exe", StringComparison.OrdinalIgnoreCase)) return false;

        var bin = Path.GetDirectoryName(full);
        if (bin is null || !Path.GetFileName(bin).Equals("bin", StringComparison.OrdinalIgnoreCase)) return false;

        var parent = Path.GetDirectoryName(bin);
        if (string.IsNullOrEmpty(parent)) return false;
        if (_ownPrefix.Length > 0 && full.StartsWith(_ownPrefix, StringComparison.OrdinalIgnoreCase)) return false;

        folder = parent;
        exeName = name;
        return true;
    }

    private static string OwnPrefix(string ownRoot)
    {
        if (string.IsNullOrWhiteSpace(ownRoot)) return "";
        try
        {
            var full = Path.GetFullPath(ownRoot);
            return Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            return "";
        }
    }

    internal static string? ParseExePath(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return null;

        string value;
        try
        {
            value = Environment.ExpandEnvironmentVariables(imagePath).Trim();
        }
        catch (ArgumentException)
        {
            return null;
        }
        if (value.Length == 0) return null;

        if (value[0] == '"')
        {
            var close = value.IndexOf('"', 1);
            if (close < 0) return null;
            var quoted = value[1..close].Trim();
            return quoted.Length > 0 ? quoted : null;
        }

        var end = FindExeEnd(value);
        if (end < 0) return null;
        var path = value[..end].Trim();
        return path.Length > 0 ? path : null;
    }

    private static int FindExeEnd(string value)
    {
        var best = -1;
        foreach (var name in new[] { "winws2.exe", "winws.exe" })
        {
            var index = value.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            while (index >= 0)
            {
                var before = index == 0 || value[index - 1] is '\\' or '/';
                var end = index + name.Length;
                var after = end == value.Length || char.IsWhiteSpace(value[end]) || value[end] == '"';
                if (before && after)
                {
                    if (best < 0 || end < best) best = end;
                    break;
                }
                index = value.IndexOf(name, index + 1, StringComparison.OrdinalIgnoreCase);
            }
        }
        return best;
    }

    internal static OldZapret Read(string folder, string exeName, string? strategy, bool startsWithWindows)
    {
        var isV2 = exeName.Equals("winws2.exe", StringComparison.OrdinalIgnoreCase);
        if (!isV2 && !exeName.Equals("winws.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new OldZapret(null, GameMode.Off, null, [], startsWithWindows);
        }

        var normalizedStrategy = isV2 ? NormalizeStrategy(strategy) : null;
        if (string.IsNullOrWhiteSpace(folder))
        {
            return new OldZapret(normalizedStrategy, GameMode.Off, null, [], startsWithWindows);
        }

        try
        {
            var games = ParseGames(ReadText(Path.Combine(folder, "utils", "game_filter.enabled")));
            var youtube = isV2 ? ParseYouTube(ReadText(Path.Combine(folder, "utils", "youtube_ws.enabled"))) : null;
            var sites = ParseSites(ReadText(Path.Combine(folder, "lists", "list-general-user.txt")));
            return new OldZapret(normalizedStrategy, games, youtube, sites, startsWithWindows);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            return new OldZapret(normalizedStrategy, GameMode.Off, null, [], startsWithWindows);
        }
    }

    private static string? NormalizeStrategy(string? raw)
    {
        if (raw is null) return null;
        var value = raw.Trim();
        if (value.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)) value = value[..^4].Trim();
        if (value.Length is 0 or > 100) return null;
        if (value.IndexOfAny(InvalidFileNameChars) >= 0) return null;
        return value;
    }

    private static GameMode ParseGames(string? text)
    {
        if (text is null) return GameMode.Off;

        string? mode = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            var equals = line.IndexOf('=');
            if (equals >= 0)
            {
                var key = line[..equals].Trim();
                if (!key.Equals("mode", StringComparison.OrdinalIgnoreCase)) continue;
                mode = line[(equals + 1)..].Trim();
            }
            else
            {
                mode = line;
            }
        }

        return mode is not null &&
               (mode.Equals("all", StringComparison.OrdinalIgnoreCase) ||
                mode.Equals("tcp", StringComparison.OrdinalIgnoreCase) ||
                mode.Equals("udp", StringComparison.OrdinalIgnoreCase))
            ? GameMode.On
            : GameMode.Off;
    }

    private static string? ParseYouTube(string? text)
    {
        if (text is null) return null;

        string? mode = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (YouTubeModeLine.IsMatch(line)) mode = line[5..];
        }
        return mode;
    }

    private static IReadOnlyList<string> ParseSites(string? text)
    {
        if (text is null) return [];

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw;
            var hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            line = line.Trim();
            if (line.Length == 0) continue;

            var normalized = UserSites.Normalize(line);
            if (normalized is null || normalized.Equals(UserSites.Placeholder, StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(normalized)) continue;

            result.Add(normalized);
            if (result.Count >= MaxSites) break;
        }
        return result;
    }

    private static string? ReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxFileBytes) return null;

            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + read > MaxFileBytes) return null;
                buffer.Write(chunk, 0, read);
            }

            var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or SecurityException)
        {
            return null;
        }
    }
}

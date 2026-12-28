using System.Globalization;
using System.Text;
using Prosvet.Core;

namespace Prosvet.Zapret;

public sealed class UserSites : IUserSites
{
    internal const string CommentLine = "# Never leave this file empty";
    internal const string Placeholder = "domain.example.abc";

    private static readonly IdnMapping Idn = new();
    private readonly string _file;

    public UserSites(AppPaths paths)
    {
        _file = Path.Combine(paths.Zapret, "lists", "list-general-user.txt");
    }

    public IReadOnlyList<string> Load()
    {
        if (!File.Exists(_file)) return [];

        var result = new List<string>();
        foreach (var raw in File.ReadAllLines(_file, Encoding.UTF8))
        {
            var line = raw;
            var hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            line = line.Trim();
            if (line.Length == 0 || line.Equals(Placeholder, StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                line = Idn.GetUnicode(line).ToLowerInvariant();
            }
            catch (ArgumentException)
            {
                // Keep a malformed stored line visible so the user can fix it.
            }
            result.Add(line);
        }
        return result;
    }

    public void Save(IEnumerable<string> lines)
    {
        var domains = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var original in lines)
        {
            var line = original.Trim();
            if (line.Length == 0) continue;

            var normalized = Normalize(line);
            if (normalized is null)
            {
                throw new UserFacingException(
                    $"Строка «{line}» не похожа на адрес сайта. Укажите адрес вида site.ru.");
            }
            if (normalized.Equals(Placeholder, StringComparison.OrdinalIgnoreCase)) continue;
            if (seen.Add(normalized)) domains.Add(normalized);
        }

        var directory = Path.GetDirectoryName(_file);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var text = new StringBuilder();
        text.Append(CommentLine).Append("\r\n");
        text.Append(Placeholder).Append("\r\n");
        foreach (var domain in domains) text.Append(domain).Append("\r\n");

        File.WriteAllText(_file, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    internal static string? Normalize(string input)
    {
        var value = input;

        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            if (!IsValidScheme(value[..scheme])) return null;
            value = value[(scheme + 3)..];
        }
        else if (value.StartsWith("//", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        var cut = value.IndexOfAny(['/', '?', '#']);
        if (cut >= 0) value = value[..cut];

        var colon = value.LastIndexOf(':');
        if (colon >= 0)
        {
            if (value.IndexOf(':') != colon) return null;
            var port = value[(colon + 1)..];
            if (port.Length == 0 || !port.All(char.IsAsciiDigit)) return null;
            value = value[..colon];
        }

        value = value.TrimEnd('.');
        if (value.Length == 0) return null;
        value = value.ToLowerInvariant();

        while (true)
        {
            if (value.StartsWith("www.", StringComparison.Ordinal))
            {
                value = value[4..];
            }
            else if (value.StartsWith("*.", StringComparison.Ordinal))
            {
                value = value[2..];
            }
            else
            {
                break;
            }
        }

        if (value.Length == 0) return null;

        string ascii;
        try
        {
            ascii = Idn.GetAscii(value).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }

        return IsValidAsciiDomain(ascii) ? ascii : null;
    }

    private static bool IsValidScheme(string scheme)
    {
        if (scheme.Length == 0 || !char.IsAsciiLetter(scheme[0])) return false;
        foreach (var c in scheme)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.')) return false;
        }
        return true;
    }

    private static bool IsValidAsciiDomain(string domain)
    {
        if (domain.Length is 0 or > 253) return false;
        var labels = domain.Split('.');
        if (labels.Length < 2) return false;

        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63) return false;
            if (label[0] == '-' || label[^1] == '-') return false;
            foreach (var c in label)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c != '-') return false;
            }
        }

        var tld = labels[^1];
        return !tld.All(char.IsAsciiDigit);
    }
}

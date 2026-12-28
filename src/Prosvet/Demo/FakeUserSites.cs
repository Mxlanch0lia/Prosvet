using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeUserSites : IUserSites
{
    private readonly Lock _gate = new();
    private List<string> _sites = ["example.com", "my-site.ru"];

    public IReadOnlyList<string> Load()
    {
        lock (_gate) return [.. _sites];
    }

    public void Save(IEnumerable<string> lines)
    {
        var result = new List<string>();
        var number = 0;
        foreach (var raw in lines)
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var host = line;
            if (line.Contains("://", StringComparison.Ordinal))
            {
                if (!Uri.TryCreate(line, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                    string.IsNullOrWhiteSpace(uri.Host))
                    throw new UserFacingException($"Строка {number}: «{line}» не похожа на сайт. Напишите адрес вида site.ru.");
                host = uri.Host;
            }
            else
            {
                var slash = host.IndexOfAny(['/', '?', '#']);
                if (slash >= 0) host = host[..slash];
                var colon = host.IndexOf(':');
                if (colon >= 0) host = host[..colon];
            }

            host = host.Trim().TrimEnd('.').ToLowerInvariant();
            if (Uri.CheckHostName(host) != UriHostNameType.Dns || !host.Contains('.'))
                throw new UserFacingException($"Строка {number}: «{line}» не похожа на сайт. Напишите адрес вида site.ru.");
            result.Add(host);
        }

        lock (_gate) _sites = result;
    }
}

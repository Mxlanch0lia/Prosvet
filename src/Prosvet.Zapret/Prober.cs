using System.Net;
using System.Net.Security;
using System.Security.Authentication;

namespace Prosvet.Zapret;

internal enum TlsVersion
{
    Tls12,
    Tls13,
}

internal interface IProber
{
    Task<bool> ProbeAsync(string url, TlsVersion tls, CancellationToken ct);
}

/// <summary>One probe is one GET over a fresh connection with a fixed TLS version.</summary>
internal sealed class Prober : IProber
{
    private const int MaxBodyBytes = 64 * 1024;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    public async Task<bool> ProbeAsync(string url, TlsVersion tls, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            using var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.Zero,
                PooledConnectionIdleTimeout = TimeSpan.Zero,
                ConnectTimeout = ProbeTimeout,
                SslOptions = new SslClientAuthenticationOptions
                {
                    EnabledSslProtocols = tls == TlsVersion.Tls13 ? SslProtocols.Tls13 : SslProtocols.Tls12,
                },
            };
            using var client = new HttpClient(handler) { Timeout = ProbeTimeout };
            using var request = new HttpRequestMessage(HttpMethod.Get, url)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");

            using var response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            await using var stream = await response.Content
                .ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);

            var buffer = new byte[8192];
            var total = 0;
            while (total < MaxBodyBytes)
            {
                var chunk = Math.Min(buffer.Length, MaxBodyBytes - total);
                var read = await stream.ReadAsync(buffer.AsMemory(0, chunk), timeout.Token).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
            }
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Any network, TLS or connection error means the probe failed.
            return false;
        }
    }
}

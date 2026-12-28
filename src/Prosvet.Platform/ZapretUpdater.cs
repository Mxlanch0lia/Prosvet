using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Prosvet.Core;

namespace Prosvet.Platform;

public sealed class ZapretUpdater : IZapretUpdater
{
    private const string UserAgent = "zapret-updater";
    private const string LatestUrl = "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/latest";
    private const string TagsUrl = "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/tags/";
    private const string ReleaseDownloadPrefix =
        "https://github.com/Flowseal/zapret-discord-youtube/releases/download/";
    private const long MaxDownloadBytes = 50L * 1024 * 1024;

    private readonly AppPaths _paths;
    private readonly HttpClient _http;
    private readonly Func<bool> _isBypassOn;
    private readonly Func<string, bool> _isCompatible;

    /// <param name="isCompatible">Gets the unpacked update; false keeps the installed version.</param>
    public ZapretUpdater(AppPaths paths, HttpMessageHandler handler, Func<bool> isBypassOn,
        Func<string, bool> isCompatible)
    {
        _paths = paths;
        _http = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _isBypassOn = isBypassOn;
        _isCompatible = isCompatible;
    }

    public string InstalledVersion
    {
        get
        {
            var marker = Path.Combine(_paths.Zapret, FolderSwap.VersionMarker);
            if (!File.Exists(marker)) return "0.0.0";
            var text = File.ReadAllText(marker).Trim();
            return text.Length == 0 ? "0.0.0" : text;
        }
    }

    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = CreateRequest(LatestUrl);
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new UserFacingException(
                    "Не удалось проверить обновления. Проверьте подключение к интернету и попробуйте позже.");
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token)
                .ConfigureAwait(false);
            var root = document.RootElement;
            var tag = GetString(root, "tag_name");
            var pageUrl = GetString(root, "html_url");
            if (tag is null || pageUrl is null)
                throw new UserFacingException(
                    "Сервер обновлений вернул неожиданный ответ. Попробуйте проверить обновления позже.");

            var version = NormalizeVersion(tag);
            if (!Version.TryParse(version, out var latest))
                throw new UserFacingException(
                    "Сервер обновлений вернул непонятный номер версии. Попробуйте проверить обновления позже.");
            if (!Version.TryParse(InstalledVersion, out var installed))
                installed = new Version(0, 0);
            if (installed.CompareTo(latest) >= 0) return null;
            return new UpdateInfo(version, pageUrl);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UserFacingException(
                "Не удалось проверить обновления: сервер не ответил вовремя. Проверьте подключение к интернету и попробуйте снова.");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException)
        {
            throw new UserFacingException(
                "Не удалось проверить обновления. Проверьте подключение к интернету и попробуйте снова.", e);
        }
    }

    public async Task InstallAsync(UpdateInfo update, IProgress<double> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (_isBypassOn())
            throw new UserFacingException("Сначала выключите обход блокировок, затем повторите обновление.");

        var version = NormalizeVersion(update.Version);
        if (!Version.TryParse(version, out _))
            throw new UserFacingException("Не удалось установить обновление: неверный номер версии.");

        string? tempZip = null;
        string? staging = null;
        var committed = false;
        try
        {
            SecureDirectory.Ensure(_paths.Root);
            var asset = await FindAssetAsync(version, ct).ConfigureAwait(false);
            tempZip = Path.Combine(_paths.Root, $"zapret-update-{Guid.NewGuid():N}.zip");
            await DownloadAsync(asset, tempZip, progress, ct).ConfigureAwait(false);

            if (_isBypassOn())
                throw new UserFacingException("Сначала выключите обход блокировок, затем повторите обновление.");

            staging = FolderSwap.CreateStaging(_paths.Zapret);
            ExtractZip(tempZip, staging, ct);
            var layoutRoot = ResolveLayout(staging);
            if (!string.Equals(layoutRoot, staging, StringComparison.OrdinalIgnoreCase))
                FlattenSingleFolder(staging, layoutRoot);
            if (!IsValidLayout(staging))
                throw new UserFacingException(
                    "В архиве обновления нет нужных файлов. Обновление не установлено.");
            if (!_isCompatible(staging))
                throw new UserFacingException(
                    "Новая версия «Запрета» устроена иначе, и «Просвет» пока не умеет с ней работать. Осталась прежняя версия.");
            File.WriteAllText(Path.Combine(staging, FolderSwap.VersionMarker), version);
            ct.ThrowIfCancellationRequested();
            FolderSwap.Commit(_paths.Zapret, preserveUserLists: true);
            committed = true;
            progress?.Report(1.0);
        }
        catch (UserFacingException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
                                       or InvalidDataException or JsonException)
        {
            throw new UserFacingException(
                "Не удалось установить обновление. Установленная версия осталась без изменений. Проверьте подключение к интернету и попробуйте снова.",
                e);
        }
        finally
        {
            if (!committed && staging is not null)
            {
                try
                {
                    FolderSwap.DeleteDirectory(staging);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A leftover staging folder is removed by FolderSwap.CreateStaging next time.
                }
            }
            if (tempZip is not null)
            {
                try
                {
                    if (File.Exists(tempZip)) File.Delete(tempZip);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A leftover temporary archive does not affect the installed version.
                }
            }
        }
    }

    private async Task<AssetInfo> FindAssetAsync(string version, CancellationToken ct)
    {
        using var request = CreateRequest(TagsUrl + Uri.EscapeDataString(version));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new UserFacingException(
                "Не удалось получить сведения об обновлении. Проверьте подключение к интернету и попробуйте снова.");

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("assets", out var assets) ||
            assets.ValueKind != JsonValueKind.Array)
        {
            throw new UserFacingException(
                "Сервер обновлений вернул неожиданный ответ. Попробуйте установить обновление позже.");
        }

        var expectedName = $"zapret-discord-youtube-{version}.zip";
        JsonElement? match = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind == JsonValueKind.Object && GetString(asset, "name") == expectedName)
            {
                match = asset;
                break;
            }
        }
        if (match is null)
            throw new UserFacingException("В обновлении не найден файл программы. Обновление не установлено.");

        var url = GetString(match.Value, "browser_download_url");
        if (url is null || !url.StartsWith(ReleaseDownloadPrefix, StringComparison.Ordinal))
            throw new UserFacingException("Обновление ссылается на посторонний сайт. Установка отменена.");

        var digest = GetString(match.Value, "digest");
        if (digest is null || !TryParseDigest(digest, out var sha256))
            throw new UserFacingException(
                "В обновлении нет контрольной суммы файла, поэтому установить его безопасно нельзя. Обновление не установлено.");

        if (match.Value.TryGetProperty("size", out var sizeElement) &&
            sizeElement.ValueKind == JsonValueKind.Number &&
            sizeElement.TryGetInt64(out var size) &&
            size > MaxDownloadBytes)
        {
            throw new UserFacingException("Файл обновления слишком большой. Обновление не установлено.");
        }

        return new AssetInfo(url, sha256);
    }

    private async Task DownloadAsync(AssetInfo asset, string destination, IProgress<double>? progress,
        CancellationToken ct)
    {
        using var request = CreateRequest(asset.Url);
        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new UserFacingException(
                "Не удалось скачать обновление. Проверьте подключение к интернету и попробуйте снова.");

        var total = response.Content.Headers.ContentLength;
        if (total is > MaxDownloadBytes)
            throw new UserFacingException("Файл обновления слишком большой. Обновление не установлено.");

        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, useAsync: true);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long written = 0;
        var lastPercent = -1;
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0) break;
            written += read;
            if (written > MaxDownloadBytes)
                throw new UserFacingException("Файл обновления слишком большой. Обновление не установлено.");
            sha.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            if (total is > 0)
            {
                var percent = (int)Math.Clamp(written * 100 / total.Value, 0, 100);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress?.Report(Math.Min(1.0, (double)written / total.Value) * 0.9);
                }
            }
        }
        await target.FlushAsync(ct).ConfigureAwait(false);
        var actual = Convert.ToHexString(sha.GetHashAndReset());
        if (!string.Equals(actual, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException("Скачанный файл обновления повреждён. Попробуйте ещё раз.");
        progress?.Report(0.9);
    }

    private static void ExtractZip(string zipPath, string staging, CancellationToken ct)
    {
        var root = Path.GetFullPath(staging);
        var rootWithSeparator = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = entry.FullName;
            if (string.IsNullOrEmpty(name)) continue;
            var path = SafeCombine(rootWithSeparator, name);
            if (name.EndsWith('/') || name.EndsWith('\\'))
            {
                Directory.CreateDirectory(path);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: true);
        }
    }

    private static string SafeCombine(string rootWithSeparator, string entryName)
    {
        if (Path.IsPathRooted(entryName) || entryName.Contains(':'))
            throw InvalidArchive();
        var full = Path.GetFullPath(Path.Combine(rootWithSeparator, entryName.Replace('\\', '/')));
        if (!full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw InvalidArchive();
        return full;
    }

    private static UserFacingException InvalidArchive() =>
        new("Архив обновления содержит недопустимые пути. Обновление не установлено.");

    private static string ResolveLayout(string staging)
    {
        if (IsValidLayout(staging)) return staging;
        var directories = Directory.GetDirectories(staging);
        if (directories.Length == 1 && Directory.GetFiles(staging).Length == 0 && IsValidLayout(directories[0]))
            return directories[0];
        throw new UserFacingException("В архиве обновления нет нужных файлов. Обновление не установлено.");
    }

    private static void FlattenSingleFolder(string staging, string folder)
    {
        foreach (var entry in Directory.GetFileSystemEntries(folder))
        {
            var destination = Path.Combine(staging, Path.GetFileName(entry));
            if (Directory.Exists(entry)) Directory.Move(entry, destination);
            else File.Move(entry, destination);
        }
        Directory.Delete(folder);
    }

    private static bool IsValidLayout(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "bin", "winws2.exe"))) return false;
        if (!File.Exists(Path.Combine(folder, "bin", "WinDivert64.sys"))) return false;
        if (!Directory.Exists(Path.Combine(folder, "lists"))) return false;
        if (!File.Exists(Path.Combine(folder, "service.bat"))) return false;
        return Directory.EnumerateFiles(folder, "general*.bat", SearchOption.TopDirectoryOnly).Any();
    }

    private static bool TryParseDigest(string digest, out string sha256)
    {
        const string prefix = "sha256:";
        sha256 = "";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var hex = digest[prefix.Length..].Trim();
        if (hex.Length != 64 || !hex.All(char.IsAsciiHexDigit)) return false;
        sha256 = hex.ToLowerInvariant();
        return true;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string NormalizeVersion(string version)
    {
        var text = version.Trim();
        return text.Length > 0 && (text[0] == 'v' || text[0] == 'V') ? text[1..] : text;
    }

    private static HttpRequestMessage CreateRequest(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return request;
    }

    private sealed record AssetInfo(string Url, string Sha256);
}

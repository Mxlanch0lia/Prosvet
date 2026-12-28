using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Prosvet.Core;
using Prosvet.Platform;

namespace Prosvet.Platform.Tests;

public sealed class ZapretUpdaterTests
{
    private const string LatestUrl =
        "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/latest";
    private const string TagsBase =
        "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/tags/";
    private const string DownloadBase =
        "https://github.com/Flowseal/zapret-discord-youtube/releases/download/";

    [Fact]
    public async Task CheckAsync_ReturnsNewerVersionAndNullWhenCurrent()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var handler = new FakeHandler();
        handler.Routes[LatestUrl] = () => JsonResponse(
            "{\"tag_name\":\"v2.1.0\",\"html_url\":\"https://github.com/Flowseal/zapret-discord-youtube/releases/tag/v2.1.0\"}");
        var updater = new ZapretUpdater(paths, handler, () => false, _ => true);

        var update = await updater.CheckAsync(CancellationToken.None);

        Assert.NotNull(update);
        Assert.Equal("2.1.0", update!.Version);
        Assert.Equal("https://github.com/Flowseal/zapret-discord-youtube/releases/tag/v2.1.0", update.PageUrl);
        Assert.Equal("zapret-updater", handler.LastUserAgent);

        File.WriteAllText(Path.Combine(paths.Zapret, ".prosvet-version"), "2.1.0");
        Assert.Null(await updater.CheckAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CheckAsync_OfflineThrowsUserFacingException()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var handler = new FakeHandler { Throw = new HttpRequestException("offline") };
        var updater = new ZapretUpdater(paths, handler, () => false, _ => true);

        await Assert.ThrowsAsync<UserFacingException>(() => updater.CheckAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallAsync_InstallsGoodZipInBothLayoutsAndKeepsUserLists(bool nestedFolder)
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var zip = BuildZip(nestedFolder);
        var digest = "sha256:" + Sha256(zip);
        var handler = new FakeHandler();
        handler.Routes[TagsBase + "2.1.0"] = () => JsonResponse(ReleaseJson("2.1.0", "zapret-discord-youtube-2.1.0.zip",
            DownloadBase + "2.1.0/zapret-discord-youtube-2.1.0.zip", digest, zip.Length));
        handler.Routes[DownloadBase + "2.1.0/zapret-discord-youtube-2.1.0.zip"] = () => BytesResponse(zip);
        var updater = new ZapretUpdater(paths, handler, () => false, _ => true);
        var progress = new RecordingProgress();

        await updater.InstallAsync(new UpdateInfo("2.1.0", "page"), progress, CancellationToken.None);

        Assert.Equal("2.1.0", updater.InstalledVersion);
        Assert.True(File.Exists(Path.Combine(paths.Zapret, "bin", "winws2.exe")));
        Assert.True(File.Exists(Path.Combine(paths.Zapret, "bin", "WinDivert64.sys")));
        Assert.True(File.Exists(Path.Combine(paths.Zapret, "service.bat")));
        Assert.True(File.Exists(Path.Combine(paths.Zapret, "general.bat")));
        Assert.Equal("new default list",
            File.ReadAllText(Path.Combine(paths.Zapret, "lists", "list-general.txt")));
        Assert.Equal("my-site.ru",
            File.ReadAllText(Path.Combine(paths.Zapret, "lists", "list-general-user.txt")));
        Assert.False(File.Exists(Path.Combine(paths.Zapret, "old.txt")));
        Assert.False(Directory.Exists(paths.Zapret + ".old"));
        Assert.False(Directory.Exists(paths.Zapret + ".new"));
        Assert.False(Directory.Exists(Path.Combine(paths.Zapret, "zapret-discord-youtube-2.1.0")));
        Assert.Empty(Directory.GetFiles(paths.Root, "*.zip"));
        Assert.Contains(progress.Values, value => value >= 0.99);
    }

    [Fact]
    public async Task InstallAsync_WrongDigestKeepsOldVersion()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var zip = BuildZip(false);
        var badDigest = "sha256:" + new string('0', 64);
        var handler = new FakeHandler();
        handler.Routes[TagsBase + "2.1.0"] = () => JsonResponse(ReleaseJson("2.1.0",
            "zapret-discord-youtube-2.1.0.zip",
            DownloadBase + "2.1.0/zapret-discord-youtube-2.1.0.zip", badDigest, zip.Length));
        handler.Routes[DownloadBase + "2.1.0/zapret-discord-youtube-2.1.0.zip"] = () => BytesResponse(zip);
        var updater = new ZapretUpdater(paths, handler, () => false, _ => true);

        await Assert.ThrowsAsync<UserFacingException>(() =>
            updater.InstallAsync(new UpdateInfo("2.1.0", "page"), new RecordingProgress(), CancellationToken.None));

        AssertOldVersionKept(paths);
        Assert.Empty(Directory.GetFiles(paths.Root, "*.zip"));
    }

    [Fact]
    public async Task InstallAsync_MissingDigestIsRefusedBeforeDownload()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var zip = BuildZip(false);
        var downloadUrl = DownloadBase + "2.1.0/zapret-discord-youtube-2.1.0.zip";
        var handler = new FakeHandler();
        handler.Routes[TagsBase + "2.1.0"] = () => JsonResponse(ReleaseJson("2.1.0",
            "zapret-discord-youtube-2.1.0.zip", downloadUrl, digest: null, zip.Length));
        handler.Routes[downloadUrl] = () => BytesResponse(zip);
        var updater = new ZapretUpdater(paths, handler, () => false, _ => true);

        await Assert.ThrowsAsync<UserFacingException>(() =>
            updater.InstallAsync(new UpdateInfo("2.1.0", "page"), new RecordingProgress(), CancellationToken.None));

        AssertOldVersionKept(paths);
        Assert.DoesNotContain(handler.Requests, url => url == downloadUrl);
    }

    [Fact]
    public async Task InstallAsync_ForeignDownloadUrlIsRefusedBeforeDownload()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var zip = BuildZip(false);
        var digest = "sha256:" + Sha256(zip);
        var foreignUrl = "https://evil.example/zapret-discord-youtube-2.1.0.zip";
        var handler = new FakeHandler();
        handler.Routes[TagsBase + "2.1.0"] = () => JsonResponse(ReleaseJson("2.1.0",
            "zapret-discord-youtube-2.1.0.zip", foreignUrl, digest, zip.Length));
        handler.Routes[foreignUrl] = () => BytesResponse(zip);
        var updater = new ZapretUpdater(paths, handler, () => false, _ => true);

        await Assert.ThrowsAsync<UserFacingException>(() =>
            updater.InstallAsync(new UpdateInfo("2.1.0", "page"), new RecordingProgress(), CancellationToken.None));

        AssertOldVersionKept(paths);
        Assert.DoesNotContain(handler.Requests, url => url == foreignUrl);
    }

    [Fact]
    public async Task InstallAsync_ZipSlipIsRejectedAndNothingEscapes()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var zip = BuildZip(false, "../escape.txt");
        var digest = "sha256:" + Sha256(zip);
        var downloadUrl = DownloadBase + "2.1.0/zapret-discord-youtube-2.1.0.zip";
        var handler = new FakeHandler();
        handler.Routes[TagsBase + "2.1.0"] = () => JsonResponse(ReleaseJson("2.1.0",
            "zapret-discord-youtube-2.1.0.zip", downloadUrl, digest, zip.Length));
        handler.Routes[downloadUrl] = () => BytesResponse(zip);
        var updater = new ZapretUpdater(paths, handler, () => false, _ => true);

        await Assert.ThrowsAsync<UserFacingException>(() =>
            updater.InstallAsync(new UpdateInfo("2.1.0", "page"), new RecordingProgress(), CancellationToken.None));

        AssertOldVersionKept(paths);
        Assert.False(File.Exists(Path.Combine(paths.Root, "escape.txt")));
        Assert.False(Directory.Exists(paths.Zapret + ".new"));
    }

    [Fact]
    public async Task InstallAsync_RefusesWhenBypassIsOn()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var handler = new FakeHandler();
        var updater = new ZapretUpdater(paths, handler, () => true, _ => true);

        await Assert.ThrowsAsync<UserFacingException>(() =>
            updater.InstallAsync(new UpdateInfo("2.1.0", "page"), new RecordingProgress(), CancellationToken.None));

        Assert.Empty(handler.Requests);
        AssertOldVersionKept(paths);
    }

    [Fact]
    public async Task InstallAsync_IncompatibleVersionKeepsOldOne()
    {
        using var temp = new TempFolder();
        var paths = SetupInstalled(temp, "2.0.0");
        var zip = BuildZip(false);
        var downloadUrl = DownloadBase + "2.1.0/zapret-discord-youtube-2.1.0.zip";
        var handler = new FakeHandler();
        handler.Routes[TagsBase + "2.1.0"] = () => JsonResponse(ReleaseJson("2.1.0",
            "zapret-discord-youtube-2.1.0.zip", downloadUrl, "sha256:" + Sha256(zip), zip.Length));
        handler.Routes[downloadUrl] = () => BytesResponse(zip);
        var updater = new ZapretUpdater(paths, handler, () => false, _ => false);

        await Assert.ThrowsAsync<UserFacingException>(() =>
            updater.InstallAsync(new UpdateInfo("2.1.0", "page"), new RecordingProgress(), CancellationToken.None));

        AssertOldVersionKept(paths);
        Assert.False(Directory.Exists(paths.Zapret + ".new"));
    }

    private static AppPaths SetupInstalled(TempFolder temp, string version)
    {
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        Directory.CreateDirectory(Path.Combine(paths.Zapret, "lists"));
        File.WriteAllText(Path.Combine(paths.Zapret, ".prosvet-version"), version);
        File.WriteAllText(Path.Combine(paths.Zapret, "old.txt"), "old");
        File.WriteAllText(Path.Combine(paths.Zapret, "lists", "list-general-user.txt"), "my-site.ru");
        return paths;
    }

    private static void AssertOldVersionKept(AppPaths paths)
    {
        Assert.Equal("2.0.0", File.ReadAllText(Path.Combine(paths.Zapret, ".prosvet-version")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(paths.Zapret, "old.txt")));
        Assert.False(File.Exists(Path.Combine(paths.Zapret, "bin", "winws2.exe")));
        Assert.Equal("my-site.ru",
            File.ReadAllText(Path.Combine(paths.Zapret, "lists", "list-general-user.txt")));
    }

    private static string ReleaseJson(string version, string assetName, string url, string? digest, long size)
    {
        var digestPart = digest is null ? "" : $",\"digest\":\"{digest}\"";
        return $"{{\"assets\":[{{\"name\":\"{assetName}\",\"browser_download_url\":\"{url}\",\"size\":{size}{digestPart}}}]}}";
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage BytesResponse(byte[] bytes) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private static string Sha256(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static byte[] BuildZip(bool nested, params string[] extraEntries)
    {
        var root = nested ? "zapret-discord-youtube-2.1.0/" : "";
        var files = new Dictionary<string, string>
        {
            [root + "bin/winws2.exe"] = "winws",
            [root + "bin/WinDivert64.sys"] = "sys",
            [root + "lists/list-general.txt"] = "new default list",
            [root + "service.bat"] = "service",
            [root + "general.bat"] = "general",
            [root + "general (ALT).bat"] = "alt",
        };
        foreach (var extra in extraEntries) files[extra] = "evil";
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                var entry = archive.CreateEntry(name);
                using var stream = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes);
            }
        }
        return memory.ToArray();
    }

    private sealed class RecordingProgress : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value) => Values.Add(value);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Dictionary<string, Func<HttpResponseMessage>> Routes { get; } = [];
        public List<string> Requests { get; } = [];
        public Exception? Throw { get; init; }
        public string? LastUserAgent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requests.Add(url);
            LastUserAgent = request.Headers.UserAgent.ToString();
            if (Throw is not null) throw Throw;
            if (Routes.TryGetValue(url, out var factory)) return Task.FromResult(factory());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}

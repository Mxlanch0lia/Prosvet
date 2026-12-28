using System.Net;
using System.Net.Sockets;
using Prosvet.Core;
using Prosvet.Platform;

namespace Prosvet.Platform.Tests;

public sealed class TelegramServiceTests
{
    [Fact]
    public void Link_GeneratesAndPersistsSecret()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        Directory.CreateDirectory(paths.Root);
        var store = new SettingsStore(paths.Settings);
        var service = new TelegramService(paths, store);

        var link = service.Link;
        var secret = store.Current.TelegramSecret;

        Assert.NotNull(secret);
        Assert.Equal(32, secret!.Length);
        Assert.Matches("^[0-9a-f]{32}$", secret);
        Assert.Equal($"tg://proxy?server=127.0.0.1&port=1443&secret=dd{secret}", link);

        var reloaded = new SettingsStore(paths.Settings);
        Assert.Equal(secret, reloaded.Current.TelegramSecret);
        var secondService = new TelegramService(paths, reloaded);
        Assert.Equal(link, secondService.Link);
    }

    [Fact]
    public async Task StartStop_WithRealPayload_ListensAndUpdatesSettings()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        Directory.CreateDirectory(paths.Root);
        FileTree.CopyDirectory(FindTelegramPayload(), paths.Telegram);
        var store = new SettingsStore(paths.Settings);
        var port = GetFreePort();
        store.Update(s => s with { TelegramPort = port });
        var service = new TelegramService(paths, store);
        var changes = 0;
        service.Changed += (_, _) => Interlocked.Increment(ref changes);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await service.StartAsync(cts.Token);

            Assert.Equal(ServiceState.On, service.State);
            Assert.Null(service.Error);
            Assert.True(await WaitConnectAsync(port, TimeSpan.FromSeconds(10)));
            Assert.Contains($"port={port}", service.Link);
            Assert.True(store.Current.TelegramPortUsed);
            Assert.True(File.Exists(Path.Combine(paths.Logs, "telegram.log")));
            Assert.True(changes >= 2);

            await service.StopAsync();

            Assert.Equal(ServiceState.Off, service.State);
            Assert.True(store.Current.TelegramPortUsed);
            Assert.False(await TryConnectAsync(port));
        }
        finally
        {
            await service.StopAsync();
        }
    }

    [Fact]
    public async Task BusyPort_WhenTelegramMayHaveItSaved_FailsWithExplanation()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        Directory.CreateDirectory(paths.Root);
        var store = new SettingsStore(paths.Settings);
        var busyPort = GetFreePort();
        var blocker = new TcpListener(IPAddress.Loopback, busyPort);
        blocker.Start();
        store.Update(s => s with { TelegramPort = busyPort, TelegramPortUsed = true });
        var service = new TelegramService(paths, store);
        try
        {
            await service.StartAsync();

            Assert.Equal(ServiceState.Failed, service.State);
            Assert.NotNull(service.Error);
            Assert.Contains($"Порт {busyPort} занят другой программой", service.Error);
            Assert.Contains("TgWsProxy", service.Error);
            Assert.Equal(busyPort, store.Current.TelegramPort);
            Assert.True(await TryConnectAsync(busyPort));
        }
        finally
        {
            await service.StopAsync();
            blocker.Stop();
        }
    }

    [Fact]
    public async Task BusyPort_WhenNeverOn_PicksNextFreePortAndSavesIt()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        Directory.CreateDirectory(paths.Root);
        FileTree.CopyDirectory(FindTelegramPayload(), paths.Telegram);
        var store = new SettingsStore(paths.Settings);
        var busyPort = GetFreePort();
        var blocker = new TcpListener(IPAddress.Loopback, busyPort);
        blocker.Start();
        store.Update(s => s with { TelegramPort = busyPort });
        var service = new TelegramService(paths, store);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await service.StartAsync(cts.Token);

            Assert.Equal(ServiceState.On, service.State);
            var chosen = store.Current.TelegramPort;
            Assert.NotEqual(busyPort, chosen);
            Assert.InRange(chosen, busyPort + 1, Math.Min(busyPort + 20, 65535));
            Assert.True(await WaitConnectAsync(chosen, TimeSpan.FromSeconds(10)));
            Assert.Contains($"port={chosen}", service.Link);
        }
        finally
        {
            await service.StopAsync();
            blocker.Stop();
        }
    }

    [Fact]
    public async Task StartAsync_WithoutPayloadFiles_EndsInFailedState()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        Directory.CreateDirectory(paths.Root);
        var store = new SettingsStore(paths.Settings);
        store.Update(s => s with { TelegramPort = GetFreePort() });
        var service = new TelegramService(paths, store);

        await service.StartAsync();

        Assert.Equal(ServiceState.Failed, service.State);
        Assert.False(string.IsNullOrWhiteSpace(service.Error));
        await service.StopAsync();
        Assert.Equal(ServiceState.Off, service.State);
    }

    private static string FindTelegramPayload()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "payload", "telegram");
            if (File.Exists(Path.Combine(candidate, "python.exe"))) return candidate;
            directory = directory.Parent;
        }
        throw new InvalidOperationException(
            "payload/telegram was not found. Run build/get-payload.ps1 before running the tests.");
    }

    private static int GetFreePort()
    {
        while (true)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            if (port <= 64000) return port;
        }
    }

    private static async Task<bool> WaitConnectAsync(int port, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await TryConnectAsync(port)) return true;
            await Task.Delay(200);
        }
        return false;
    }

    private static async Task<bool> TryConnectAsync(int port)
    {
        using var client = new TcpClient();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            return false;
        }
    }
}

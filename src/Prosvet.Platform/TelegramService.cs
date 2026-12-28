using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32;
using Prosvet.Core;

namespace Prosvet.Platform;

public sealed class TelegramService : ITelegramService
{
    private const int MaxPortOffset = 20;
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);

    private readonly AppPaths _paths;
    private readonly ISettingsStore _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _stateLock = new();
    private readonly Lock _secretLock = new();
    private ChildProcess? _process;
    private ServiceState _state = ServiceState.Off;
    private string? _error;

    public TelegramService(AppPaths paths, ISettingsStore settings)
    {
        _paths = paths;
        _settings = settings;
    }

    public ServiceState State
    {
        get { lock (_stateLock) return _state; }
    }

    public string? Error
    {
        get { lock (_stateLock) return _error; }
    }

    public event EventHandler? Changed;

    public string Link
    {
        get
        {
            var secret = EnsureSecret();
            return $"tg://proxy?server=127.0.0.1&port={_settings.Current.TelegramPort}&secret=dd{secret}";
        }
    }

    public bool IsTelegramInstalled
    {
        get
        {
            try
            {
                using var key = Registry.ClassesRoot.OpenSubKey(@"tg\shell\open\command");
                return key is not null;
            }
            catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public void OpenInTelegram()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        try
        {
            // Explorer splits an unquoted argument at "=" and ",".
            var info = new ProcessStartInfo(explorer, $"\"{Link}\"") { UseShellExecute = false };
            using var process = Process.Start(info);
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            throw new UserFacingException(
                "Не удалось открыть Telegram. Убедитесь, что Telegram установлен, и попробуйте снова.", e);
        }
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (State == ServiceState.On) return;

            SetState(ServiceState.Starting, null);
            try
            {
                await StartCoreAsync(ct).ConfigureAwait(false);
                _settings.Update(s => s with { TelegramPortUsed = true });
                SetState(ServiceState.On, null);
            }
            catch (OperationCanceledException)
            {
                await StopProcessAsync().ConfigureAwait(false);
                SetState(ServiceState.Off, null);
                throw;
            }
            catch (Exception e)
            {
                await StopProcessAsync().ConfigureAwait(false);
                var message = e is TelegramStartException
                    ? e.Message
                    : "Не удалось запустить Telegram-прокси. Перезапустите программу и попробуйте снова.";
                SetState(ServiceState.Failed, message);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State == ServiceState.Off && _process is null) return;

            SetState(ServiceState.Stopping, null);
            try
            {
                await StopProcessAsync().ConfigureAwait(false);
            }
            finally
            {
                SetState(ServiceState.Off, null);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StartCoreAsync(CancellationToken ct)
    {
        await StopProcessAsync().ConfigureAwait(false);
        var secret = EnsureSecret();
        var port = _settings.Current.TelegramPort;

        if (!IsPortFree(port))
        {
            if (_settings.Current.TelegramPortUsed)
                throw new TelegramStartException(BusyPortMessage(port));

            var chosen = -1;
            for (var candidate = port + 1; candidate <= port + MaxPortOffset && candidate <= 65535; candidate++)
            {
                if (!IsPortFree(candidate)) continue;
                chosen = candidate;
                break;
            }
            if (chosen < 0) throw new TelegramStartException(BusyPortMessage(port));

            port = chosen;
            _settings.Update(s => s with { TelegramPort = port });
        }

        var telegramDir = _paths.Telegram;
        var exe = Path.Combine(telegramDir, "python.exe");
        if (!File.Exists(exe))
            throw new TelegramStartException(
                "Файлы Telegram-прокси не найдены. Перезапустите программу, чтобы восстановить встроенные файлы.");

        var log = Path.Combine(_paths.Logs, "telegram.log");
        var arguments = $"-m proxy.tg_ws_proxy --host 127.0.0.1 --port {port} --secret {secret}";
        var environment = new Dictionary<string, string>
        {
            ["PYTHONDONTWRITEBYTECODE"] = "1",
            ["PYTHONUTF8"] = "1",
        };

        ChildProcess process;
        try
        {
            process = ChildProcess.Start(exe, arguments, telegramDir, log, environment);
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
        {
            throw new TelegramStartException(
                "Не удалось запустить Telegram-прокси. Перезапустите программу; если не поможет, скачайте её заново.", e);
        }

        _process = process;
        var deadline = DateTime.UtcNow + StartTimeout;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited)
            {
                await StopProcessAsync().ConfigureAwait(false);
                throw new TelegramStartException(
                    "Telegram-прокси не смог запуститься. Перезапустите программу; если не поможет, скачайте её заново.");
            }
            if (await CanConnectAsync(port, ct).ConfigureAwait(false)) break;
            if (DateTime.UtcNow >= deadline)
            {
                await StopProcessAsync().ConfigureAwait(false);
                throw new TelegramStartException(
                    "Telegram-прокси не запустился за 20 секунд. Перезапустите программу и попробуйте снова.");
            }
            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        if (process.HasExited)
        {
            await StopProcessAsync().ConfigureAwait(false);
            throw new TelegramStartException(
                "Telegram-прокси не смог запуститься. Перезапустите программу; если не поможет, скачайте её заново.");
        }

        process.Crashed += OnProcessCrashed;
        if (process.HasExited)
        {
            process.Crashed -= OnProcessCrashed;
            await StopProcessAsync().ConfigureAwait(false);
            throw new TelegramStartException(
                "Telegram-прокси не смог запуститься. Перезапустите программу; если не поможет, скачайте её заново.");
        }
    }

    private async Task StopProcessAsync()
    {
        var process = _process;
        _process = null;
        if (process is null) return;
        process.Crashed -= OnProcessCrashed;
        await process.StopAsync().ConfigureAwait(false);
        process.Dispose();
    }

    private void OnProcessCrashed(int exitCode)
    {
        var notify = false;
        lock (_stateLock)
        {
            if (_state is ServiceState.On or ServiceState.Starting)
            {
                _state = ServiceState.Failed;
                _error = "Telegram-прокси неожиданно остановился. Нажмите «Включить» ещё раз.";
                notify = true;
            }
        }
        if (notify) Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetState(ServiceState state, string? error)
    {
        lock (_stateLock)
        {
            _state = state;
            _error = error;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private string EnsureSecret()
    {
        var current = _settings.Current.TelegramSecret;
        if (IsValidSecret(current)) return current!;
        lock (_secretLock)
        {
            current = _settings.Current.TelegramSecret;
            if (IsValidSecret(current)) return current!;
            Span<byte> bytes = stackalloc byte[16];
            RandomNumberGenerator.Fill(bytes);
            var secret = Convert.ToHexString(bytes).ToLowerInvariant();
            _settings.Update(s => s with { TelegramSecret = secret });
            return secret;
        }
    }

    private static bool IsValidSecret(string? secret) =>
        secret is { Length: 32 } && secret.All(char.IsAsciiHexDigitLower);

    private static string BusyPortMessage(int port) =>
        $"Порт {port} занят другой программой. Закройте её или отдельно запущенный TgWsProxy и попробуйте снова.";

    private static bool IsPortFree(int port)
    {
        if (port <= 0 || port > 65535) return false;
        TcpListener? listener = null;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        finally
        {
            listener?.Stop();
        }
    }

    private static async Task<bool> CanConnectAsync(int port, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(400));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private sealed class TelegramStartException(string message, Exception? inner = null)
        : Exception(message, inner);
}

using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;
using Prosvet.Core;

namespace Prosvet.Platform;

internal sealed record TgWsProxyProcess(int Id, string Name, string? ExecutablePath);

internal interface ITgWsProxyProcesses
{
    int CurrentProcessId { get; }

    /// <summary>Processes whose name contains TgWsProxy; ExecutablePath is null when it cannot be read.</summary>
    IReadOnlyList<TgWsProxyProcess> Find();

    void Kill(int processId);
}

internal interface ITgWsProxyStartup
{
    bool IsEnabled { get; }

    void Disable();
}

public sealed class OldTelegramProxyFinder : IOldTelegramProxyFinder
{
    private const string ProcessName = "TgWsProxy";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "TgWsProxy";
    private const string CloseFailedMessage =
        "Не удалось закрыть TgWsProxy. Закройте его через значок рядом с часами и попробуйте снова.";
    private const string AutostartFailedMessage =
        "Не удалось отключить автозапуск TgWsProxy. Отключите автозапуск в настройках TgWsProxy и попробуйте снова.";
    private const int MaxConfigBytes = 1024 * 1024;

    private readonly ITgWsProxyProcesses _processes;
    private readonly ITgWsProxyStartup _startup;
    private readonly Func<string?> _standardConfigPath;
    private readonly TimeSpan _removeTimeout;

    public OldTelegramProxyFinder()
        : this(new SystemProcesses(), new RegistryStartup(), DefaultStandardConfigPath, TimeSpan.FromSeconds(5))
    {
    }

    internal OldTelegramProxyFinder(ITgWsProxyProcesses processes, ITgWsProxyStartup startup,
        Func<string?> standardConfigPath, TimeSpan? removeTimeout = null)
    {
        _processes = processes;
        _startup = startup;
        _standardConfigPath = standardConfigPath;
        _removeTimeout = removeTimeout ?? TimeSpan.FromSeconds(5);
    }

    public OldTelegramProxy? Find()
    {
        try
        {
            var running = FindProcesses();
            var startsWithWindows = _startup.IsEnabled;
            if (running.Count == 0 && !startsWithWindows) return null;

            var config = ReadConfigFor(running);
            return config is { } parsed
                ? new OldTelegramProxy(parsed.Port, parsed.Secret, startsWithWindows)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task RemoveAsync()
    {
        var targets = FindProcesses();
        foreach (var target in targets) TryKill(target);

        if (targets.Count > 0)
        {
            var deadline = DateTime.UtcNow + _removeTimeout;
            while (true)
            {
                var remaining = FindProcesses();
                if (remaining.Count == 0) break;
                if (DateTime.UtcNow >= deadline) throw new UserFacingException(CloseFailedMessage);
                foreach (var target in remaining) TryKill(target);
                await Task.Delay(100).ConfigureAwait(false);
            }
        }

        try
        {
            _startup.Disable();
        }
        catch (Exception e) when (e is not UserFacingException and not OperationCanceledException)
        {
            throw new UserFacingException(AutostartFailedMessage, e);
        }
    }

    /// <summary>Returns null when the file is missing, unreadable, too large or does not hold a usable config.</summary>
    internal static (int Port, string Secret)? ReadConfig(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[MaxConfigBytes + 1];
            var length = 0;
            while (length < buffer.Length)
            {
                var read = stream.Read(buffer, length, buffer.Length - length);
                if (read == 0) break;
                length += read;
            }
            if (length > MaxConfigBytes) return null;

            using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            var root = document.RootElement;

            var port = 1443;
            if (root.TryGetProperty("port", out var portElement) &&
                portElement.ValueKind == JsonValueKind.Number &&
                portElement.TryGetInt32(out var configuredPort))
            {
                port = configuredPort;
            }
            if (port is < 1024 or > 65535) return null;

            if (!root.TryGetProperty("secret", out var secretElement) ||
                secretElement.ValueKind != JsonValueKind.String) return null;
            var secret = secretElement.GetString();
            if (secret is not { Length: 32 } || !secret.All(char.IsAsciiHexDigit)) return null;

            return (port, secret.ToLowerInvariant());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                                      or SecurityException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private List<TgWsProxyProcess> FindProcesses()
    {
        var current = _processes.CurrentProcessId;
        return _processes.Find()
            .Where(p => p.Id != current && IsTarget(p.Name))
            .ToList();
    }

    private static bool IsTarget(string? name) =>
        name is not null && name.Contains(ProcessName, StringComparison.OrdinalIgnoreCase);

    private (int Port, string Secret)? ReadConfigFor(IReadOnlyList<TgWsProxyProcess> running)
    {
        foreach (var process in running)
        {
            var portable = PortableConfigPath(process.ExecutablePath);
            if (portable is not null && File.Exists(portable)) return ReadConfig(portable);
        }
        var standard = _standardConfigPath();
        return string.IsNullOrWhiteSpace(standard) ? null : ReadConfig(standard);
    }

    private static string? PortableConfigPath(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return null;
        try
        {
            var folder = Path.GetDirectoryName(executablePath);
            if (string.IsNullOrEmpty(folder)) return null;
            return Path.Combine(folder, "TgWsProxy_data", "config.json");
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    private static string? DefaultStandardConfigPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(appData) ? null : Path.Combine(appData, "TgWsProxy", "config.json");
    }

    private void TryKill(TgWsProxyProcess process)
    {
        try
        {
            _processes.Kill(process.Id);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception
                                      or NotSupportedException or UnauthorizedAccessException or SecurityException)
        {
            // Already exited or cannot be stopped; the waiting loop decides.
        }
    }

    private sealed class SystemProcesses : ITgWsProxyProcesses
    {
        public int CurrentProcessId => Environment.ProcessId;

        public IReadOnlyList<TgWsProxyProcess> Find()
        {
            var result = new List<TgWsProxyProcess>();
            Process[] processes;
            try
            {
                processes = Process.GetProcesses();
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                return result;
            }
            foreach (var process in processes)
            {
                using (process)
                {
                    try
                    {
                        var name = process.ProcessName;
                        if (!IsTarget(name)) continue;
                        var id = process.Id;
                        string? executable = null;
                        try
                        {
                            executable = process.MainModule?.FileName;
                        }
                        catch (Exception e) when (e is Win32Exception or InvalidOperationException
                                                      or NotSupportedException or UnauthorizedAccessException or SecurityException)
                        {
                            // Access denied: the process still counts as running, but has no known folder.
                        }
                        result.Add(new TgWsProxyProcess(id, name, executable));
                    }
                    catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
                    {
                        // Process exited while being inspected.
                    }
                }
            }
            return result;
        }

        public void Kill(int processId)
        {
            using var process = Process.GetProcessById(processId);
            if (!process.HasExited) process.Kill();
        }
    }

    private sealed class RegistryStartup : ITgWsProxyStartup
    {
        public bool IsEnabled
        {
            get
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                    if (key is null) return false;
                    return key.GetValueNames()
                        .Any(name => name.Equals(RunValueName, StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
                {
                    return false;
                }
            }
        }

        public void Disable()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            var present = key.GetValueNames()
                .Any(name => name.Equals(RunValueName, StringComparison.OrdinalIgnoreCase));
            if (present) key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }
}

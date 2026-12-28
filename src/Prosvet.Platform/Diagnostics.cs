using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Prosvet.Core;

namespace Prosvet.Platform;

public sealed class Diagnostics : IDiagnostics
{
    private const string CheckFailedMessage = "Не удалось проверить. Попробуйте запустить диагностику ещё раз.";
    private readonly AppPaths _paths;
    private readonly Func<IReadOnlyList<Conflict>> _findConflicts;

    public Diagnostics(AppPaths paths, Func<IReadOnlyList<Conflict>> findConflicts)
    {
        _paths = paths;
        _findConflicts = findConflicts;
    }

    public Task<IReadOnlyList<DiagnosticItem>> RunAsync(CancellationToken ct) => Task.Run(() => Run(ct), ct);

    private IReadOnlyList<DiagnosticItem> Run(CancellationToken ct)
    {
        var items = new List<DiagnosticItem>();
        Add(items, "Base Filtering Engine", ct, CheckBaseFilteringEngine);
        Add(items, "Системный прокси", ct, CheckSystemProxy);
        Add(items, "AdGuard", ct, CheckAdguard);
        Add(items, "Службы Killer", ct, CheckKiller);
        Add(items, "Intel Connectivity Network Service", ct, CheckIntelConnectivity);
        Add(items, "Check Point", ct, CheckCheckPoint);
        Add(items, "SmartByte", ct, CheckSmartByte);
        Add(items, "VPN-службы", ct, CheckVpn);
        Add(items, "Шифрованный DNS", ct, CheckSecureDns);
        Add(items, "Файл hosts", ct, CheckHosts);
        Add(items, "Файлы обхода", ct, CheckBypassFiles);
        Add(items, "Другие программы обхода", ct, CheckConflicts);
        Add(items, "Кэш Discord", ct, CheckDiscordCache);
        return items.OrderByDescending(item => (int)item.Severity).ToList();
    }

    private static void Add(List<DiagnosticItem> items, string title, CancellationToken ct,
        Func<IEnumerable<DiagnosticItem>> check)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            foreach (var item in check())
            {
                ct.ThrowIfCancellationRequested();
                items.Add(item);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            items.Add(new DiagnosticItem(title, Severity.Warning, CheckFailedMessage));
        }
    }

    private static DiagnosticItem Ok(string title, string message) =>
        new(title, Severity.Ok, message);

    private static DiagnosticItem Warning(string title, string message) =>
        new(title, Severity.Warning, message);

    private static DiagnosticItem Problem(string title, string message) =>
        new(title, Severity.Problem, message);

    private static IEnumerable<DiagnosticItem> CheckBaseFilteringEngine()
    {
        if (ServiceProbe.IsRunning("BFE"))
            return [Ok("Base Filtering Engine", "Служба работает.")];
        return
        [
            Problem("Base Filtering Engine",
                "Служба Base Filtering Engine не запущена, без неё обход не сможет работать. Откройте «Службы» (services.msc), найдите Base Filtering Engine и запустите её."),
        ];
    }

    private static IEnumerable<DiagnosticItem> CheckSystemProxy()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        var enabledValue = key?.GetValue("ProxyEnable");
        var enabled = enabledValue is int value && value != 0;
        if (!enabled) return [Ok("Системный прокси", "Системный прокси выключен.")];
        var server = key?.GetValue("ProxyServer") as string;
        var serverText = string.IsNullOrWhiteSpace(server) ? "" : $" ({server})";
        return
        [
            Warning("Системный прокси",
                $"Системный прокси включён{serverText}. Если вы им не пользуетесь, отключите его в параметрах Windows — иначе обход может не работать."),
        ];
    }

    private static IEnumerable<DiagnosticItem> CheckAdguard()
    {
        var processes = Process.GetProcessesByName("AdguardSvc");
        var found = processes.Length > 0;
        foreach (var process in processes) process.Dispose();
        if (found)
            return
            [
                Problem("AdGuard",
                    "Найден AdGuard, он может мешать Discord работать через обход. Закройте или удалите AdGuard и попробуйте снова."),
            ];
        return [Ok("AdGuard", "AdGuard не найден.")];
    }

    private static IEnumerable<DiagnosticItem> CheckKiller()
    {
        var found = FindService(text => text.Contains("Killer", StringComparison.OrdinalIgnoreCase));
        if (found is null) return [Ok("Службы Killer", "Службы Killer не найдены.")];
        return
        [
            Problem("Службы Killer",
                $"Найдена служба «{found}», она конфликтует с обходом. Удалите или отключите Killer Control Center и его службы."),
        ];
    }

    private static IEnumerable<DiagnosticItem> CheckIntelConnectivity()
    {
        var found = FindService(text =>
            text.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Connectivity", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Network", StringComparison.OrdinalIgnoreCase));
        if (found is null)
            return [Ok("Intel Connectivity Network Service", "Служба Intel Connectivity Network Service не найдена.")];
        return
        [
            Problem("Intel Connectivity Network Service",
                $"Найдена служба «{found}», она конфликтует с обходом. Отключите или удалите Intel Connectivity Network Service."),
        ];
    }

    private static IEnumerable<DiagnosticItem> CheckCheckPoint()
    {
        var found = FindService(text =>
            text.Contains("TracSrvWrapper", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("EPWD", StringComparison.OrdinalIgnoreCase));
        if (found is null) return [Ok("Check Point", "Службы Check Point не найдены.")];
        return
        [
            Problem("Check Point",
                $"Найдена служба «{found}», она конфликтует с обходом. Удалите Check Point и перезагрузите компьютер."),
        ];
    }

    private static IEnumerable<DiagnosticItem> CheckSmartByte()
    {
        var found = FindService(text => text.Contains("SmartByte", StringComparison.OrdinalIgnoreCase));
        if (found is null) return [Ok("SmartByte", "Службы SmartByte не найдены.")];
        return
        [
            Problem("SmartByte",
                $"Найдена служба «{found}», она конфликтует с обходом. Удалите или отключите SmartByte в списке служб Windows."),
        ];
    }

    private static IEnumerable<DiagnosticItem> CheckVpn()
    {
        var services = ServiceProbe.All()
            .Where(service => ContainsVpn(service.Name) || ContainsVpn(service.DisplayName))
            .Where(service => ServiceProbe.IsRunning(service.Name))
            .Select(service => string.IsNullOrWhiteSpace(service.DisplayName) ? service.Name : service.DisplayName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (services.Count == 0) return [Ok("VPN-службы", "Запущенные VPN-службы не найдены.")];
        return
        [
            Warning("VPN-службы",
                $"Запущены VPN-службы: {string.Join(", ", services)}. Некоторые VPN мешают обходу — выключите все VPN и проверьте работу ещё раз."),
        ];
    }

    private static bool ContainsVpn(string? text) =>
        text is not null &&
        (text.Contains("VPN", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("HappService", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<DiagnosticItem> CheckSecureDns()
    {
        const string path = @"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters";
        var found = false;
        using var root = Registry.LocalMachine.OpenSubKey(path);
        if (root is not null)
        {
            foreach (var name in root.GetSubKeyNames())
            {
                using var subKey = root.OpenSubKey(name);
                var value = subKey?.GetValue("DohFlags");
                if (value is int intValue && intValue > 0 ||
                    value is long longValue && longValue > 0)
                {
                    found = true;
                    break;
                }
            }
        }
        if (found)
            return [Ok("Шифрованный DNS", "Шифрованный DNS в Windows настроен.")];
        return
        [
            Warning("Шифрованный DNS",
                "Шифрованный DNS в Windows не настроен. Если YouTube или Discord работают нестабильно, включите шифрованный DNS в параметрах сети Windows 11 или используйте DNS-over-HTTPS в браузере."),
        ];
    }

    private static IEnumerable<DiagnosticItem> CheckHosts()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var hostsPath = Path.Combine(system, "drivers", "etc", "hosts");
        if (!File.Exists(hostsPath))
            return [Ok("Файл hosts", "Файл hosts не изменён.")];
        var found = false;
        foreach (var rawLine in File.ReadLines(hostsPath))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var comment = line.IndexOf('#');
            if (comment >= 0) line = line[..comment];
            if (line.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
            {
                found = true;
                break;
            }
        }
        if (found)
        {
            return
            [
                Warning("Файл hosts",
                    "В файле hosts есть записи для youtube.com или youtu.be, они могут мешать YouTube. Удалите эти строки из файла hosts и сохраните его."),
            ];
        }
        return [Ok("Файл hosts", "В файле hosts нет записей YouTube.")];
    }

    private IEnumerable<DiagnosticItem> CheckBypassFiles()
    {
        var missing = new List<string>();
        if (!File.Exists(Path.Combine(_paths.Zapret, "bin", "WinDivert64.sys"))) missing.Add("WinDivert64.sys");
        if (!File.Exists(Path.Combine(_paths.Zapret, "bin", "winws2.exe"))) missing.Add("winws2.exe");
        if (missing.Count == 0)
            return [Ok("Файлы обхода", "Все файлы обхода на месте.")];
        return
        [
            Problem("Файлы обхода",
                $"Не найдены файлы: {string.Join(", ", missing)}. Скорее всего, их удалил антивирус. Добавьте папку программы в исключения антивируса и перезапустите программу."),
        ];
    }

    private IEnumerable<DiagnosticItem> CheckConflicts()
    {
        var conflicts = _findConflicts();
        if (conflicts.Count == 0)
            return [Ok("Другие программы обхода", "Конфликтов не найдено.")];
        return conflicts.Select(conflict =>
            new DiagnosticItem(conflict.Name, Severity.Problem, conflict.Description));
    }

    private static IEnumerable<DiagnosticItem> CheckDiscordCache()
    {
        var profiles = GetDiscordProfiles();
        if (profiles.Count == 0) return [];
        return
        [
            new DiagnosticItem("Кэш Discord", Severity.Ok,
                "Если Discord работает с перебоями, можно очистить его кэш. Перед очисткой Discord будет закрыт.",
                "Очистить кэш Discord", ClearDiscordCacheAsync),
        ];
    }

    private static string? FindService(Func<string, bool> predicate)
    {
        foreach (var service in ServiceProbe.All())
        {
            var matches = predicate(service.Name) || service.DisplayName is not null && predicate(service.DisplayName);
            // Like "sc query" in service.bat: an installed but stopped service does no harm.
            if (matches && ServiceProbe.IsRunning(service.Name)) return service.DisplayName ?? service.Name;
        }
        return null;
    }

    private static List<string> GetDiscordProfiles()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var profiles = new List<string>();
        if (string.IsNullOrEmpty(appData)) return profiles;
        string[] names = ["discord", "discordptb", "discordcanary", "discorddevelopment"];
        foreach (var name in names)
        {
            var path = Path.Combine(appData, name);
            if (Directory.Exists(path)) profiles.Add(path);
        }
        return profiles;
    }

    private static async Task ClearDiscordCacheAsync()
    {
        await CloseDiscordAsync().ConfigureAwait(false);
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData) && !IsReparsePoint(appData))
            {
                foreach (var profile in GetDiscordProfiles())
                {
                    if (IsReparsePoint(profile)) continue;
                    DeleteCacheFolder(Path.Combine(profile, "Cache"));
                    DeleteCacheFolder(Path.Combine(profile, "Code Cache"));
                    DeleteCacheFolder(Path.Combine(profile, "GPUCache"));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserFacingException("Не удалось очистить кэш Discord. Закройте Discord вручную и попробуйте снова.", e);
        }
    }

    private static async Task CloseDiscordAsync()
    {
        string[] processNames = ["Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment"];
        foreach (var name in processNames)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited) process.CloseMainWindow();
                    }
                    catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                    {
                        // The process may have exited between enumeration and the call.
                    }
                }
            }
        }
        await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        foreach (var name in processNames)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited) process.Kill(entireProcessTree: true);
                    }
                    catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                    {
                        // The process may have exited between enumeration and the call.
                    }
                }
            }
        }
        await Task.Delay(TimeSpan.FromMilliseconds(300)).ConfigureAwait(false);
    }

    private static bool IsReparsePoint(string path)
    {
        var attributes = File.GetAttributes(path);
        return (attributes & FileAttributes.ReparsePoint) != 0;
    }

    private static void DeleteCacheFolder(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return;
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            if ((attributes & FileAttributes.Directory) != 0) Directory.Delete(path, recursive: false);
            else File.Delete(path);
            return;
        }
        if ((attributes & FileAttributes.Directory) == 0) return;
        DeleteTreeNoReparse(path);
    }

    private static void DeleteTreeNoReparse(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(path, recursive: false);
            return;
        }
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            FileAttributes entryAttributes;
            try
            {
                entryAttributes = File.GetAttributes(entry);
            }
            catch (FileNotFoundException)
            {
                continue;
            }
            if ((entryAttributes & FileAttributes.Directory) != 0)
            {
                if ((entryAttributes & FileAttributes.ReparsePoint) != 0)
                    Directory.Delete(entry, recursive: false);
                else
                    DeleteTreeNoReparse(entry);
            }
            else
            {
                if ((entryAttributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(entry, entryAttributes & ~FileAttributes.ReadOnly);
                File.Delete(entry);
            }
        }
        Directory.Delete(path, recursive: false);
    }
}

internal sealed record ServiceEntry(string Name, string? DisplayName);

internal static class ServiceProbe
{
    private const int ScManagerConnect = 0x0001;
    private const int ServiceQueryStatus = 0x0004;
    private const int ServiceRunning = 4;
    private const int ErrorServiceDoesNotExist = 1060;

    public static IReadOnlyList<ServiceEntry> All()
    {
        var result = new List<ServiceEntry>();
        using var servicesKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services")
            ?? throw new InvalidOperationException("Cannot open the Services registry key.");
        foreach (var name in servicesKey.GetSubKeyNames())
        {
            string? displayName = null;
            using (var serviceKey = servicesKey.OpenSubKey(name))
                displayName = serviceKey?.GetValue("DisplayName") as string;
            result.Add(new ServiceEntry(name, ResolveDisplayName(displayName)));
        }
        return result;
    }

    public static bool IsRunning(string serviceName)
    {
        var scm = OpenSCManager(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var service = OpenService(scm, serviceName, ServiceQueryStatus);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorServiceDoesNotExist) return false;
                throw new Win32Exception(error);
            }
            try
            {
                var status = new ServiceStatus();
                if (!QueryServiceStatus(service, ref status))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                return status.CurrentState == ServiceRunning;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static string? ResolveDisplayName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (!raw.StartsWith('@')) return raw;
        try
        {
            var buffer = new StringBuilder(512);
            if (SHLoadIndirectString(raw, buffer, buffer.Capacity, IntPtr.Zero) == 0 && buffer.Length > 0)
                return buffer.ToString();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Keep the raw registry value when the resource cannot be resolved.
        }
        return raw;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public int ServiceType;
        public int CurrentState;
        public int ControlsAccepted;
        public int Win32ExitCode;
        public int ServiceSpecificExitCode;
        public int CheckPoint;
        public int WaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, int desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr scManager, string serviceName, int desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, ref ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder buffer, int bufferLength,
        IntPtr reserved);
}

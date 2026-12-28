using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Prosvet.Core;
using YouTubeModesParser = Prosvet.Zapret.YouTubeModes;

namespace Prosvet.Zapret;

public sealed class BypassService : IBypassService
{
    private const int StartupDelayMs = 1500;
    private const int MaxStartAttempts = 3;
    private const int DllInitFailed = unchecked((int)0xC0000142);

    private static readonly string[] ConflictServices =
        ["zapret", "winws1", "winws2", "GoodbyeDPI", "discordfix_zapret"];

    private static readonly (string Exe, string Process)[] ConflictProcesses =
        [("winws.exe", "winws"), ("winws2.exe", "winws2"), ("goodbyedpi.exe", "goodbyedpi")];

    private readonly AppPaths _paths;
    private readonly ISettingsStore _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _stateLock = new();

    private ServiceState _state = ServiceState.Off;
    private string? _error;
    private volatile Strategy[] _strategies = [];
    private volatile YouTubeModesParser _youtubeModes;
    private ChildProcess? _process;
    private volatile int _childPid;

    public BypassService(AppPaths paths, ISettingsStore settings)
    {
        _paths = paths;
        _settings = settings;
        _youtubeModes = YouTubeModesParser.Parse(Path.Combine(paths.Zapret, "service.bat"));
        _strategies = LoadStrategies(paths.Zapret);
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

    public IReadOnlyList<Strategy> Strategies => _strategies;

    public IReadOnlyList<(string Id, string Title)> YouTubeModes =>
        _youtubeModes.Modes.Select(m => (m.Id, m.Title)).ToArray();

    public string DefaultYouTubeMode => _youtubeModes.DefaultMode;

    internal string? LastStartError { get; private set; }

    public void Reload()
    {
        _strategies = LoadStrategies(_paths.Zapret);
        _youtubeModes = YouTubeModesParser.Parse(Path.Combine(_paths.Zapret, "service.bat"));
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (State == ServiceState.On) return;

            var settings = _settings.Current;
            if (string.IsNullOrWhiteSpace(settings.Strategy))
            {
                SetState(ServiceState.Failed, "Способ обхода не выбран. Нажмите «Подобрать» и попробуйте снова.");
                return;
            }

            var strategy = FindStrategy(settings.Strategy);
            if (strategy is null)
            {
                SetState(ServiceState.Failed,
                    $"Способ «{settings.Strategy}» не найден. Подберите способ заново.");
                return;
            }

            await StartUnderGateAsync(strategy, settings, ct).ConfigureAwait(false);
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
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RestartIfOnAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State != ServiceState.On) return;
            await StopCoreAsync().ConfigureAwait(false);

            var settings = _settings.Current;
            if (string.IsNullOrWhiteSpace(settings.Strategy))
            {
                SetState(ServiceState.Failed, "Способ обхода не выбран. Нажмите «Подобрать» и попробуйте снова.");
                return;
            }

            var strategy = FindStrategy(settings.Strategy);
            if (strategy is null)
            {
                SetState(ServiceState.Failed,
                    $"Способ «{settings.Strategy}» не найден. Подберите способ заново.");
                return;
            }

            await StartUnderGateAsync(strategy, settings, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Starts an explicit strategy without changing or saving settings; used by the picker.</summary>
    internal async Task<bool> StartWithAsync(Strategy strategy, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            LastStartError = null;
            if (State == ServiceState.On) await StopCoreAsync().ConfigureAwait(false);

            var settings = _settings.Current;
            var error = await StartUnderGateAsync(strategy, settings, ct).ConfigureAwait(false);
            LastStartError = error;
            return error is null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<Conflict> FindConflicts()
    {
        var conflicts = new List<Conflict>();

        var scm = OpenSCManager(null, null, ScManagerConnect);
        if (scm != IntPtr.Zero)
        {
            try
            {
                foreach (var service in ConflictServices)
                {
                    var handle = OpenService(scm, service, ServiceQueryStatus);
                    if (handle == IntPtr.Zero) continue;
                    CloseServiceHandle(handle);
                    conflicts.Add(new Conflict(service, $"Служба «{service}» от прежней установки", true));
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }
        }

        var childPid = _childPid != 0 ? _childPid : FindChildProcessId("winws2.exe");
        foreach (var (exe, processName) in ConflictProcesses)
        {
            var processes = Process.GetProcessesByName(processName);
            try
            {
                if (processes.Any(p => p.Id != childPid))
                {
                    conflicts.Add(new Conflict(exe, $"Запущенная программа {exe}", true));
                }
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }

        return conflicts;
    }

    public async Task RemoveConflictsAsync(IEnumerable<Conflict> conflicts)
    {
        var list = conflicts.ToList();
        if (list.Count == 0) return;

        foreach (var conflict in list)
        {
            if (ConflictServices.Any(s => s.Equals(conflict.Name, StringComparison.OrdinalIgnoreCase)))
            {
                await RunScSafeAsync("stop", conflict.Name).ConfigureAwait(false);
                await RunScSafeAsync("delete", conflict.Name).ConfigureAwait(false);
            }
            else
            {
                var processName = ConflictProcesses
                    .FirstOrDefault(p => p.Exe.Equals(conflict.Name, StringComparison.OrdinalIgnoreCase)).Process
                    ?? Path.GetFileNameWithoutExtension(conflict.Name);
                KillProcesses(processName);
            }
        }

        var requested = list.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            var remaining = FindConflicts()
                .Where(c => requested.Contains(c.Name, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (remaining.Count == 0) return;
            if (deadline.Elapsed >= TimeSpan.FromSeconds(5))
            {
                var names = string.Join(", ", remaining.Select(c => c.Name));
                throw new UserFacingException(
                    $"Не удалось убрать мешающие программы: {names}. Перезапустите компьютер и попробуйте снова.");
            }
            await Task.Delay(200).ConfigureAwait(false);
        }
    }

    /// <summary>True if this version of the app can start every strategy in the folder. Used before an update.</summary>
    public static bool CheckCompatible(string zapretDir)
    {
        var strategies = LoadStrategies(zapretDir);
        var mode = YouTubeModesParser.Parse(Path.Combine(zapretDir, "service.bat")).Resolve(null);
        try
        {
            foreach (var strategy in strategies)
                StrategyParser.BuildCommandLine(strategy.FilePath, zapretDir, GameMode.Off, mode.Options, mode.Profile);
        }
        catch (UserFacingException)
        {
            return false;
        }
        return strategies.Length > 0;
    }

    internal static void EnsureUserLists(string zapretDir)
    {
        var lists = Path.Combine(zapretDir, "lists");
        Directory.CreateDirectory(lists);

        CreateIfMissing(Path.Combine(lists, "ipset-exclude-user.txt"), "203.0.113.113/32\r\n");
        CreateIfMissing(Path.Combine(lists, "list-general-user.txt"),
            "# Never leave this file empty\r\ndomain.example.abc\r\n");
        CreateIfMissing(Path.Combine(lists, "list-exclude-user.txt"), "domain.example.abc\r\n");
    }

    private static void CreateIfMissing(string path, string content)
    {
        if (File.Exists(path)) return;
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private Strategy? FindStrategy(string id)
    {
        var trimmed = id.Trim();
        return _strategies.FirstOrDefault(s => s.Id.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static Strategy[] LoadStrategies(string zapretDir)
    {
        if (!Directory.Exists(zapretDir)) return [];
        return Directory.EnumerateFiles(zapretDir, "*.bat", SearchOption.TopDirectoryOnly)
            .Where(f => !Path.GetFileName(f).StartsWith("service", StringComparison.OrdinalIgnoreCase))
            .Select(f => new Strategy(Path.GetFileNameWithoutExtension(f), f))
            .OrderBy(s => s.Id.Equals("general", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(s => NaturalKey(s.Id), StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string NaturalKey(string id) =>
        Regex.Replace(id, "[0-9]+", match => match.Value.PadLeft(16, '0'));

    private async Task<string?> StartUnderGateAsync(Strategy strategy, AppSettings settings, CancellationToken ct)
    {
        string? error;
        try
        {
            error = await StartCoreAsync(strategy, settings, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await CleanupAfterCancelAsync().ConfigureAwait(false);
            throw;
        }
        catch (UserFacingException e)
        {
            error = e.Message;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception
                                       or InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            error = "Не удалось запустить обход. Перезапустите «Просвет» и попробуйте снова.";
        }

        if (error is null) SetState(ServiceState.On, null);
        else SetState(ServiceState.Failed, error);
        return error;
    }

    private async Task<string?> StartCoreAsync(Strategy strategy, AppSettings settings, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (!File.Exists(strategy.FilePath))
        {
            return $"Способ «{strategy.DisplayName}» не найден. Подберите способ заново.";
        }

        var binDir = Path.Combine(_paths.Zapret, "bin");
        var missing = new List<string>();
        if (!File.Exists(Path.Combine(binDir, "winws2.exe"))) missing.Add("winws2.exe");
        if (!File.Exists(Path.Combine(binDir, "WinDivert.dll"))) missing.Add("WinDivert.dll");
        if (!File.Exists(Path.Combine(binDir, "WinDivert64.sys"))) missing.Add("WinDivert64.sys");
        if (missing.Count > 0)
        {
            return $"Не хватает файлов обхода: {string.Join(", ", missing)}. Вероятно, их удалил антивирус. " +
                   $"Добавьте папку «{_paths.Zapret}» в исключения антивируса и перезапустите «Просвет»: он вернёт файлы на место.";
        }

        var conflicts = FindConflicts();
        if (conflicts.Count > 0)
        {
            var names = string.Join("; ", conflicts.Select(c => c.Description));
            return $"Включить обход мешают другие программы: {names}. Отключите их и попробуйте снова.";
        }

        var mode = _youtubeModes.Resolve(settings.YouTubeMode);
        var arguments = StrategyParser.BuildCommandLine(
            strategy.FilePath, _paths.Zapret, settings.Games, mode.Options, mode.Profile);

        EnsureUserLists(_paths.Zapret);
        await EnableTcpTimestampsBestEffortAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        SetState(ServiceState.Starting, null);

        for (var attempt = 1; ; attempt++)
        {
            ChildProcess child;
            try
            {
                child = ChildProcess.Start(
                    Path.Combine(binDir, "winws2.exe"),
                    arguments,
                    binDir,
                    Path.Combine(_paths.Logs, "bypass.log"));
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                return "Не удалось запустить программу обхода. Перезапустите «Просвет» и попробуйте снова.";
            }

            _process = child;
            _childPid = FindChildProcessId("winws2.exe");
            child.Crashed += _ => OnChildCrashed(child);

            var started = Stopwatch.StartNew();
            while (started.ElapsedMilliseconds < StartupDelayMs && !child.HasExited)
                await Task.Delay(100, ct).ConfigureAwait(false);
            if (!child.HasExited) return null;

            var diedSilently = child.ExitCode == DllInitFailed || child.Tail.Length == 0;
            _process = null;
            _childPid = 0;
            child.Dispose();
            // About one start in 300 dies while Windows loads cygwin1.dll, before winws2 can print anything.
            if (diedSilently && attempt < MaxStartAttempts) continue;
            return "Не удалось включить обход: программа сразу завершилась. " +
                   "Подберите другой способ или запустите проверку компьютера в настройках.";
        }
    }

    private async Task CleanupAfterCancelAsync()
    {
        if (_process is not null || State is ServiceState.Starting or ServiceState.Stopping or ServiceState.On)
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        else if (State != ServiceState.Off)
        {
            SetState(ServiceState.Off, null);
        }
    }

    private async Task StopCoreAsync()
    {
        if (State == ServiceState.Off && _process is null) return;

        SetState(ServiceState.Stopping, null);
        var child = _process;
        _process = null;
        _childPid = 0;

        if (child is not null)
        {
            await child.StopAsync().ConfigureAwait(false);
            child.Dispose();
        }

        if (!AnyProcessRunning("winws") && !AnyProcessRunning("winws2"))
        {
            await RunScSafeAsync("stop", "WinDivert").ConfigureAwait(false);
        }

        SetState(ServiceState.Off, null);
    }

    private void OnChildCrashed(ChildProcess child) => _ = HandleCrashAsync(child);

    private async Task HandleCrashAsync(ChildProcess child)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(_process, child)) return;
            _process = null;
            _childPid = 0;
            child.Dispose();
            SetState(ServiceState.Failed,
                "Обход неожиданно остановился. Включите его снова.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private void SetState(ServiceState state, string? error)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _state != state || _error != error;
            _state = state;
            _error = error;
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    }

    private static async Task EnableTcpTimestampsBestEffortAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var process = StartTool(
                Path.Combine(Environment.SystemDirectory, "netsh.exe"),
                ["interface", "tcp", "set", "global", "timestamps=enabled"]);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException
                                       or IOException or OperationCanceledException)
        {
            // Best effort: the bypass still works without TCP timestamps.
        }
    }

    private static async Task<int> RunScSafeAsync(params string[] args)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var process = StartTool(Path.Combine(Environment.SystemDirectory, "sc.exe"), args);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException
                                       or IOException or OperationCanceledException)
        {
            // The caller verifies afterwards whether the conflict is actually gone.
            return -1;
        }
    }

    private static Process StartTool(string file, IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new InvalidOperationException($"Не удалось запустить {file}.");
    }

    private static bool AnyProcessRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private void KillProcesses(string name)
    {
        var childPid = _childPid != 0 ? _childPid : FindChildProcessId("winws2.exe");
        foreach (var process in Process.GetProcessesByName(name))
        {
            try
            {
                if (process.Id == childPid) continue;
                process.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                // Verified below: a process that could not be stopped is reported to the user.
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint Th32CsSnapProcess = 0x00000002;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr scManager, string serviceName, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string? ExeFile;
    }

    private static int FindChildProcessId(string exeName)
    {
        var snapshot = CreateToolhelp32Snapshot(Th32CsSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return 0;
        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32FirstW(snapshot, ref entry)) return 0;
            var self = Environment.ProcessId;
            do
            {
                if (entry.ParentProcessId == self &&
                    string.Equals(entry.ExeFile, exeName, StringComparison.OrdinalIgnoreCase))
                {
                    return (int)entry.ProcessId;
                }
            } while (Process32NextW(snapshot, ref entry));
            return 0;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }
}

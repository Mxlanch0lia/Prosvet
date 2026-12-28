using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using Prosvet.Core;

namespace Prosvet.Platform;

public static class AutostartXml
{
    public const string TaskName = "Prosvet";
    private static readonly XNamespace TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static string Build(string userSid, string commandPath, string arguments = "--tray")
    {
        if (string.IsNullOrWhiteSpace(userSid))
            throw new ArgumentException("A user SID is required.", nameof(userSid));
        if (string.IsNullOrWhiteSpace(commandPath))
            throw new ArgumentException("A command path is required.", nameof(commandPath));

        var ns = TaskNamespace;
        var task = new XElement(ns + "Task", new XAttribute("version", "1.3"),
            new XElement(ns + "RegistrationInfo",
                new XElement(ns + "Description", "Запуск «Просвет» при входе в Windows")),
            new XElement(ns + "Triggers",
                new XElement(ns + "LogonTrigger",
                    new XElement(ns + "Enabled", "true"),
                    new XElement(ns + "UserId", userSid))),
            new XElement(ns + "Principals",
                new XElement(ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(ns + "UserId", userSid),
                    new XElement(ns + "LogonType", "InteractiveToken"),
                    new XElement(ns + "RunLevel", "HighestAvailable"))),
            new XElement(ns + "Settings",
                new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(ns + "StopIfGoingOnBatteries", "false"),
                new XElement(ns + "AllowHardTerminate", "true"),
                new XElement(ns + "StartWhenAvailable", "false"),
                new XElement(ns + "RunOnlyIfNetworkAvailable", "false"),
                new XElement(ns + "IdleSettings",
                    new XElement(ns + "StopOnIdleEnd", "false"),
                    new XElement(ns + "RestartOnIdle", "false")),
                new XElement(ns + "AllowStartOnDemand", "true"),
                new XElement(ns + "Enabled", "true"),
                new XElement(ns + "Hidden", "false"),
                new XElement(ns + "RunOnlyIfIdle", "false"),
                new XElement(ns + "WakeToRun", "false"),
                new XElement(ns + "ExecutionTimeLimit", "PT0S"),
                // 7, the default, starts everything below normal priority, and winws2 would inherit that.
                new XElement(ns + "Priority", "5")),
            new XElement(ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(ns + "Exec",
                    new XElement(ns + "Command", commandPath),
                    new XElement(ns + "Arguments", arguments))));
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" + task.ToString(SaveOptions.DisableFormatting);
    }

    public static void WriteFile(string path, string xml)
    {
        File.WriteAllText(path, xml, new UnicodeEncoding(byteOrderMark: true, bigEndian: false));
    }
}

public sealed class Autostart : IAutostart
{
    private readonly AppPaths _paths;
    private readonly string _currentAppDir;

    public Autostart(AppPaths paths, string currentAppDir)
    {
        _paths = paths;
        _currentAppDir = Path.GetFullPath(currentAppDir);
    }

    public bool IsEnabled => RunSchtasks("/Query", "/TN", AutostartXml.TaskName) == 0;

    public async Task SetAsync(bool enabled)
    {
        if (enabled) await EnableAsync().ConfigureAwait(false);
        else await DisableAsync().ConfigureAwait(false);
    }

    public Task RefreshAsync()
    {
        var installed = Path.GetFullPath(_paths.InstalledApp);
        if (SamePath(_currentAppDir, installed) || !IsEnabled) return Task.CompletedTask;

        try
        {
            var installedExe = Path.Combine(installed, "Prosvet.exe");
            if (File.Exists(installedExe))
            {
                var installedVersion = ReadFileVersion(installedExe);
                if (Version.TryParse(AppInfo.Version, out var currentVersion) &&
                    installedVersion is not null &&
                    currentVersion.CompareTo(installedVersion) <= 0)
                {
                    return Task.CompletedTask;
                }
            }
            CopyAppToInstalled();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserFacingException(
                "Не удалось обновить копию программы для автозапуска. Перезапустите программу и попробуйте снова.", e);
        }
        return Task.CompletedTask;
    }

    private async Task EnableAsync()
    {
        try
        {
            SecureDirectory.Ensure(_paths.Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserFacingException(
                "Не удалось подготовить папку программы для автозапуска. Запустите программу от имени администратора и попробуйте снова.",
                e);
        }
        var installed = Path.GetFullPath(_paths.InstalledApp);
        if (!SamePath(_currentAppDir, installed))
        {
            try
            {
                CopyAppToInstalled();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new UserFacingException(
                    "Не удалось подготовить копию программы для автозапуска. Перезапустите программу и попробуйте снова.",
                    e);
            }
        }

        string userSid;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            userSid = identity.User?.Value ?? throw new InvalidOperationException("Current user SID is unavailable.");
        }
        catch (Exception e) when (e is InvalidOperationException or SecurityException)
        {
            throw new UserFacingException(
                "Не удалось определить пользователя Windows для автозапуска. Перезапустите программу и попробуйте снова.",
                e);
        }

        var command = Path.Combine(installed, "Prosvet.exe");
        var xml = AutostartXml.Build(userSid, command, "--tray");
        var xmlPath = Path.Combine(_paths.Root, $"autostart-{Guid.NewGuid():N}.xml");
        try
        {
            AutostartXml.WriteFile(xmlPath, xml);
            var result = await RunSchtasksAsync("/Create", "/TN", AutostartXml.TaskName, "/XML", xmlPath, "/F")
                .ConfigureAwait(false);
            if (result != 0)
                throw new UserFacingException(
                    "Не удалось включить автозапуск. Проверьте, что программа запущена от имени администратора, и попробуйте снова.");
        }
        finally
        {
            try
            {
                if (File.Exists(xmlPath)) File.Delete(xmlPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The temporary file is inside the protected data folder and does not affect the task.
            }
        }
    }

    private async Task DisableAsync()
    {
        var result = await RunSchtasksAsync("/Delete", "/TN", AutostartXml.TaskName, "/F").ConfigureAwait(false);
        if (result == 0) return;
        var query = await RunSchtasksAsync("/Query", "/TN", AutostartXml.TaskName).ConfigureAwait(false);
        if (query != 0) return;
        throw new UserFacingException(
            "Не удалось отключить автозапуск. Проверьте, что программа запущена от имени администратора, и попробуйте снова.");
    }

    private void CopyAppToInstalled()
    {
        FolderSwap.Recover(_paths.InstalledApp);
        var staging = FolderSwap.CreateStaging(_paths.InstalledApp);
        try
        {
            FileTree.CopyDirectory(_currentAppDir, staging);
            FolderSwap.Commit(_paths.InstalledApp, preserveUserLists: false);
        }
        catch
        {
            try
            {
                FolderSwap.DeleteDirectory(staging);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A leftover staging folder is removed by FolderSwap.Recover on the next run.
            }
            throw;
        }
    }

    private static Version? ReadFileVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        var text = !string.IsNullOrWhiteSpace(info.ProductVersion) ? info.ProductVersion : info.FileVersion;
        if (string.IsNullOrWhiteSpace(text)) return null;
        var plus = text.IndexOf('+');
        if (plus >= 0) text = text[..plus];
        return Version.TryParse(text.Trim(), out var version) ? version : null;
    }

    private static bool SamePath(string first, string second) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
            StringComparison.OrdinalIgnoreCase);

    private static string SchtasksPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe");

    private static int RunSchtasks(params string[] arguments)
    {
        var info = new ProcessStartInfo(SchtasksPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)
            ?? throw new UserFacingException(
                "Не удалось запустить планировщик заданий Windows. Перезапустите программу и попробуйте снова.");
        process.WaitForExit();
        return process.ExitCode;
    }

    private static async Task<int> RunSchtasksAsync(params string[] arguments)
    {
        var info = new ProcessStartInfo(SchtasksPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            throw new UserFacingException(
                "Не удалось запустить планировщик заданий Windows. Перезапустите программу и попробуйте снова.", e);
        }
        if (process is null)
            throw new UserFacingException(
                "Не удалось запустить планировщик заданий Windows. Перезапустите программу и попробуйте снова.");
        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            await output.ConfigureAwait(false);
            await error.ConfigureAwait(false);
            return process.ExitCode;
        }
    }
}

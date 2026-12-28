using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Prosvet.Core;
using Prosvet.Infrastructure;
using Prosvet.ViewModels;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Prosvet;

public partial class App : Application
{
    private const string MutexName = @"Local\Prosvet.SingleInstance";
    private const string ShowEventName = @"Local\Prosvet.ShowWindow";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;
    private ThemeManager? _themeManager;
    private ShellViewModel? _shell;
    private MainWindow? _window;
    private Services? _services;
    private AppPaths? _paths;
    private Forms.NotifyIcon? _tray;
    private Forms.ContextMenuStrip? _trayMenu;
    private Forms.ToolStripMenuItem? _bypassItem;
    private Forms.ToolStripMenuItem? _telegramItem;

    private bool _startInTray;
    private string? _shotPath;
    private bool _reallyExit;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            await RunStartupAsync(e.Args);
        }
        catch (Exception ex)
        {
            AppLog.Error("Startup", ex);
            ShowFatalMessage();
            Shutdown(1);
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _reallyExit = true;
        _ = ExitApplicationAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DisposeTray();
        CleanupSingleInstance();
        _themeManager?.Dispose();
        base.OnExit(e);
    }

    private async Task RunStartupAsync(string[] args)
    {
        _startInTray = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        var demo = false;
        string? themeArg = null;
        string? shotArg = null;
#if DEBUG
        Demo.DemoScenario scenario = Demo.DemoScenario.Off;
        demo = args.Any(a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        var scenarioLabel = GetArg(args, "--demo-state=") ?? string.Empty;
        if (scenarioLabel.Length > 0) Demo.DemoParse.Parse(scenarioLabel, out scenario);
        themeArg = GetArg(args, "--theme=");
        shotArg = GetArg(args, "--shot=");
#endif
        _shotPath = shotArg;

        if (!AcquireSingleInstance())
        {
            Shutdown(0);
            return;
        }

#if DEBUG
        _paths = demo ? Demo.DemoEnvironment.Paths : AppPaths.Default();
#else
        _paths = AppPaths.Default();
#endif
        // Before anything is read from or written to the folder: see SecureDirectory.
        if (!demo) await Task.Run(() => SecureDirectory.Ensure(_paths.Root));
        AppLog.Configure(_paths.Logs);

        bool? forcedDark = null;
        if (themeArg is not null)
        {
            if (themeArg.Equals("dark", StringComparison.OrdinalIgnoreCase)) forcedDark = true;
            else if (themeArg.Equals("light", StringComparison.OrdinalIgnoreCase)) forcedDark = false;
        }
        _themeManager = new ThemeManager(forcedDark);
        _themeManager.Changed += (_, _) => _window?.ApplyTheme(_themeManager.IsDark);

#if DEBUG
        if (demo) _services = Services.CreateDemo(scenario);
        else
#endif
        _services = Services.CreateReal(_paths);

        _shell = new ShellViewModel(_services, _paths, new WpfUiDispatcher(), new WpfClipboard());
        _shell.ShowRequested += (_, _) => ShowMainWindow();
        _shell.ExitConfirmed += OnExitConfirmed;

#if DEBUG
        if (demo)
        {
            _shell.MarkReadyForDemo();
            await Demo.DemoSetup.ApplyAsync(_shell, scenario);
        }
#endif

        _window = new MainWindow { DataContext = _shell };
        _window.SourceInitialized += (_, _) => _window.ApplyTheme(_themeManager.IsDark);
        _window.Closing += OnWindowClosing;

        _services.Bypass.Changed += OnServiceChanged;
        _services.Telegram.Changed += OnServiceChanged;

        if (_shotPath is null) CreateTray();

        if (_shotPath is null && _startInTray)
        {
            ShowTrayHintOnce();
        }
        else
        {
            _window.Show();
            if (_themeManager.IsDark) _window.ApplyTheme(true);
        }

        if (!demo)
        {
            _ = _shell.InitializeAsync();
        }

        if (_shotPath is not null)
        {
            await Task.Delay(1500);
            try
            {
                Screenshot.Save(_window, _shotPath);
            }
            catch (Exception ex)
            {
                AppLog.Error("Screenshot", ex);
            }
            await ExitApplicationAsync();
        }
    }

    private bool AcquireSingleInstance()
    {
        _mutex = new Mutex(true, MutexName, out var created);
        if (!created)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(ShowEventName);
                existing.Set();
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
            {
                AppLog.Info($"Second instance could not signal the first one: {ex.Message}");
            }
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => PostToUi(ShowMainWindow),
            null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    private void CleanupSingleInstance()
    {
        _showWait?.Unregister(null);
        _showWait = null;
        _showEvent?.Dispose();
        _showEvent = null;
        if (_mutex is null) return;
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (System.ApplicationException ex)
        {
            AppLog.Error("Mutex.Release", ex);
        }
        _mutex.Dispose();
        _mutex = null;
    }

    private void ShowMainWindow()
    {
        if (_window is null) return;
        NativeWindow.BringToFront(_window);
        if (_themeManager is not null) _window.ApplyTheme(_themeManager.IsDark);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_reallyExit) return;
        e.Cancel = true;
        if (_shell?.IsExitConfirmOpen == true && _shell.CancelExitCommand.CanExecute(null))
            _shell.CancelExitCommand.Execute(null);
        _window?.Hide();
        ShowTrayHintOnce();
    }

    private void OnExitConfirmed(object? sender, EventArgs e)
    {
        _ = ExitApplicationAsync();
    }

    private void ShowTrayHintOnce()
    {
        if (_services is null || _tray is null) return;
        if (_services.Settings.Current.TrayHintShown) return;
        try
        {
            _services.Settings.Update(s => s with { TrayHintShown = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("TrayHintSetting", ex);
        }
        try
        {
            _tray.ShowBalloonTip(4000, AppInfo.Name,
                "Программа продолжает работать в трее. Открыть её можно из значка рядом с часами.",
                Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            AppLog.Error("TrayHint", ex);
        }
    }

    private void CreateTray()
    {
        var openItem = new Forms.ToolStripMenuItem("Открыть");
        openItem.Click += (_, _) => ShowMainWindow();

        _bypassItem = new Forms.ToolStripMenuItem("Обход Discord и YouTube");
        _bypassItem.Click += async (_, _) =>
        {
            if (_shell is null || _services is null) return;
            try
            {
                var wantOn = _services.Bypass.State is not (ServiceState.On or ServiceState.Starting);
                if (wantOn) await _shell.Main.RequestBypassOnAsync();
                else await _shell.Main.RequestBypassOffAsync();
            }
            catch (Exception ex)
            {
                _shell.ReportUnexpected(ex, "Tray.Bypass");
            }
            UpdateTrayChecks();
        };

        _telegramItem = new Forms.ToolStripMenuItem("Telegram");
        _telegramItem.Click += async (_, _) =>
        {
            if (_shell is null || _services is null) return;
            try
            {
                var wantOn = _services.Telegram.State is not (ServiceState.On or ServiceState.Starting);
                if (wantOn) await _shell.Main.RequestTelegramOnAsync();
                else
                {
                    await _shell.Main.RequestTelegramOffAsync();
                    if (_services.Telegram.State == ServiceState.Off
                        && _services.Settings.Current.TelegramPortUsed
                        && _window is not { IsVisible: true })
                    {
                        ShowTrayBalloon(6000,
                            "Прокси выключен. Если Telegram не загружается, отключите прокси и в нём: Настройки → Продвинутые настройки → Тип соединения",
                            Forms.ToolTipIcon.Info);
                    }
                }
            }
            catch (Exception ex)
            {
                _shell.ReportUnexpected(ex, "Tray.Telegram");
            }
            UpdateTrayChecks();
        };

        var exitItem = new Forms.ToolStripMenuItem("Выход");
        exitItem.Click += async (_, _) =>
        {
            if (_shell is not null && _services is not null
                && _services.Telegram.State is ServiceState.On or ServiceState.Starting)
            {
                if (_shell.IsExitConfirmOpen)
                {
                    await ExitApplicationAsync();
                    return;
                }
                ShowMainWindow();
                _shell.AskExit();
                return;
            }
            await ExitApplicationAsync();
        };

        _trayMenu = new Forms.ContextMenuStrip();
        _trayMenu.Items.Add(openItem);
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add(_bypassItem);
        _trayMenu.Items.Add(_telegramItem);
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add(exitItem);

        _tray = new Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = AppInfo.Name,
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowMainWindow();
        UpdateTrayChecks();
    }

    private static Drawing.Icon LoadTrayIcon()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream;
        return new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    private void DisposeTray()
    {
        if (_tray is null) return;
        try
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Error("Tray.Dispose", ex);
        }
        _tray = null;
        _trayMenu?.Dispose();
        _trayMenu = null;
        _bypassItem = null;
        _telegramItem = null;
    }

    private void OnServiceChanged(object? sender, EventArgs e) => PostToUi(UpdateTrayChecks);

    private void ShowTrayBalloon(int timeout, string text, Forms.ToolTipIcon icon)
    {
        if (_tray is null) return;
        try
        {
            _tray.ShowBalloonTip(timeout, AppInfo.Name, text, icon);
        }
        catch (Exception ex)
        {
            AppLog.Error("TrayNotice", ex);
        }
    }

    private void PostToUi(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        try
        {
            Dispatcher.BeginInvoke(action);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
        {
            AppLog.Error("PostToUi", ex);
        }
    }

    private void UpdateTrayChecks()
    {
        if (_services is null) return;
        if (_bypassItem is not null)
            _bypassItem.Checked = _services.Bypass.State is ServiceState.On or ServiceState.Starting;
        if (_telegramItem is not null)
            _telegramItem.Checked = _services.Telegram.State is ServiceState.On or ServiceState.Starting;
    }

    private async Task ExitApplicationAsync()
    {
        if (_exiting) return;
        _exiting = true;
        _reallyExit = true;
        await StopServicesAsync();
        DisposeTray();
        if (_shell is not null) _shell.ExitConfirmed -= OnExitConfirmed;
        try
        {
            _shell?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Error("Shell.Dispose", ex);
        }
        Shutdown(0);
    }

    private async Task StopServicesAsync()
    {
        if (_services is null) return;
        await StopOneAsync(_services.Bypass.StopAsync, "Exit.Bypass");
        await StopOneAsync(_services.Telegram.StopAsync, "Exit.Telegram");
    }

    private static async Task StopOneAsync(Func<Task> stop, string area)
    {
        try
        {
            await stop();
        }
        catch (Exception ex)
        {
            AppLog.Error(area, ex);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        AppLog.Error("Dispatcher", e.Exception);
        ShowCalmError();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception) AppLog.Error("AppDomain", exception);
        else AppLog.Info("AppDomain unhandled error without exception object.");
        PostToUi(ShowCalmError);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLog.Error("Task", e.Exception);
        e.SetObserved();
        PostToUi(ShowCalmError);
    }

    private void ShowCalmError()
    {
        const string message = "Что-то пошло не так. Подробности записаны в журнал. Попробуйте ещё раз.";
        if (_shell is not null)
        {
            _shell.ShowNotice(message);
            if (_window is { IsVisible: false } && _tray is not null)
            {
                try
                {
                    _tray.ShowBalloonTip(4000, AppInfo.Name, message, Forms.ToolTipIcon.Warning);
                }
                catch (Exception ex)
                {
                    AppLog.Error("TrayNotice", ex);
                }
            }
            return;
        }
        ShowMessageBox(message);
    }

    private void ShowFatalMessage()
    {
        ShowMessageBox("Не удалось запустить программу. Подробности записаны в журнал. Попробуйте перезапустить программу.");
    }

    private static void ShowMessageBox(string message)
    {
        try
        {
            MessageBox.Show(message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            AppLog.Error("MessageBox", ex);
        }
    }

    private static string? GetArg(string[] args, string prefix)
    {
        var value = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return value is null ? null : value[prefix.Length..];
    }
}

using System.Diagnostics;
using System.IO;
using Prosvet.Core;
using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public sealed record YouTubeModeOption(string Id, string Title);

public sealed class SettingsPageViewModel : PageViewModel
{
    private readonly Services _services;
    private readonly AppPaths _paths;
    private readonly ShellViewModel _shell;
    private readonly SemaphoreSlim _restartGate = new(1, 1);

    private bool _loading = true;
    private IReadOnlyList<Strategy> _strategies;
    private IReadOnlyList<YouTubeModeOption> _youtubeModes;
    private Strategy? _selectedStrategy;
    private YouTubeModeOption? _selectedYouTubeMode;
    private bool _autostartEnabled;
    private bool _autostartBusy = true;
    private string _autostartError = string.Empty;
    private bool _restoreOnStart;
    private bool _isGamesOn;
    private string _errorMessage = string.Empty;
    private string _helpError = string.Empty;
    private string _aboutError = string.Empty;

    private bool _isCheckingUpdate;
    private bool _isInstallingUpdate;
    private string _updateMessage = string.Empty;
    private bool _updateMessageIsError;
    private double _updateProgress;
    private string _updateProgressText = string.Empty;
    private UpdateInfo? _pendingUpdate;

    public SettingsPageViewModel(Services services, AppPaths paths, ShellViewModel shell)
    {
        _services = services;
        _paths = paths;
        _shell = shell;

        _strategies = services.Bypass.Strategies;
        _youtubeModes = BuildYouTubeModes();
        _restoreOnStart = services.Settings.Current.RestoreOnStart;
        _isGamesOn = services.Settings.Current.Games == GameMode.On;
        _selectedStrategy = FindStrategy(services.Settings.Current.Strategy);
        _selectedYouTubeMode = FindYouTubeMode(services.Settings.Current.YouTubeMode ?? services.Bypass.DefaultYouTubeMode);

        OpenSitesCommand = new RelayCommand(() => _shell.OpenSites());
        OpenDiagnosticsCommand = new RelayCommand(() => _shell.OpenDiagnosticsFromSettings());
        OpenLogsCommand = new RelayCommand(OpenLogs);
        OpenFlowsealCommand = new RelayCommand(() => OpenLink("https://github.com/Flowseal/zapret-discord-youtube", AboutErrorSetter));
        OpenTelegramProxyCommand = new RelayCommand(() => OpenLink("https://github.com/Flowseal/tg-ws-proxy", AboutErrorSetter));
        OpenBolVanCommand = new RelayCommand(() => OpenLink("https://github.com/bol-van/zapret2", AboutErrorSetter));
        OpenThirdPartyCommand = new RelayCommand(OpenThirdParty);
        CheckUpdatesCommand = new AsyncCommand(CheckUpdatesAsync, () => !IsUpdating,
            ex => _shell.ReportUnexpected(ex, "Проверка обновлений"));
        InstallUpdateCommand = new AsyncCommand(InstallUpdateAsync, () => HasPendingUpdate && !IsUpdating,
            ex => _shell.ReportUnexpected(ex, "Установка обновления"));

        _loading = false;
        _ = LoadAutostartAsync();
    }

    public IReadOnlyList<Strategy> Strategies
    {
        get => _strategies;
        private set
        {
            if (!SetProperty(ref _strategies, value)) return;
            OnPropertyChanged(nameof(StrategyPlaceholderVisible));
        }
    }

    public Strategy? SelectedStrategy
    {
        get => _selectedStrategy;
        set
        {
            if (_loading || value is null || Equals(_selectedStrategy, value)) return;
            if (!SetProperty(ref _selectedStrategy, value)) return;
            OnPropertyChanged(nameof(StrategyPlaceholderVisible));
            var id = value?.Id;
            _services.Settings.Update(s => s with { Strategy = id });
            _ = RestartAsync();
        }
    }

    public bool StrategyPlaceholderVisible => SelectedStrategy is null;

    public IReadOnlyList<YouTubeModeOption> YouTubeModes
    {
        get => _youtubeModes;
        private set => SetProperty(ref _youtubeModes, value);
    }

    public YouTubeModeOption? SelectedYouTubeMode
    {
        get => _selectedYouTubeMode;
        set
        {
            if (_loading || value is null || Equals(_selectedYouTubeMode, value)) return;
            if (!SetProperty(ref _selectedYouTubeMode, value)) return;
            var id = value is null || value.Id == _services.Bypass.DefaultYouTubeMode ? null : value.Id;
            _services.Settings.Update(s => s with { YouTubeMode = id });
            _ = RestartAsync();
        }
    }

    public bool IsGamesOn
    {
        get => _isGamesOn;
        set
        {
            if (_loading || _isGamesOn == value) return;
            if (!SetProperty(ref _isGamesOn, value)) return;
            _services.Settings.Update(s => s with { Games = value ? GameMode.On : GameMode.Off });
            _ = RestartAsync();
        }
    }

    public bool AutostartEnabled
    {
        get => _autostartEnabled;
        set
        {
            if (_loading || _autostartEnabled == value) return;
            if (!SetProperty(ref _autostartEnabled, value)) return;
            _ = ChangeAutostartAsync(value);
        }
    }

    public bool IsAutostartSwitchEnabled => !_autostartBusy;
    public string AutostartError => _autostartError;
    public bool HasAutostartError => _autostartError.Length > 0;

    public bool RestoreOnStart
    {
        get => _restoreOnStart;
        set
        {
            if (_loading || _restoreOnStart == value) return;
            if (!SetProperty(ref _restoreOnStart, value)) return;
            _services.Settings.Update(s => s with { RestoreOnStart = value });
        }
    }

    public string ErrorMessage => _errorMessage;
    public bool HasError => _errorMessage.Length > 0;

    public string HelpError => _helpError;
    public bool HasHelpError => _helpError.Length > 0;
    public string AboutError => _aboutError;
    public bool HasAboutError => _aboutError.Length > 0;

    public string AppLine => $"{AppInfo.Name}, версия {AppInfo.Version}";

    public string VersionLine => $"Способы обхода, версия {_services.Updater.InstalledVersion}";

    public bool IsCheckingUpdate => _isCheckingUpdate;
    public bool IsInstallingUpdate => _isInstallingUpdate;
    public bool IsUpdating => _isCheckingUpdate || _isInstallingUpdate;
    public string UpdateButtonText => _isCheckingUpdate ? "Проверяем…" : "Проверить обновления";
    public string UpdateMessage => _updateMessage;
    public bool HasUpdateMessage => _updateMessage.Length > 0;
    public bool UpdateMessageIsError => _updateMessageIsError;
    public bool IsUpdateProgressVisible => _isCheckingUpdate || _isInstallingUpdate;
    public double UpdateProgress => _updateProgress;
    public string UpdateProgressText => _updateProgressText;
    public bool IsInstallProgressTextVisible => _isInstallingUpdate;
    public bool HasPendingUpdate => _pendingUpdate is not null && !IsUpdating;

    public RelayCommand OpenSitesCommand { get; }
    public RelayCommand OpenDiagnosticsCommand { get; }
    public RelayCommand OpenLogsCommand { get; }
    public RelayCommand OpenFlowsealCommand { get; }
    public RelayCommand OpenTelegramProxyCommand { get; }
    public RelayCommand OpenBolVanCommand { get; }
    public RelayCommand OpenThirdPartyCommand { get; }
    public AsyncCommand CheckUpdatesCommand { get; }
    public AsyncCommand InstallUpdateCommand { get; }

    public override void Dispose()
    {
        // Pending restarts may still finish; they only touch services, not this page.
    }

    private Action<string> AboutErrorSetter => message =>
    {
        _aboutError = message;
        OnPropertyChanged(nameof(AboutError));
        OnPropertyChanged(nameof(HasAboutError));
    };

    private async Task RestartAsync()
    {
        await _restartGate.WaitAsync();
        try
        {
            SetError(string.Empty);
            await _services.Bypass.RestartIfOnAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Bypass.RestartIfOn", ex);
            SetError(ex is UserFacingException
                ? ex.Message
                : "Не удалось применить настройку. Попробуйте изменить её ещё раз.");
        }
        finally
        {
            _restartGate.Release();
        }
    }

    /// <summary>Asks the Windows task scheduler, which is too slow for the UI thread.</summary>
    private async Task LoadAutostartAsync()
    {
        try
        {
            _autostartEnabled = await Task.Run(() => _services.Autostart.IsEnabled);
        }
        catch (Exception ex)
        {
            AppLog.Error("Autostart.Query", ex);
        }
        _autostartBusy = false;
        OnPropertyChanged(nameof(AutostartEnabled));
        OnPropertyChanged(nameof(IsAutostartSwitchEnabled));
    }

    private async Task ChangeAutostartAsync(bool enabled)
    {
        _autostartBusy = true;
        _autostartError = string.Empty;
        OnPropertyChanged(nameof(IsAutostartSwitchEnabled));
        OnPropertyChanged(nameof(AutostartError));
        OnPropertyChanged(nameof(HasAutostartError));
        try
        {
            await _services.Autostart.SetAsync(enabled);
        }
        catch (Exception ex)
        {
            AppLog.Error("Autostart.Set", ex);
            _autostartError = ex is UserFacingException
                ? ex.Message
                : "Не удалось изменить автозапуск. Попробуйте ещё раз.";
            _autostartEnabled = _services.Autostart.IsEnabled;
            OnPropertyChanged(nameof(AutostartEnabled));
        }
        finally
        {
            _autostartBusy = false;
            OnPropertyChanged(nameof(IsAutostartSwitchEnabled));
            OnPropertyChanged(nameof(AutostartError));
            OnPropertyChanged(nameof(HasAutostartError));
        }
    }

    private async Task CheckUpdatesAsync()
    {
        _isCheckingUpdate = true;
        _pendingUpdate = null;
        _updateMessageIsError = false;
        _updateMessage = "Проверяем обновления…";
        NotifyUpdateState();
        try
        {
            var update = await _services.Updater.CheckAsync(CancellationToken.None);
            if (update is null)
            {
                _pendingUpdate = null;
                _updateMessage = "Установлена последняя версия.";
            }
            else
            {
                _pendingUpdate = update;
                _updateMessage = $"Доступна версия {update.Version}.";
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Updater.Check", ex);
            _pendingUpdate = null;
            _updateMessage = ex is UserFacingException
                ? ex.Message
                : "Не удалось проверить обновления. Проверьте подключение к интернету и попробуйте ещё раз.";
            _updateMessageIsError = true;
        }
        finally
        {
            _isCheckingUpdate = false;
            NotifyUpdateState();
        }
    }

    private async Task InstallUpdateAsync()
    {
        var update = _pendingUpdate;
        if (update is null) return;
        var wasOn = _services.Bypass.State is ServiceState.On or ServiceState.Starting;
        _isInstallingUpdate = true;
        _updateMessage = "Обновляем способы обхода…";
        _updateMessageIsError = false;
        _updateProgress = 0;
        _updateProgressText = "0 %";
        NotifyUpdateState();

        var installed = false;
        try
        {
            if (_services.Bypass.State is ServiceState.On or ServiceState.Starting)
            {
                _services.Settings.Update(s => s with { BypassWasOn = false });
                await _services.Bypass.StopAsync();
            }

            var progress = new Progress<double>(value =>
            {
                _updateProgress = Math.Clamp(value, 0, 1) * 100;
                _updateProgressText = $"{Math.Round(_updateProgress)} %";
                OnPropertyChanged(nameof(UpdateProgress));
                OnPropertyChanged(nameof(UpdateProgressText));
            });
            await _services.Updater.InstallAsync(update, progress, CancellationToken.None);
            installed = true;
            _services.Bypass.Reload();
            ReloadChoices();
            _pendingUpdate = null;
            _updateProgress = 100;
            _updateProgressText = "100 %";
            _updateMessage = $"Версия {update.Version} установлена.";
            OnPropertyChanged(nameof(VersionLine));
        }
        catch (Exception ex)
        {
            AppLog.Error("Updater.Install", ex);
            _updateMessage = ex is UserFacingException
                ? ex.Message
                : "Не удалось установить обновление. Старая версия осталась. Попробуйте ещё раз.";
            _updateMessageIsError = true;
        }
        finally
        {
            _isInstallingUpdate = false;
        }

        if (wasOn)
        {
            _services.Settings.Update(s => s with { BypassWasOn = true });
            try
            {
                await _services.Bypass.StartAsync();
            }
            catch (Exception ex)
            {
                AppLog.Error("Bypass.StartAfterUpdate", ex);
            }
            if (installed && _services.Bypass.State == ServiceState.Failed)
            {
                _updateMessage = $"Версия {update.Version} установлена, но обход не удалось включить. Включите его на главной странице.";
                _updateMessageIsError = true;
            }
        }
        NotifyUpdateState();
    }

    private void ReloadChoices()
    {
        _loading = true;
        try
        {
            Strategies = _services.Bypass.Strategies;
            _selectedStrategy = FindStrategy(_services.Settings.Current.Strategy);
            OnPropertyChanged(nameof(SelectedStrategy));
            OnPropertyChanged(nameof(StrategyPlaceholderVisible));

            _youtubeModes = BuildYouTubeModes();
            OnPropertyChanged(nameof(YouTubeModes));
            _selectedYouTubeMode = FindYouTubeMode(_services.Settings.Current.YouTubeMode ?? _services.Bypass.DefaultYouTubeMode);
            OnPropertyChanged(nameof(SelectedYouTubeMode));
        }
        finally
        {
            _loading = false;
        }
    }

    private IReadOnlyList<YouTubeModeOption> BuildYouTubeModes() =>
        _services.Bypass.YouTubeModes.Select(m => new YouTubeModeOption(m.Id, m.Title)).ToList();

    private Strategy? FindStrategy(string? id) =>
        id is null
            ? null
            : Strategies.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private YouTubeModeOption? FindYouTubeMode(string id) =>
        YouTubeModes.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
        ?? YouTubeModes.FirstOrDefault(m => m.Id.Equals(_services.Bypass.DefaultYouTubeMode, StringComparison.OrdinalIgnoreCase))
        ?? YouTubeModes.FirstOrDefault();

    private void OpenLogs()
    {
        SetHelpError(string.Empty);
        try
        {
            Directory.CreateDirectory(_paths.Logs);
            OpenWithExplorer(_paths.Logs);
        }
        catch (Exception ex)
        {
            AppLog.Error("OpenLogs", ex);
            SetHelpError("Не удалось открыть папку с журналами. Попробуйте ещё раз.");
        }
    }

    private void OpenThirdParty()
    {
        AboutErrorSetter(string.Empty);
        var file = FindThirdPartyFile();
        if (file is null)
        {
            AboutErrorSetter("Файл THIRD-PARTY.md не найден рядом с программой.");
            return;
        }
        OpenLink(file, AboutErrorSetter);
    }

    private static string? FindThirdPartyFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 7 && directory is not null; depth++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "THIRD-PARTY.md");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private void OpenLink(string target, Action<string> setError)
    {
        setError(string.Empty);
        try
        {
            OpenWithExplorer(target);
        }
        catch (Exception ex)
        {
            AppLog.Error("OpenLink", ex);
            setError("Не удалось открыть ссылку. Попробуйте ещё раз.");
        }
    }

    private static void OpenWithExplorer(string target)
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"\"{target}\"") { UseShellExecute = false });
    }

    private void SetError(string message)
    {
        _errorMessage = message;
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
    }

    private void SetHelpError(string message)
    {
        _helpError = message;
        OnPropertyChanged(nameof(HelpError));
        OnPropertyChanged(nameof(HasHelpError));
    }

    private void NotifyUpdateState()
    {
        OnPropertyChanged(nameof(IsCheckingUpdate));
        OnPropertyChanged(nameof(IsInstallingUpdate));
        OnPropertyChanged(nameof(IsUpdating));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(UpdateMessage));
        OnPropertyChanged(nameof(HasUpdateMessage));
        OnPropertyChanged(nameof(UpdateMessageIsError));
        OnPropertyChanged(nameof(IsUpdateProgressVisible));
        OnPropertyChanged(nameof(UpdateProgress));
        OnPropertyChanged(nameof(UpdateProgressText));
        OnPropertyChanged(nameof(IsInstallProgressTextVisible));
        OnPropertyChanged(nameof(HasPendingUpdate));
        CheckUpdatesCommand.RaiseCanExecuteChanged();
        InstallUpdateCommand.RaiseCanExecuteChanged();
    }
}

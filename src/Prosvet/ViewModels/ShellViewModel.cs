using Prosvet.Core;
using Prosvet.Infrastructure;
using CoreOldSetup = Prosvet.Core.OldSetup;

namespace Prosvet.ViewModels;

public sealed class ShellViewModel : ObservableObject, IDisposable
{
    private readonly Services _services;
    private readonly AppPaths _paths;
    private readonly IUiDispatcher _ui;
    private PageViewModel? _currentPage;
    private PickPageViewModel? _savedPick;
    private OldSetupViewModel? _oldSetup;
    private bool _isReady;
    private bool _isPreparing;
    private string _startupError = string.Empty;
    private string _notice = string.Empty;
    private bool _isExitConfirmOpen;
    private bool _disposed;

    public ShellViewModel(Services services, AppPaths paths, IUiDispatcher ui, IClipboard clipboard)
    {
        _services = services;
        _paths = paths;
        _ui = ui;
        Main = new MainPageViewModel(services, this, ui, clipboard);
        RetryStartupCommand = new AsyncCommand(InitializeAsync, () => !_isPreparing && !_isReady,
            ex => ReportUnexpected(ex, "Startup"));
        DismissNoticeCommand = new RelayCommand(DismissNotice, () => HasNotice);
        ConfirmExitCommand = new RelayCommand(ConfirmExit, () => _isExitConfirmOpen);
        CancelExitCommand = new RelayCommand(CancelExit, () => _isExitConfirmOpen);
    }

    public MainPageViewModel Main { get; }
    public PageViewModel? CurrentPage => _currentPage;

    public OldSetupViewModel? OldSetup
    {
        get => _oldSetup;
        private set
        {
            if (!SetProperty(ref _oldSetup, value)) return;
            OnPropertyChanged(nameof(HasOldSetup));
        }
    }

    public bool HasOldSetup => _oldSetup is not null;
    public bool IsExitConfirmOpen => _isExitConfirmOpen;
    public AsyncCommand RetryStartupCommand { get; }
    public RelayCommand DismissNoticeCommand { get; }
    public RelayCommand ConfirmExitCommand { get; }
    public RelayCommand CancelExitCommand { get; }

    public bool IsStartupVisible => !_isReady;
    public bool IsPreparing => _isPreparing;
    public string StartupError => _startupError;
    public bool HasStartupError => _startupError.Length > 0;
    public string Notice => _notice;
    public bool HasNotice => _notice.Length > 0;

    public event EventHandler? ShowRequested;
    public event EventHandler? ExitConfirmed;

    /// <summary>Ends when the last strategy search has cleaned up after itself. Never faults.</summary>
    public Task PickTask { get; set; } = Task.CompletedTask;

    public async Task InitializeAsync()
    {
        if (_isPreparing || _isReady || _disposed) return;
        _isPreparing = true;
        _startupError = string.Empty;
        NotifyStartup();
        RetryStartupCommand.RaiseCanExecuteChanged();
        try
        {
            await Task.Run(() => SecureDirectory.Ensure(_paths.Root));
            await _services.PayloadInstaller.EnsureAsync(CancellationToken.None);
            _services.Bypass.Reload();
            _ = RefreshAutostartAsync();
            var oldSetup = await FindOldSetupAsync();
            if (_disposed) return;
            _isReady = true;
            _isPreparing = false;
            NotifyStartup();
            Main.OnNavigatedTo();
            SetCurrentPage(Main);
            if (oldSetup is not null)
            {
                OldSetup = new OldSetupViewModel(_services, this, oldSetup);
                RequestShowWindow();
            }
            else
            {
                _ = RestoreAsync();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Startup", ex);
            if (_disposed) return;
            _startupError = ex is UserFacingException
                ? ex.Message
                : "Не удалось подготовить файлы. Проверьте подключение к интернету, свободное место на диске и нажмите «Повторить».";
            _isPreparing = false;
            NotifyStartup();
        }
        finally
        {
            RetryStartupCommand.RaiseCanExecuteChanged();
        }
    }

    public void MarkReadyForDemo()
    {
        _isReady = true;
        _isPreparing = false;
        _startupError = string.Empty;
        NotifyStartup();
        Main.OnNavigatedTo();
        SetCurrentPage(Main);
    }

#if DEBUG
    public void ShowOldSetupForDemo()
    {
        var setup = _services.OldSetup.Find();
        if (setup is not null) OldSetup = new OldSetupViewModel(_services, this, setup);
    }
#endif

    public async Task CompleteOldSetupImportAsync(CoreOldSetup setup)
    {
        OldSetup = null;
        Main.OnNavigatedTo();
        await RestoreAsync();
        if (_disposed) return;
        if (string.IsNullOrWhiteSpace(_services.Settings.Current.Strategy) && setup.Zapret is not null)
            OpenPickFirst(true);
    }

    public async Task DeclineOldSetupAsync()
    {
        _services.OldSetup.Decline();
        OldSetup = null;
        await RestoreAsync();
    }

    public void ShowMain()
    {
        if (_disposed) return;
        if (_savedPick is not null)
        {
            DisposePage(_savedPick);
            _savedPick = null;
        }
        if (!ReferenceEquals(_currentPage, Main)) DisposePage(_currentPage);
        SetCurrentPage(Main);
        Main.OnNavigatedTo();
    }

    public void OpenSettings()
    {
        if (_disposed) return;
        DisposePage(_currentPage);
        SetCurrentPage(new SettingsPageViewModel(_services, _paths, this));
    }

    public void OpenSites()
    {
        if (_disposed) return;
        DisposePage(_currentPage);
        SetCurrentPage(new UserSitesPageViewModel(_services, this));
    }

    public PickPageViewModel OpenPickFirst(bool startAfterPick)
    {
        if (_disposed) return new PickPageViewModel(_services, this, startAfterPick);
        DisposePage(_currentPage);
        if (_savedPick is not null)
        {
            DisposePage(_savedPick);
            _savedPick = null;
        }
        var pick = new PickPageViewModel(_services, this, startAfterPick);
        SetCurrentPage(pick);
        if (startAfterPick) RequestShowWindow();
        return pick;
    }

    public void OpenDiagnosticsFromSettings()
    {
        if (_disposed) return;
        DisposePage(_currentPage);
        var diagnostics = new DiagnosticsPageViewModel(_services, this, DiagnosticsOrigin.Settings);
        SetCurrentPage(diagnostics);
        diagnostics.Start();
    }

    public void OpenDiagnosticsFromPick()
    {
        if (_disposed) return;
        _savedPick = _currentPage as PickPageViewModel;
        var diagnostics = new DiagnosticsPageViewModel(_services, this, DiagnosticsOrigin.Pick);
        SetCurrentPage(diagnostics);
        diagnostics.Start();
    }

    public void BackFromDiagnostics()
    {
        if (_disposed) return;
        var diagnostics = _currentPage as DiagnosticsPageViewModel;
        var origin = diagnostics?.Origin ?? DiagnosticsOrigin.Main;
        DisposePage(_currentPage);
        if (origin == DiagnosticsOrigin.Pick && _savedPick is not null)
        {
            var pick = _savedPick;
            _savedPick = null;
            SetCurrentPage(pick);
            return;
        }
        if (origin == DiagnosticsOrigin.Settings)
        {
            OpenSettings();
            return;
        }
        ShowMain();
    }

    public async Task ApplyPickedStrategyAsync(string strategyId)
    {
        _services.Settings.Update(s => s with { Strategy = strategyId });
        ShowMain();
        await Main.RequestBypassOnAsync();
    }

    public async Task ApplyStandardStrategyAsync(string strategyId, bool startAfterPick)
    {
        _services.Settings.Update(s => s with { Strategy = strategyId });
        ShowMain();
        if (startAfterPick) await Main.RequestBypassOnAsync();
    }

    public void RequestShowWindow() => ShowRequested?.Invoke(this, EventArgs.Empty);

    public void AskExit()
    {
        if (_disposed || _isExitConfirmOpen) return;
        _isExitConfirmOpen = true;
        OnPropertyChanged(nameof(IsExitConfirmOpen));
        ConfirmExitCommand.RaiseCanExecuteChanged();
        CancelExitCommand.RaiseCanExecuteChanged();
    }

    public void ReportUnexpected(Exception ex, string area)
    {
        AppLog.Error(area, ex);
        ShowNotice(ex is UserFacingException ? ex.Message : "Что-то пошло не так. Попробуйте ещё раз.");
    }

    public void ShowNotice(string message)
    {
        _notice = message;
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(HasNotice));
        DismissNoticeCommand.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposePage(_currentPage);
        if (_savedPick is not null && !ReferenceEquals(_savedPick, _currentPage)) DisposePage(_savedPick);
        Main.Dispose();
    }

    /// <summary>Keeps the copy that Windows starts in step with the program the user has just opened.</summary>
    private async Task RefreshAutostartAsync()
    {
        try
        {
            await Task.Run(_services.Autostart.RefreshAsync);
        }
        catch (Exception ex)
        {
            AppLog.Error("Autostart.Refresh", ex);
        }
    }

    private async Task<CoreOldSetup?> FindOldSetupAsync()
    {
        try
        {
            return await Task.Run(_services.OldSetup.Find);
        }
        catch (Exception ex)
        {
            AppLog.Error("OldSetup.Find", ex);
            return null;
        }
    }

    /// <summary>Stops a running strategy search and waits until it has put the bypass back to off.</summary>
    public async Task StopPickAsync()
    {
        if (_currentPage is PickPageViewModel { IsRunning: true }) ShowMain();
        await PickTask;
    }

    private async Task RestoreAsync()
    {
        if (!_services.Settings.Current.RestoreOnStart) return;
        if (_services.Settings.Current.BypassWasOn && !string.IsNullOrWhiteSpace(_services.Settings.Current.Strategy))
        {
            try
            {
                await Main.RequestBypassOnAsync();
            }
            catch (Exception ex)
            {
                AppLog.Error("Restore.Bypass", ex);
            }
        }
        if (_services.Settings.Current.TelegramWasOn)
        {
            try
            {
                await Main.RequestTelegramOnAsync();
            }
            catch (Exception ex)
            {
                AppLog.Error("Restore.Telegram", ex);
            }
        }
    }

    private void DismissNotice()
    {
        _notice = string.Empty;
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(HasNotice));
        DismissNoticeCommand.RaiseCanExecuteChanged();
    }

    private void ConfirmExit()
    {
        if (!_isExitConfirmOpen) return;
        CloseExitConfirm();
        ExitConfirmed?.Invoke(this, EventArgs.Empty);
    }

    private void CancelExit()
    {
        if (!_isExitConfirmOpen) return;
        CloseExitConfirm();
    }

    private void CloseExitConfirm()
    {
        _isExitConfirmOpen = false;
        OnPropertyChanged(nameof(IsExitConfirmOpen));
        ConfirmExitCommand.RaiseCanExecuteChanged();
        CancelExitCommand.RaiseCanExecuteChanged();
    }

    private void SetCurrentPage(PageViewModel? page)
    {
        _currentPage = page;
        OnPropertyChanged(nameof(CurrentPage));
    }

    private void DisposePage(PageViewModel? page)
    {
        if (page is null || ReferenceEquals(page, Main)) return;
        page.Dispose();
    }

    private void NotifyStartup()
    {
        OnPropertyChanged(nameof(IsStartupVisible));
        OnPropertyChanged(nameof(IsPreparing));
        OnPropertyChanged(nameof(StartupError));
        OnPropertyChanged(nameof(HasStartupError));
    }
}

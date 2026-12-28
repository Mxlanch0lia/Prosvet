using System.Collections.ObjectModel;
using Prosvet.Core;
using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public sealed class MainPageViewModel : PageViewModel
{
    private const string CopyLinkDefault = "Скопировать ссылку";
    private const string CopyLinkDone = "Скопировано";

    private readonly Services _services;
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IClipboard _clipboard;

    private bool _disposed;
    private bool _bypassBusy;
    private bool _bypassBusyOn;
    private bool _telegramBusy;
    private bool _telegramBusyOn;
    private bool _checkingSites;
    private bool _hasConflicts;
    private bool _canConfirmConflicts;
    private string? _bypassActionError;
    private string? _telegramActionError;
    private string? _sitesError;
    private string _copyLinkText = CopyLinkDefault;
    private CancellationTokenSource? _siteCheckCts;
    private CancellationTokenSource? _copyResetCts;

    public MainPageViewModel(Services services, ShellViewModel shell, IUiDispatcher ui, IClipboard clipboard)
    {
        _services = services;
        _shell = shell;
        _ui = ui;
        _clipboard = clipboard;

        YouTubeSite = new SiteItemViewModel("YouTube");
        DiscordSite = new SiteItemViewModel("Discord");
        TelegramSite = new SiteItemViewModel("Сайт Telegram");

        PickCommand = new RelayCommand(() => _shell.OpenPickFirst(false));
        SettingsCommand = new RelayCommand(() => _shell.OpenSettings());
        CheckSitesCommand = new AsyncCommand(CheckSitesAsync, () => !_checkingSites,
            ex => _shell.ReportUnexpected(ex, "Проверка доступа"));
        ConnectTelegramCommand = new RelayCommand(ConnectTelegram, () => TelegramConnectEnabled);
        CopyLinkCommand = new RelayCommand(CopyLink);
        ConfirmConflictsCommand = new AsyncCommand(ConfirmConflictsAsync, () => _canConfirmConflicts,
            ex => _shell.ReportUnexpected(ex, "Отключение другой программы"));
        CancelConflictsCommand = new RelayCommand(CancelConflicts, () => _hasConflicts);

        _services.Bypass.Changed += OnBypassChanged;
        _services.Telegram.Changed += OnTelegramChanged;
    }

    public bool IsBypassChecked
    {
        get => _bypassBusy ? _bypassBusyOn : _services.Bypass.State is ServiceState.On or ServiceState.Starting;
        set
        {
            if (value == IsBypassChecked) return;
            _ = HandleBypassToggleAsync(value);
            OnPropertyChanged();
        }
    }

    public bool IsBypassSwitchEnabled =>
        !_bypassBusy && _services.Bypass.State is ServiceState.Off or ServiceState.On or ServiceState.Failed;

    public string BypassStatusText
    {
        get
        {
            if (_bypassBusy) return _bypassBusyOn ? "Включаем…" : "Выключаем…";
            return _services.Bypass.State switch
            {
                ServiceState.Starting => "Включаем…",
                ServiceState.On => "Работает",
                ServiceState.Stopping => "Выключаем…",
                ServiceState.Failed => string.IsNullOrWhiteSpace(_services.Bypass.Error)
                    ? "Не удалось включить. Попробуйте ещё раз."
                    : _services.Bypass.Error,
                _ => "Выключено",
            };
        }
    }

    public bool BypassStatusIsError => !_bypassBusy && _services.Bypass.State == ServiceState.Failed;

    public string StrategyDisplayName
    {
        get
        {
            var id = _services.Settings.Current.Strategy;
            if (string.IsNullOrWhiteSpace(id)) return "Не подобран";
            var strategy = _services.Bypass.Strategies.FirstOrDefault(s =>
                s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            return strategy?.DisplayName ?? new Strategy(id, string.Empty).DisplayName;
        }
    }

    public bool HasBypassActionError => !string.IsNullOrEmpty(_bypassActionError);
    public string BypassActionError => _bypassActionError ?? string.Empty;

    public bool IsTelegramChecked
    {
        get => _telegramBusy ? _telegramBusyOn : _services.Telegram.State is ServiceState.On or ServiceState.Starting;
        set
        {
            if (value == IsTelegramChecked) return;
            _ = HandleTelegramToggleAsync(value);
            OnPropertyChanged();
        }
    }

    public bool IsTelegramSwitchEnabled =>
        !_telegramBusy && _services.Telegram.State is ServiceState.Off or ServiceState.On or ServiceState.Failed;

    public string TelegramStatusText
    {
        get
        {
            if (_telegramBusy) return _telegramBusyOn ? "Включаем…" : "Выключаем…";
            return _services.Telegram.State switch
            {
                ServiceState.Starting => "Включаем…",
                ServiceState.On => "Работает",
                ServiceState.Stopping => "Выключаем…",
                ServiceState.Failed => string.IsNullOrWhiteSpace(_services.Telegram.Error)
                    ? "Не удалось включить. Попробуйте ещё раз."
                    : _services.Telegram.Error,
                _ => "Выключено",
            };
        }
    }

    public bool TelegramStatusIsError => !_telegramBusy && _services.Telegram.State == ServiceState.Failed;

    public bool TelegramConnectEnabled =>
        !_telegramBusy && _services.Telegram.State == ServiceState.On && _services.Telegram.IsTelegramInstalled;

    public bool TelegramMissingNoteVisible => !_services.Telegram.IsTelegramInstalled;

    public string TelegramMissingNote =>
        "Telegram не найден на этом компьютере. Скопируйте ссылку и откройте её на устройстве с Telegram.";

    public string TelegramHint =>
        !_telegramBusy
        && _services.Telegram.State is ServiceState.Off or ServiceState.Failed
        && _services.Settings.Current.TelegramPortUsed
            ? "Если Telegram не загружается, отключите прокси в нём самом: Настройки → Продвинутые настройки → Тип соединения"
            : "Чтобы Telegram работал через прокси, подключите его один раз";

    public bool HasTelegramActionError => !string.IsNullOrEmpty(_telegramActionError);
    public string TelegramActionError => _telegramActionError ?? string.Empty;
    public string CopyLinkText => _copyLinkText;

    public string BandTitle => ComputeBand().Title;
    public string BandSubtitle => ComputeBand().Subtitle;
    public bool BandHasSubtitle => BandSubtitle.Length > 0;
    public double BandOpenness => ComputeBand().Openness;
    public bool BandOnSky => BandOpenness >= 1;

    public SiteItemViewModel YouTubeSite { get; }
    public SiteItemViewModel DiscordSite { get; }
    public SiteItemViewModel TelegramSite { get; }
    public bool IsCheckingSites => _checkingSites;
    public bool HasSitesError => !string.IsNullOrEmpty(_sitesError);
    public string SitesError => _sitesError ?? string.Empty;

    public ObservableCollection<ConflictItemViewModel> Conflicts { get; } = [];
    public bool HasConflicts => _hasConflicts;
    public bool CanConfirmConflicts => _canConfirmConflicts;

    public RelayCommand PickCommand { get; }
    public RelayCommand SettingsCommand { get; }
    public AsyncCommand CheckSitesCommand { get; }
    public RelayCommand ConnectTelegramCommand { get; }
    public RelayCommand CopyLinkCommand { get; }
    public AsyncCommand ConfirmConflictsCommand { get; }
    public RelayCommand CancelConflictsCommand { get; }

    public void OnNavigatedTo()
    {
        NotifyBypass();
        NotifyTelegram();
        NotifyBand();
    }

    public async Task RequestBypassOnAsync()
    {
        if (_shell.HasOldSetup)
        {
            _shell.RequestShowWindow();
            return;
        }
        if (_bypassBusy) return;
        await _shell.StopPickAsync();
        if (_bypassBusy) return;
        if (_services.Bypass.State is ServiceState.On or ServiceState.Starting) return;
        if (string.IsNullOrWhiteSpace(_services.Settings.Current.Strategy))
        {
            NotifyBypass();
            _shell.OpenPickFirst(true);
            return;
        }

        IReadOnlyList<Conflict> conflicts;
        try
        {
            conflicts = await Task.Run(_services.Bypass.FindConflicts);
        }
        catch (Exception ex)
        {
            AppLog.Error("Bypass.FindConflicts", ex);
            SetBypassActionError(ex, "Не удалось проверить программы обхода. Попробуйте ещё раз.");
            NotifyBypass();
            return;
        }

        if (conflicts.Count > 0)
        {
            ShowConflicts(conflicts);
            NotifyBypass();
            _shell.RequestShowWindow();
            return;
        }

        await StartBypassAsync();
    }

    public async Task RequestTelegramOnAsync()
    {
        if (_shell.HasOldSetup)
        {
            _shell.RequestShowWindow();
            return;
        }
        if (_telegramBusy) return;
        if (_services.Telegram.State is ServiceState.On or ServiceState.Starting) return;
        await StartTelegramAsync();
    }

    public Task RequestBypassOffAsync() => _shell.HasOldSetup ? ShowWindowOnlyAsync() : TurnBypassOffAsync();
    public Task RequestTelegramOffAsync() => _shell.HasOldSetup ? ShowWindowOnlyAsync() : TurnTelegramOffAsync();

    private Task ShowWindowOnlyAsync()
    {
        _shell.RequestShowWindow();
        return Task.CompletedTask;
    }

    public async Task CheckSitesAsync()
    {
        if (_checkingSites) return;
        _checkingSites = true;
        _sitesError = null;
        OnPropertyChanged(nameof(IsCheckingSites));
        OnPropertyChanged(nameof(HasSitesError));
        OnPropertyChanged(nameof(SitesError));
        CheckSitesCommand.RaiseCanExecuteChanged();

        _siteCheckCts?.Cancel();
        _siteCheckCts?.Dispose();
        _siteCheckCts = new CancellationTokenSource();
        YouTubeSite.State = SiteState.Checking;
        DiscordSite.State = SiteState.Checking;
        TelegramSite.State = SiteState.Checking;

        try
        {
            var checks = await _services.SiteChecker.CheckAsync(_siteCheckCts.Token);
            if (checks.Count >= 3)
            {
                YouTubeSite.State = checks[0].State;
                DiscordSite.State = checks[1].State;
                TelegramSite.State = checks[2].State;
            }
            else
            {
                YouTubeSite.State = SiteState.Unknown;
                DiscordSite.State = SiteState.Unknown;
                TelegramSite.State = SiteState.Unknown;
                _sitesError = "Не удалось проверить доступ. Попробуйте ещё раз.";
            }
        }
        catch (OperationCanceledException)
        {
            YouTubeSite.State = SiteState.Unknown;
            DiscordSite.State = SiteState.Unknown;
            TelegramSite.State = SiteState.Unknown;
        }
        catch (Exception ex)
        {
            AppLog.Error("SiteChecker", ex);
            YouTubeSite.State = SiteState.Unknown;
            DiscordSite.State = SiteState.Unknown;
            TelegramSite.State = SiteState.Unknown;
            _sitesError = ex is UserFacingException
                ? ex.Message
                : "Не удалось проверить доступ. Проверьте подключение к интернету и попробуйте ещё раз.";
        }
        finally
        {
            if (!_disposed)
            {
                _checkingSites = false;
                OnPropertyChanged(nameof(IsCheckingSites));
                OnPropertyChanged(nameof(HasSitesError));
                OnPropertyChanged(nameof(SitesError));
                CheckSitesCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _services.Bypass.Changed -= OnBypassChanged;
        _services.Telegram.Changed -= OnTelegramChanged;
        _siteCheckCts?.Cancel();
        _siteCheckCts?.Dispose();
        _copyResetCts?.Cancel();
        _copyResetCts?.Dispose();
    }

    private async Task HandleBypassToggleAsync(bool on)
    {
        if (on) await RequestBypassOnAsync();
        else await TurnBypassOffAsync();
    }

    private async Task TurnBypassOffAsync()
    {
        if (_bypassBusy) return;
        await _shell.StopPickAsync();
        if (_bypassBusy) return;
        _bypassActionError = null;
        _services.Settings.Update(s => s with { BypassWasOn = false });
        _bypassBusy = true;
        _bypassBusyOn = false;
        NotifyBypass();
        try
        {
            await _services.Bypass.StopAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Bypass.Stop", ex);
            SetBypassActionError(ex, "Не удалось выключить обход. Попробуйте ещё раз.");
        }
        finally
        {
            _bypassBusy = false;
        }
        NotifyBypass();
    }

    private async Task StartBypassAsync()
    {
        _bypassActionError = null;
        OnPropertyChanged(nameof(BypassActionError));
        OnPropertyChanged(nameof(HasBypassActionError));
        _bypassBusy = true;
        _bypassBusyOn = true;
        _services.Settings.Update(s => s with { BypassWasOn = true });
        NotifyBypass();
        try
        {
            await _services.Bypass.StartAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Bypass.Start", ex);
            SetBypassActionError(ex, "Не удалось включить обход. Попробуйте ещё раз.");
        }
        finally
        {
            _bypassBusy = false;
        }
        NotifyBypass();
    }

    private async Task HandleTelegramToggleAsync(bool on)
    {
        if (on) await RequestTelegramOnAsync();
        else await TurnTelegramOffAsync();
    }

    private async Task TurnTelegramOffAsync()
    {
        if (_telegramBusy) return;
        _telegramActionError = null;
        _services.Settings.Update(s => s with { TelegramWasOn = false });
        _telegramBusy = true;
        _telegramBusyOn = false;
        NotifyTelegram();
        try
        {
            await _services.Telegram.StopAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Telegram.Stop", ex);
            SetTelegramActionError(ex, "Не удалось выключить Telegram. Попробуйте ещё раз.");
        }
        finally
        {
            _telegramBusy = false;
        }
        NotifyTelegram();
    }

    private async Task StartTelegramAsync()
    {
        _telegramActionError = null;
        OnPropertyChanged(nameof(TelegramActionError));
        OnPropertyChanged(nameof(HasTelegramActionError));
        _telegramBusy = true;
        _telegramBusyOn = true;
        _services.Settings.Update(s => s with { TelegramWasOn = true });
        NotifyTelegram();
        try
        {
            await _services.Telegram.StartAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Telegram.Start", ex);
            SetTelegramActionError(ex, "Не удалось включить Telegram. Попробуйте ещё раз.");
        }
        finally
        {
            _telegramBusy = false;
        }
        NotifyTelegram();
    }

    private void ShowConflicts(IReadOnlyList<Conflict> conflicts)
    {
        Conflicts.Clear();
        foreach (var conflict in conflicts) Conflicts.Add(new ConflictItemViewModel(conflict));
        _hasConflicts = true;
        _canConfirmConflicts = Conflicts.Count > 0 && Conflicts.All(c => c.CanRemove);
        OnPropertyChanged(nameof(HasConflicts));
        OnPropertyChanged(nameof(CanConfirmConflicts));
        ConfirmConflictsCommand.RaiseCanExecuteChanged();
        CancelConflictsCommand.RaiseCanExecuteChanged();
    }

    private async Task ConfirmConflictsAsync()
    {
        var toRemove = Conflicts.Where(c => c.CanRemove).Select(c => c.Conflict).ToList();
        HideConflicts();
        NotifyBypass();
        try
        {
            await _services.Bypass.RemoveConflictsAsync(toRemove);
        }
        catch (Exception ex)
        {
            AppLog.Error("Bypass.RemoveConflicts", ex);
            SetBypassActionError(ex, "Не удалось отключить другую программу. Отключите её вручную и попробуйте снова.");
            NotifyBypass();
            return;
        }
        await StartBypassAsync();
    }

    private void CancelConflicts()
    {
        HideConflicts();
        NotifyBypass();
    }

    private void HideConflicts()
    {
        _hasConflicts = false;
        _canConfirmConflicts = false;
        Conflicts.Clear();
        OnPropertyChanged(nameof(HasConflicts));
        OnPropertyChanged(nameof(CanConfirmConflicts));
        ConfirmConflictsCommand.RaiseCanExecuteChanged();
        CancelConflictsCommand.RaiseCanExecuteChanged();
    }

    private void ConnectTelegram()
    {
        if (!TelegramConnectEnabled) return;
        _telegramActionError = null;
        try
        {
            _services.Telegram.OpenInTelegram();
        }
        catch (Exception ex)
        {
            AppLog.Error("Telegram.Open", ex);
            SetTelegramActionError(ex, "Не удалось открыть Telegram. Проверьте, что Telegram установлен, и попробуйте ещё раз.");
        }
        OnPropertyChanged(nameof(TelegramActionError));
        OnPropertyChanged(nameof(HasTelegramActionError));
    }

    private void CopyLink()
    {
        try
        {
            _clipboard.SetText(_services.Telegram.Link);
        }
        catch (Exception ex)
        {
            AppLog.Error("Clipboard", ex);
            SetTelegramActionError(ex, "Не удалось скопировать ссылку. Попробуйте ещё раз.");
            OnPropertyChanged(nameof(TelegramActionError));
            OnPropertyChanged(nameof(HasTelegramActionError));
            return;
        }

        _telegramActionError = null;
        OnPropertyChanged(nameof(TelegramActionError));
        OnPropertyChanged(nameof(HasTelegramActionError));
        _copyLinkText = CopyLinkDone;
        OnPropertyChanged(nameof(CopyLinkText));

        _copyResetCts?.Cancel();
        _copyResetCts?.Dispose();
        _copyResetCts = new CancellationTokenSource();
        _ = ResetCopyTextAsync(_copyResetCts.Token);
    }

    private async Task ResetCopyTextAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(1800, ct);
            if (_disposed) return;
            _copyLinkText = CopyLinkDefault;
            OnPropertyChanged(nameof(CopyLinkText));
        }
        catch (OperationCanceledException)
        {
            // A newer click or closing the page cancels the pending reset.
        }
    }

    private void OnBypassChanged(object? sender, EventArgs e) =>
        _ui.Post(() =>
        {
            if (_disposed) return;
            NotifyBypass();
        });

    private void OnTelegramChanged(object? sender, EventArgs e) =>
        _ui.Post(() =>
        {
            if (_disposed) return;
            NotifyTelegram();
        });

    private void NotifyBypass()
    {
        OnPropertyChanged(nameof(IsBypassChecked));
        OnPropertyChanged(nameof(IsBypassSwitchEnabled));
        OnPropertyChanged(nameof(BypassStatusText));
        OnPropertyChanged(nameof(BypassStatusIsError));
        OnPropertyChanged(nameof(StrategyDisplayName));
        OnPropertyChanged(nameof(BypassActionError));
        OnPropertyChanged(nameof(HasBypassActionError));
        NotifyBand();
    }

    private void NotifyTelegram()
    {
        OnPropertyChanged(nameof(IsTelegramChecked));
        OnPropertyChanged(nameof(IsTelegramSwitchEnabled));
        OnPropertyChanged(nameof(TelegramStatusText));
        OnPropertyChanged(nameof(TelegramStatusIsError));
        OnPropertyChanged(nameof(TelegramConnectEnabled));
        OnPropertyChanged(nameof(TelegramMissingNoteVisible));
        OnPropertyChanged(nameof(TelegramHint));
        OnPropertyChanged(nameof(TelegramActionError));
        OnPropertyChanged(nameof(HasTelegramActionError));
        ConnectTelegramCommand.RaiseCanExecuteChanged();
        NotifyBand();
    }

    private void NotifyBand()
    {
        OnPropertyChanged(nameof(BandTitle));
        OnPropertyChanged(nameof(BandSubtitle));
        OnPropertyChanged(nameof(BandHasSubtitle));
        OnPropertyChanged(nameof(BandOpenness));
        OnPropertyChanged(nameof(BandOnSky));
    }

    private (string Title, string Subtitle, double Openness) ComputeBand()
    {
        var bypassStarting = _bypassBusy ? _bypassBusyOn : _services.Bypass.State == ServiceState.Starting;
        var bypassOn = !_bypassBusy && _services.Bypass.State == ServiceState.On;
        var bypassFailed = !_bypassBusy && _services.Bypass.State == ServiceState.Failed;
        var telegramStarting = _telegramBusy ? _telegramBusyOn : _services.Telegram.State == ServiceState.Starting;
        var telegramOn = !_telegramBusy && _services.Telegram.State == ServiceState.On;
        var anyStarting = bypassStarting || telegramStarting;

        string title;
        string subtitle;
        if (bypassFailed)
        {
            title = "Не получилось включить";
            subtitle = "Причина указана ниже";
        }
        else if (anyStarting)
        {
            title = "Включаем…";
            subtitle = string.Empty;
        }
        else if (bypassOn && telegramOn)
        {
            title = "Всё включено";
            subtitle = "Окно можно закрыть, всё продолжит работать";
        }
        else if (bypassOn)
        {
            title = "Обход включён";
            subtitle = "Discord и YouTube должны открываться";
        }
        else if (telegramOn)
        {
            title = "Telegram включён";
            subtitle = "Обход для Discord и YouTube выключен";
        }
        else
        {
            title = "Обход выключен";
            subtitle = "Включите то, чем пользуетесь";
        }

        double openness;
        if (bypassFailed && !telegramOn && !telegramStarting) openness = 0;
        else if (bypassOn || telegramOn) openness = 1;
        else if (anyStarting) openness = 0.25;
        else openness = 0;
        return (title, subtitle, openness);
    }

    private void SetBypassActionError(Exception ex, string fallback)
    {
        _bypassActionError = ex is UserFacingException ? ex.Message : fallback;
        OnPropertyChanged(nameof(BypassActionError));
        OnPropertyChanged(nameof(HasBypassActionError));
    }

    private void SetTelegramActionError(Exception ex, string fallback)
    {
        _telegramActionError = ex is UserFacingException ? ex.Message : fallback;
        OnPropertyChanged(nameof(TelegramActionError));
        OnPropertyChanged(nameof(HasTelegramActionError));
    }
}

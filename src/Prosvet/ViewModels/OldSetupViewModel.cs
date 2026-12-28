using Prosvet.Core;
using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public sealed class OldSetupViewModel : ObservableObject
{
    private readonly Services _services;
    private readonly ShellViewModel _shell;
    private readonly OldSetup _setup;
    private bool _startWithWindows;
    private bool _isImporting;
    private string _error = string.Empty;

    public OldSetupViewModel(Services services, ShellViewModel shell, OldSetup setup)
    {
        _services = services;
        _shell = shell;
        _setup = setup;
        _startWithWindows = setup.StartsWithWindows;
        Lines = BuildLines(services, setup);
        ImportCommand = new AsyncCommand(ImportAsync, () => !_isImporting,
            ex => _shell.ReportUnexpected(ex, "OldSetup.Import"));
        DeclineCommand = new AsyncCommand(DeclineAsync, () => !_isImporting,
            ex => _shell.ReportUnexpected(ex, "OldSetup.Decline"));
    }

    public string Title => "Нашли ваши настройки";
    public IReadOnlyList<string> Lines { get; }

    public string Note =>
        "Старые программы будут отключены, вместе с «Просветом» они мешают друг другу. Их файлы останутся на месте.";

    public bool ShowStartWithWindows => _setup.StartsWithWindows;

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => SetProperty(ref _startWithWindows, value);
    }

    public bool IsImporting => _isImporting;
    public bool IsSwitchEnabled => !_isImporting;
    public string ImportButtonText => _isImporting ? "Переносим…" : "Перенести";
    public string Error => _error;
    public bool HasError => _error.Length > 0;

    public AsyncCommand ImportCommand { get; }
    public AsyncCommand DeclineCommand { get; }

    private async Task ImportAsync()
    {
        _error = string.Empty;
        NotifyError();
        _isImporting = true;
        NotifyImporting();
        try
        {
            await _services.OldSetup.ImportAsync(_setup, StartWithWindows);
        }
        catch (Exception ex)
        {
            if (ex is not UserFacingException) AppLog.Error("OldSetup.Import", ex);
            _error = ex is UserFacingException
                ? ex.Message
                : "Не удалось перенести настройки. Попробуйте ещё раз.";
            _isImporting = false;
            NotifyError();
            NotifyImporting();
            return;
        }
        _isImporting = false;
        NotifyImporting();
        await _shell.CompleteOldSetupImportAsync(_setup);
    }

    private async Task DeclineAsync()
    {
        if (_isImporting) return;
        await _shell.DeclineOldSetupAsync();
    }

    private void NotifyImporting()
    {
        OnPropertyChanged(nameof(IsImporting));
        OnPropertyChanged(nameof(IsSwitchEnabled));
        OnPropertyChanged(nameof(ImportButtonText));
        DeclineCommand.RaiseCanExecuteChanged();
    }

    private void NotifyError()
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }

    private static IReadOnlyList<string> BuildLines(Services services, OldSetup setup)
    {
        var lines = new List<string>();
        if (setup.Zapret is { } zapret)
        {
            var strategy = zapret.Strategy is null
                ? null
                : services.Bypass.Strategies.FirstOrDefault(s =>
                    s.Id.Equals(zapret.Strategy, StringComparison.OrdinalIgnoreCase));
            var sites = zapret.Sites.Count;
            if (strategy is not null)
            {
                var line = $"Запрет: способ {strategy.DisplayName}";
                if (sites > 0) line += $", свои сайты: {sites}";
                lines.Add(line);
            }
            else
            {
                lines.Add(sites > 0
                    ? $"Запрет: свои сайты: {sites}. Способ подберём заново"
                    : "Запрет: способ подберём заново");
            }
        }
        if (setup.Telegram is not null)
            lines.Add("Telegram-прокси: заново подключать Telegram не придётся");
        return lines;
    }
}

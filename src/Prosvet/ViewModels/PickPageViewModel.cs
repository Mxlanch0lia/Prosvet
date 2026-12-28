using System.Windows.Input;
using Prosvet.Core;
using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public enum PickPageState { First, Running, Result }

public sealed class PickPageViewModel : PageViewModel
{
    private readonly Services _services;
    private readonly ShellViewModel _shell;
    private readonly bool _startAfterPick;
    private PickPageState _state = PickPageState.First;
    private Strategy? _best;
    private bool _disposed;
    private int _runId;
    private CancellationTokenSource? _cts;

    private double _progressValue;
    private double _progressMaximum = 24;
    private string _progressText = "Начинаем подбор…";
    private string _currentName = string.Empty;
    private string _bestLine = "Лучший пока не найден";
    private string _resultTitle = string.Empty;
    private string _resultText = string.Empty;
    private string _resultNote = string.Empty;
    private string _resultPrimaryText = string.Empty;
    private string _resultSecondaryText = string.Empty;
    private string _firstError = string.Empty;
    private ICommand? _resultPrimaryCommand;
    private ICommand? _resultSecondaryCommand;

    public PickPageViewModel(Services services, ShellViewModel shell, bool startAfterPick)
    {
        _services = services;
        _shell = shell;
        _startAfterPick = startAfterPick;

        StartCommand = new AsyncCommand(StartPickAsync, () => _state is PickPageState.First or PickPageState.Result,
            ex => _shell.ReportUnexpected(ex, "Подбор способа"));
        StandardCommand = new AsyncCommand(StandardAsync, () => _state == PickPageState.First,
            ex => _shell.ReportUnexpected(ex, "Стандартный способ"));
        StopCommand = new RelayCommand(Stop, () => _state == PickPageState.Running);
        BackCommand = new RelayCommand(() => _shell.ShowMain());
        EnableCommand = new AsyncCommand(EnableAsync, () => _state == PickPageState.Result && _best is not null,
            ex => _shell.ReportUnexpected(ex, "Включение обхода"));
        DiagnosticsCommand = new RelayCommand(() => _shell.OpenDiagnosticsFromPick());
        CloseCommand = new RelayCommand(() => _shell.ShowMain());
    }

    public bool StartAfterPick => _startAfterPick;
    public bool IsFirst => _state == PickPageState.First;
    public bool IsRunning => _state == PickPageState.Running;
    public bool IsResult => _state == PickPageState.Result;

    public double ProgressValue { get => _progressValue; private set => SetProperty(ref _progressValue, value); }
    public double ProgressMaximum { get => _progressMaximum; private set => SetProperty(ref _progressMaximum, value); }
    public string ProgressText { get => _progressText; private set => SetProperty(ref _progressText, value); }
    public string CurrentName { get => _currentName; private set => SetProperty(ref _currentName, value); }
    public string BestLine { get => _bestLine; private set => SetProperty(ref _bestLine, value); }

    public string FirstError { get => _firstError; private set { if (SetProperty(ref _firstError, value)) OnPropertyChanged(nameof(HasFirstError)); } }
    public bool HasFirstError => FirstError.Length > 0;

    public string ResultTitle { get => _resultTitle; private set => SetProperty(ref _resultTitle, value); }
    public string ResultText { get => _resultText; private set => SetProperty(ref _resultText, value); }
    public string ResultNote { get => _resultNote; private set { if (SetProperty(ref _resultNote, value)) OnPropertyChanged(nameof(HasResultNote)); } }
    public bool HasResultNote => ResultNote.Length > 0;
    public string ResultPrimaryText { get => _resultPrimaryText; private set => SetProperty(ref _resultPrimaryText, value); }
    public string ResultSecondaryText { get => _resultSecondaryText; private set => SetProperty(ref _resultSecondaryText, value); }
    public ICommand? ResultPrimaryCommand { get => _resultPrimaryCommand; private set => SetProperty(ref _resultPrimaryCommand, value); }
    public ICommand? ResultSecondaryCommand
    {
        get => _resultSecondaryCommand;
        private set
        {
            if (!SetProperty(ref _resultSecondaryCommand, value)) return;
            OnPropertyChanged(nameof(HasResultSecondary));
        }
    }
    public bool HasResultSecondary => ResultSecondaryCommand is not null;

    public AsyncCommand StartCommand { get; }
    public AsyncCommand StandardCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand BackCommand { get; }
    public AsyncCommand EnableCommand { get; }
    public RelayCommand DiagnosticsCommand { get; }
    public RelayCommand CloseCommand { get; }

    public async Task StartPickAsync()
    {
        if (_disposed) return;
        var runId = ++_runId;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _best = null;
        FirstError = string.Empty;
        SetState(PickPageState.Running);
        ProgressText = "Начинаем подбор…";
        CurrentName = string.Empty;
        BestLine = "Лучший пока не найден";
        ProgressMaximum = 24;
        ProgressValue = 0;

        var progress = new Progress<PickProgress>(p =>
        {
            if (_disposed || runId != _runId || _state != PickPageState.Running) return;
            ApplyProgress(p);
        });

        var previous = _shell.PickTask;
        var finished = new TaskCompletionSource();
        _shell.PickTask = finished.Task;
        try
        {
            await previous;
            token.ThrowIfCancellationRequested();
            if (_services.Bypass.State is ServiceState.On or ServiceState.Starting)
            {
                _services.Settings.Update(s => s with { BypassWasOn = false });
                await _services.Bypass.StopAsync();
            }

            var result = await _services.Picker.PickAsync(progress, token);
            if (_disposed || runId != _runId) return;
            ApplyResult(result);
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && runId == _runId && _state == PickPageState.Running)
                SetState(PickPageState.First);
        }
        catch (Exception ex)
        {
            AppLog.Error("Picker", ex);
            if (_disposed || runId != _runId) return;
            _best = null;
            ResultTitle = "Не удалось подобрать способ";
            ResultText = ex is UserFacingException
                ? ex.Message
                : "Что-то пошло не так. Попробуйте ещё раз.";
            ResultNote = string.Empty;
            ResultPrimaryText = "Повторить";
            ResultPrimaryCommand = StartCommand;
            ResultSecondaryText = "Назад";
            ResultSecondaryCommand = BackCommand;
            SetState(PickPageState.Result);
        }
        finally
        {
            finished.SetResult();
        }
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _runId++;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private async Task StandardAsync()
    {
        FirstError = string.Empty;
        var strategy = _services.Bypass.Strategies.FirstOrDefault(s => s.Id.Equals("general", StringComparison.OrdinalIgnoreCase))
                       ?? _services.Bypass.Strategies.FirstOrDefault();
        if (strategy is null)
        {
            FirstError = "Стандартный способ не найден. Начните подбор.";
            return;
        }
        await _shell.ApplyStandardStrategyAsync(strategy.Id, _startAfterPick);
    }

    private async Task EnableAsync()
    {
        var best = _best;
        if (best is null) return;
        await _shell.ApplyPickedStrategyAsync(best.Id);
    }

    private void Stop()
    {
        _runId++;
        _cts?.Cancel();
        SetState(PickPageState.First);
    }

    private void ApplyProgress(PickProgress progress)
    {
        ProgressMaximum = Math.Max(1, progress.Total);
        ProgressValue = progress.Index;
        ProgressText = $"Способ {progress.Index} из {progress.Total}";
        CurrentName = progress.Current.DisplayName;
        BestLine = progress.Best is null
            ? "Лучший пока не найден"
            : $"Лучший пока: {progress.Best.DisplayName}, успешных проверок {progress.BestScore} из {progress.MaxScore}";
    }

    private void ApplyResult(PickResult result)
    {
        ResultNote = string.Empty;
        switch (result.Outcome)
        {
            case PickOutcome.Found when result.Best is not null:
                _best = result.Best;
                _services.Settings.Update(s => s with { Strategy = result.Best.Id });
                ResultTitle = $"Нашли: {result.Best.DisplayName}";
                ResultText = $"Успешных проверок: {result.Score} из {result.MaxScore}.";
                ResultNote = result.Score < result.MaxScore
                    ? "Не всё открывается: часть сайтов может не работать. Можно включить и проверить."
                    : string.Empty;
                ResultPrimaryText = "Включить";
                ResultPrimaryCommand = EnableCommand;
                ResultSecondaryText = "Подобрать снова";
                ResultSecondaryCommand = StartCommand;
                break;
            case PickOutcome.NotNeeded:
                _best = null;
                ResultTitle = "Обход не нужен";
                ResultText = "Discord и YouTube у вас открываются и без обхода.";
                ResultPrimaryText = "Понятно";
                ResultPrimaryCommand = CloseCommand;
                ResultSecondaryText = string.Empty;
                ResultSecondaryCommand = null;
                break;
            case PickOutcome.NothingWorks:
                _best = null;
                ResultTitle = "Ни один способ не сработал";
                ResultText = "Включите безопасный DNS в браузере и запустите проверку компьютера.";
                ResultPrimaryText = "Проверка компьютера";
                ResultPrimaryCommand = DiagnosticsCommand;
                ResultSecondaryText = "Подобрать заново";
                ResultSecondaryCommand = StartCommand;
                break;
            case PickOutcome.NoInternet:
                _best = null;
                ResultTitle = "Нет подключения к интернету";
                ResultText = "Проверьте подключение к интернету и попробуйте ещё раз.";
                ResultPrimaryText = "Повторить";
                ResultPrimaryCommand = StartCommand;
                ResultSecondaryText = "Назад";
                ResultSecondaryCommand = BackCommand;
                break;
            default:
                _best = null;
                ResultTitle = "Ни один способ не сработал";
                ResultText = "Включите безопасный DNS в браузере и запустите проверку компьютера.";
                ResultPrimaryText = "Проверка компьютера";
                ResultPrimaryCommand = DiagnosticsCommand;
                ResultSecondaryText = "Подобрать заново";
                ResultSecondaryCommand = StartCommand;
                break;
        }
        SetState(PickPageState.Result);
    }

    private void SetState(PickPageState state)
    {
        _state = state;
        OnPropertyChanged(nameof(IsFirst));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsResult));
        StartCommand.RaiseCanExecuteChanged();
        StandardCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        EnableCommand.RaiseCanExecuteChanged();
    }
}

using System.Collections.ObjectModel;
using Prosvet.Core;
using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public enum DiagnosticsOrigin { Main, Settings, Pick }

public sealed class DiagnosticItemViewModel : ObservableObject
{
    private readonly DiagnosticItem _item;
    private readonly Func<DiagnosticItemViewModel, Task> _onFixed;
    private bool _isFixing;
    private string _errorMessage = string.Empty;

    public DiagnosticItemViewModel(DiagnosticItem item, Func<DiagnosticItemViewModel, Task> onFixed)
    {
        _item = item;
        _onFixed = onFixed;
        FixCommand = new AsyncCommand(FixAsync, () => HasFix && !_isFixing);
    }

    public string Title => _item.Title;
    public string Message => _item.Message;
    public Severity Severity => _item.Severity;
    public string Glyph => _item.Severity switch
    {
        Severity.Ok => "\uE73E",
        Severity.Warning => "\uE7BA",
        _ => "\uE783",
    };
    public bool HasFix => _item.Fix is not null && !string.IsNullOrWhiteSpace(_item.FixTitle);
    public string FixButtonText => _isFixing ? "Исправляем…" : _item.FixTitle ?? "Исправить";
    public string ErrorMessage => _errorMessage;
    public bool HasError => _errorMessage.Length > 0;
    public AsyncCommand FixCommand { get; }

    private async Task FixAsync()
    {
        if (_item.Fix is null || _isFixing) return;
        _isFixing = true;
        _errorMessage = string.Empty;
        OnPropertyChanged(nameof(FixButtonText));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
        FixCommand.RaiseCanExecuteChanged();
        try
        {
            await _item.Fix();
            await _onFixed(this);
        }
        catch (Exception ex)
        {
            AppLog.Error("Diagnostics.Fix", ex);
            _errorMessage = ex is UserFacingException
                ? ex.Message
                : "Не удалось исправить. Попробуйте ещё раз.";
            OnPropertyChanged(nameof(ErrorMessage));
            OnPropertyChanged(nameof(HasError));
        }
        finally
        {
            _isFixing = false;
            OnPropertyChanged(nameof(FixButtonText));
            FixCommand.RaiseCanExecuteChanged();
        }
    }
}

public sealed class DiagnosticsPageViewModel : PageViewModel
{
    private readonly Services _services;
    private readonly ShellViewModel _shell;
    private bool _disposed;
    private bool _started;
    private bool _isLoading;
    private string _errorMessage = string.Empty;
    private CancellationTokenSource? _cts;

    public DiagnosticsPageViewModel(Services services, ShellViewModel shell, DiagnosticsOrigin origin)
    {
        _services = services;
        _shell = shell;
        Origin = origin;
        RunCommand = new AsyncCommand(RunAsync, () => !IsLoading,
            ex => _shell.ReportUnexpected(ex, "Проверка компьютера"));
        BackCommand = new RelayCommand(() => _shell.BackFromDiagnostics());
    }

    public DiagnosticsOrigin Origin { get; }
    public ObservableCollection<DiagnosticItemViewModel> Items { get; } = [];
    public bool IsLoading => _isLoading;
    public bool HasItems => Items.Count > 0;
    public bool IsEmpty => !_isLoading && !HasError && Items.Count == 0;
    public string ErrorMessage => _errorMessage;
    public bool HasError => _errorMessage.Length > 0;
    public AsyncCommand RunCommand { get; }
    public RelayCommand BackCommand { get; }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _ = RunInternalAsync();
    }

    public Task RunAsync() => RunInternalAsync();

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts?.Cancel();
        _cts?.Dispose();
    }

    private async Task RunInternalAsync()
    {
        if (_disposed || _isLoading) return;
        _isLoading = true;
        _errorMessage = string.Empty;
        Items.Clear();
        NotifyState();
        RunCommand.RaiseCanExecuteChanged();

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            var items = await _services.Diagnostics.RunAsync(token);
            if (_disposed || token.IsCancellationRequested) return;
            Items.Clear();
            foreach (var item in items)
                Items.Add(new DiagnosticItemViewModel(item, _ => RunInternalAsync()));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            AppLog.Error("Diagnostics.Run", ex);
            if (_disposed) return;
            _errorMessage = ex is UserFacingException
                ? ex.Message
                : "Не удалось проверить компьютер. Попробуйте ещё раз.";
        }
        finally
        {
            _isLoading = false;
            if (!_disposed)
            {
                NotifyState();
                RunCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
    }
}

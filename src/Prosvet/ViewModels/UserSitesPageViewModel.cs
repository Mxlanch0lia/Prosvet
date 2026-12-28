using Prosvet.Core;
using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public sealed class UserSitesPageViewModel : PageViewModel
{
    private readonly Services _services;
    private readonly ShellViewModel _shell;
    private string _text;
    private string _errorMessage = string.Empty;
    private string _savedMessage = string.Empty;

    public UserSitesPageViewModel(Services services, ShellViewModel shell)
    {
        _services = services;
        _shell = shell;
        _text = string.Join(Environment.NewLine, services.UserSites.Load());
        SaveCommand = new AsyncCommand(SaveAsync, () => true,
            ex => _shell.ReportUnexpected(ex, "Сохранение сайтов"));
        BackCommand = new RelayCommand(() => _shell.OpenSettings());
    }

    public string Text
    {
        get => _text;
        set
        {
            if (!SetProperty(ref _text, value)) return;
            if (_savedMessage.Length > 0)
            {
                _savedMessage = string.Empty;
                OnPropertyChanged(nameof(SavedMessage));
                OnPropertyChanged(nameof(HasSavedMessage));
            }
            if (_errorMessage.Length > 0)
            {
                _errorMessage = string.Empty;
                OnPropertyChanged(nameof(ErrorMessage));
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public string ErrorMessage => _errorMessage;
    public bool HasError => _errorMessage.Length > 0;
    public string SavedMessage => _savedMessage;
    public bool HasSavedMessage => _savedMessage.Length > 0;

    public AsyncCommand SaveCommand { get; }
    public RelayCommand BackCommand { get; }

    private async Task SaveAsync()
    {
        SetError(string.Empty);
        _savedMessage = string.Empty;
        OnPropertyChanged(nameof(SavedMessage));
        OnPropertyChanged(nameof(HasSavedMessage));

        var lines = _text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
        try
        {
            _services.UserSites.Save(lines);
        }
        catch (UserFacingException ex)
        {
            SetError(ex.Message);
            return;
        }
        catch (Exception ex)
        {
            AppLog.Error("UserSites.Save", ex);
            SetError("Не удалось сохранить сайты. Попробуйте ещё раз.");
            return;
        }

        _text = string.Join(Environment.NewLine, _services.UserSites.Load());
        OnPropertyChanged(nameof(Text));
        _savedMessage = "Сохранено";
        OnPropertyChanged(nameof(SavedMessage));
        OnPropertyChanged(nameof(HasSavedMessage));

        try
        {
            await _services.Bypass.RestartIfOnAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Bypass.RestartIfOn", ex);
            SetError(ex is UserFacingException
                ? ex.Message
                : "Сайты сохранены, но обход не удалось перезапустить. Попробуйте ещё раз.");
        }
    }

    private void SetError(string message)
    {
        _errorMessage = message;
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
    }
}

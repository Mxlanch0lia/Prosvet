using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Prosvet.Infrastructure;
using Prosvet.ViewModels;

namespace Prosvet;

public partial class MainWindow : Window
{
    private ShellViewModel? _shell;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public void ApplyTheme(bool dark)
    {
        if (new WindowInteropHelper(this).Handle != IntPtr.Zero)
            NativeWindow.ApplyTheme(this, dark);
    }

    protected override void OnClosed(EventArgs e)
    {
        Detach();
        base.OnClosed(e);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Detach();
        _shell = DataContext as ShellViewModel;
        if (_shell is null) return;
        _shell.Main.PropertyChanged += OnMainPropertyChanged;
        _shell.PropertyChanged += OnShellPropertyChanged;
    }

    private void Detach()
    {
        if (_shell is null) return;
        _shell.Main.PropertyChanged -= OnMainPropertyChanged;
        _shell.PropertyChanged -= OnShellPropertyChanged;
        _shell = null;
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainPageViewModel.HasConflicts) && _shell?.Main.HasConflicts == true)
            FocusConflictPanel();
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.HasOldSetup) && _shell?.HasOldSetup == true)
            FocusOldSetupPanel();
        else if (e.PropertyName == nameof(ShellViewModel.IsExitConfirmOpen) && _shell?.IsExitConfirmOpen == true)
            FocusExitConfirmPanel();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) return;
        if (_shell?.IsExitConfirmOpen == true) FocusExitConfirmPanel();
        else if (_shell?.Main.HasConflicts == true) FocusConflictPanel();
        else if (_shell?.HasOldSetup == true) FocusOldSetupPanel();
    }

    private void FocusExitConfirmPanel()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_shell?.IsExitConfirmOpen != true) return;
            ExitConfirmButton.Focus();
        });
    }

    private void FocusConflictPanel()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_shell?.Main.HasConflicts != true) return;
            if (ConflictConfirmButton.IsEnabled) ConflictConfirmButton.Focus();
            else ConflictCancelButton.Focus();
        });
    }

    private void FocusOldSetupPanel()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_shell?.HasOldSetup != true) return;
            OldSetupImportButton.Focus();
        });
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (_shell?.IsExitConfirmOpen == true)
        {
            if (_shell.CancelExitCommand.CanExecute(null)) _shell.CancelExitCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (_shell?.Main.HasConflicts != true) return;
        if (!_shell.Main.CancelConflictsCommand.CanExecute(null)) return;
        _shell.Main.CancelConflictsCommand.Execute(null);
        e.Handled = true;
    }
}

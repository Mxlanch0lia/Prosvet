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
        if (_shell is not null) _shell.Main.PropertyChanged += OnMainPropertyChanged;
    }

    private void Detach()
    {
        if (_shell is null) return;
        _shell.Main.PropertyChanged -= OnMainPropertyChanged;
        _shell = null;
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainPageViewModel.HasConflicts) && _shell?.Main.HasConflicts == true)
            FocusConflictPanel();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _shell?.Main.HasConflicts == true) FocusConflictPanel();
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

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || _shell?.Main.HasConflicts != true) return;
        if (!_shell.Main.CancelConflictsCommand.CanExecute(null)) return;
        _shell.Main.CancelConflictsCommand.Execute(null);
        e.Handled = true;
    }
}

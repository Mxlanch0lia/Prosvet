using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using Prosvet.ViewModels;

namespace Prosvet.Views;

public partial class MainPage : UserControl
{
    // The left half leaves completely, so the text stands on clear sky; a bank stays on the right.
    private const double LeftTravel = 275;
    private const double RightTravel = 118;
    private MainPageViewModel? _viewModel;

    public MainPage()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => ApplyOpenness(animate: false);
        Unloaded += (_, _) => Detach();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Detach();
        _viewModel = DataContext as MainPageViewModel;
        if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ApplyOpenness(animate: false);
    }

    private void Detach()
    {
        if (_viewModel is null) return;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainPageViewModel.BandOpenness))
            ApplyOpenness(animate: true);
    }

    private void ApplyOpenness(bool animate)
    {
        var openness = _viewModel?.BandOpenness ?? 0;
        var left = -LeftTravel * openness;
        var right = RightTravel * openness;

        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            LeftShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            RightShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            LeftShift.X = left;
            RightShift.X = right;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(600);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        LeftShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(left, duration) { EasingFunction = easing });
        RightShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(right, duration) { EasingFunction = easing });
    }
}

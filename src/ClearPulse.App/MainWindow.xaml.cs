using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ClearPulse.App.Helpers;
using ClearPulse.App.ViewModels;

namespace ClearPulse.App;

public partial class MainWindow : Window
{
    // Drawn in a 10x10 coordinate space so both glyphs share the same optical size.
    private static readonly Geometry MaximizeGeometry = Geometry.Parse("M0.5,0.5 H9.5 V9.5 H0.5 Z");
    private static readonly Geometry RestoreGeometry = Geometry.Parse("M2.5,0.5 H9.5 V7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z");

    private readonly TranslateTransform _pageOffset = new(0, 0);

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);

        ContentHost.RenderTransform = _pageOffset;

        viewModel.PropertyChanged += OnShellPropertyChanged;
        StateChanged += (_, _) => UpdateMaximizeGlyph();
        UpdateMaximizeGlyph();
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.LanguageBadge))
            UpdateMaximizeGlyph();
        if (e.PropertyName == nameof(MainWindowViewModel.CurrentViewModel))
            AnimatePageIn();
    }

    /// <summary>Fades and lifts the active screen into place on every navigation.</summary>
    private void AnimatePageIn()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(135)) { EasingFunction = ease };
        var rise = new DoubleAnimation(4, 0, TimeSpan.FromMilliseconds(155)) { EasingFunction = ease };

        ContentHost.BeginAnimation(OpacityProperty, fade);
        _pageOffset.BeginAnimation(TranslateTransform.YProperty, rise);
    }

    private void UpdateMaximizeGlyph()
    {
        if (MaximizeGlyphPath is null) return;

        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyphPath.Data = maximized ? RestoreGeometry : MaximizeGeometry;

        var key = maximized ? "App.Window.Restore" : "App.Window.Maximize";
        BtnMaximizeWindow.ToolTip = LocBridge.Service is { } loc ? loc[key] : null;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

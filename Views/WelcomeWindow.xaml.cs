using System.Windows;
using System.Windows.Input;
using LiquidDock.Models;
using LiquidDock.Services;

namespace LiquidDock.Views;

/// <summary>First-run welcome dialog, shown once. Adaptive glass styling
/// matching the dock; sized to fit a 1280x800 logical screen with the
/// start button always visible.</summary>
public partial class WelcomeWindow : Window
{
    public WelcomeWindow(DockTheme theme = DockTheme.Auto)
    {
        InitializeComponent();
        var palette = GlassPalette.DialogFor(theme);
        Panel.Palette = palette;
        Resources["InkBrush"] = palette.Foreground;
        Resources["MutedInkBrush"] = palette.MutedForeground;
        CloseButton.Style = (Style)FindResource(
            palette.IsLight ? "GlassButtonLight" : "GlassButton");
        // No acrylic accent (whole-HWND rectangle would halo around the
        // rounded, margin-inset panel); the palette brush is the glass.
    }

    private void OnDragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void OnStartClick(object sender, RoutedEventArgs e) => Close();
}

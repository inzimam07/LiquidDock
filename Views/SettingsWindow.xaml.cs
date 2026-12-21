using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LiquidDock.Models;
using LiquidDock.Services;

namespace LiquidDock.Views;

/// <summary>
/// Settings UI. Every control writes through to <see cref="AppSettings"/>
/// and invokes the apply callback so the dock updates live. The dialog
/// itself follows the adaptive light/dark glass palette.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _apply;
    private bool _initializing = true;

    public SettingsWindow(AppSettings settings, Action apply)
    {
        InitializeComponent();
        _settings = settings;
        _apply = apply;
        ApplyPalette();
        LoadFromSettings();
        _initializing = false;
    }

    private void ApplyPalette()
    {
        var palette = GlassPalette.DialogFor(_settings.Theme);
        Panel.Palette = palette;
        Resources["InkBrush"] = palette.Foreground;
        Resources["MutedInkBrush"] = palette.MutedForeground;
        CloseButton.Style = (Style)FindResource(
            palette.IsLight ? "GlassButtonLight" : "GlassButton");
        // No acrylic accent (whole-HWND rectangle would halo around the
        // rounded, margin-inset panel); the palette brush is the glass.
    }

    private void LoadFromSettings()
    {
        IconSizeSlider.Value = _settings.IconSize;
        IconSizeValue.Text = $"{_settings.IconSize:0} px";
        BottomMarginSlider.Value = Math.Clamp(_settings.DockBottomMargin, 0, 80);
        BottomMarginValue.Text = $"{_settings.DockBottomMargin:0} px";
        MagnificationCheck.IsChecked = _settings.MagnificationEnabled;
        MagnificationSlider.Value = _settings.MagnificationStrength;
        MagnificationSlider.IsEnabled = _settings.MagnificationEnabled;
        HideFullscreenCheck.IsChecked = _settings.HideInFullscreen;
        AutoHideMaximizedCheck.IsChecked = _settings.AutoHideOverMaximized;
        ShowRunningCheck.IsChecked = _settings.ShowRunningApps;
        StartupCheck.IsChecked = _settings.StartWithWindows;
        BackdropCheck.IsChecked = _settings.BackdropBlurEnabled;
        ThemeCombo.SelectedIndex = _settings.Theme switch
        {
            DockTheme.Clear => 1,
            DockTheme.GlassLight => 2,
            DockTheme.GlassDark => 3,
            _ => 0, // Auto
        };
    }

    private void OnIconSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        IconSizeValue.Text = $"{e.NewValue:0} px";
        if (_initializing)
            return;
        _settings.IconSize = e.NewValue;
        _apply();
    }

    private void OnBottomMarginChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        BottomMarginValue.Text = $"{e.NewValue:0} px";
        if (_initializing)
            return;
        _settings.DockBottomMargin = e.NewValue;
        _apply();
    }

    private void OnMagnificationToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.MagnificationEnabled = MagnificationCheck.IsChecked == true;
        MagnificationSlider.IsEnabled = _settings.MagnificationEnabled;
        _apply();
    }

    private void OnMagnificationStrengthChanged(
        object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing)
            return;
        _settings.MagnificationStrength = e.NewValue;
        _apply();
    }

    private void OnHideFullscreenToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.HideInFullscreen = HideFullscreenCheck.IsChecked == true;
        _apply();
    }

    private void OnAutoHideMaximizedToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.AutoHideOverMaximized = AutoHideMaximizedCheck.IsChecked == true;
        _apply();
    }

    private void OnShowRunningToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.ShowRunningApps = ShowRunningCheck.IsChecked == true;
        _apply();
    }

    private void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.StartWithWindows = StartupCheck.IsChecked == true;
        _apply();
    }

    private void OnBackdropToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.BackdropBlurEnabled = BackdropCheck.IsChecked == true;
        _apply();
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.Theme = ThemeCombo.SelectedIndex switch
        {
            1 => DockTheme.Clear,
            2 => DockTheme.GlassLight,
            3 => DockTheme.GlassDark,
            _ => DockTheme.Auto,
        };
        ApplyPalette();
        _apply();
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        var pins = _settings.Pins;
        var seenWelcome = _settings.HasSeenWelcome;

        _settings.IconSize = 40;
        _settings.DockBottomMargin = 6;
        _settings.MagnificationEnabled = true;
        _settings.MagnificationStrength = 0.45;
        _settings.AutoHide = false;
        _settings.HideInFullscreen = true;
        _settings.AutoHideOverMaximized = true;
        _settings.ShowRunningApps = true;
        _settings.BackdropBlurEnabled = true;
        _settings.Theme = DockTheme.Auto;
        _settings.StyleVersion = AppSettings.CurrentStyleVersion;
        _settings.StartWithWindows = false;
        _settings.Pins = pins.Count > 0 ? pins : DefaultPins.Detect();
        _settings.HasSeenWelcome = seenWelcome;

        _initializing = true;
        LoadFromSettings();
        _initializing = false;
        ApplyPalette();
        _apply();
    }

    private void OnDragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}

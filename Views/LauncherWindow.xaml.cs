using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LiquidDock.Models;
using LiquidDock.Services;

namespace LiquidDock.Views;

/// <summary>
/// Glass app launcher: search + grid of installed apps from the Start Menu
/// Programs folders. Esc or clicking away closes it.
/// </summary>
public partial class LauncherWindow : Window
{
    private readonly DockTheme _theme;
    private readonly double _dockHeight;
    private List<InstalledApp> _apps = new();
    private bool _loaded;

    public LauncherWindow(DockTheme theme, double dockHeight)
    {
        InitializeComponent();
        _theme = theme;
        _dockHeight = dockHeight;

        var palette = GlassPalette.DialogFor(theme);
        Panel.Palette = palette;
        StatusText.Foreground = palette.MutedForeground;
        SearchBox.Foreground = palette.Foreground;
        SearchBox.CaretBrush = palette.Foreground;
        SearchBox.Background = palette.Tile;
        SearchBox.BorderBrush = palette.Border;
        StatusText.Text = "Loading apps…";

        // No acrylic accent: it applies to the whole HWND rectangle,
        // including the transparent margin and rounded corners, leaving
        // a frosted halo. The dialog palette brush carries the glass.
        SourceInitialized += (_, _) => NativeMethods.MakeToolWindow(this);
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        PositionAboveDock();
        SearchBox.Focus();

        // Enumeration + icon extraction off the UI thread; icons are frozen
        // in IconService so they can cross back safely.
        _apps = await Task.Run(StartMenuService.Enumerate);
        _loaded = true;
        RenderApps(SearchBox.Text);
    }

    private void PositionAboveDock()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Bottom - _dockHeight - Height - 4;
        if (Top < workArea.Top)
            Top = workArea.Top + 8;
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loaded)
            RenderApps(SearchBox.Text);
    }

    private void RenderApps(string filter)
    {
        AppsPanel.Children.Clear();
        var foreground = GlassPalette.DialogFor(_theme).Foreground;

        var matches = string.IsNullOrWhiteSpace(filter)
            ? _apps
            : _apps.Where(a => a.Name.Contains(filter.Trim(),
                StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var app in matches)
            AppsPanel.Children.Add(CreateAppTile(app, foreground));

        StatusText.Text = matches.Count == 1
            ? "1 app"
            : $"{matches.Count} apps";
    }

    private FrameworkElement CreateAppTile(InstalledApp app, Brush foreground)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical, Width = 88 };

        if (app.Icon is not null)
        {
            stack.Children.Add(new Image
            {
                Source = app.Icon,
                Width = 38,
                Height = 38,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
        else
        {
            stack.Children.Add(new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(9),
                Background = GlassPalette.DialogFor(_theme).Tile,
                BorderBrush = GlassPalette.DialogFor(_theme).Border,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = app.Name[..1].ToUpperInvariant(),
                    FontSize = 18,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = foreground,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }

        stack.Children.Add(new TextBlock
        {
            Text = app.Name,
            Foreground = foreground,
            FontSize = 11.5,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 30,
            Margin = new Thickness(2, 5, 2, 0),
        });

        var button = new Button
        {
            Style = (Style)FindResource(GlassPalette.DialogFor(_theme).IsLight ? "GlassButtonLight" : "GlassButton"),
            Content = stack,
            ToolTip = new ToolTip { Content = app.Name, Style = (Style)FindResource("GlassToolTip") },
            Padding = new Thickness(4, 8, 4, 8),
            Margin = new Thickness(2),
        };
        button.Click += (_, _) =>
        {
            WindowService.Launch(app.ShortcutPath);
            Close();
        };

        return button;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
        else if (e.Key == Key.Enter && AppsPanel.Children.Count > 0 &&
                 AppsPanel.Children[0] is Button first)
        {
            // Enter launches the top match.
            first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private void OnDeactivated(object? sender, EventArgs e) => Close();
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using LiquidDock.Models;
using LiquidDock.Services;
using Microsoft.Win32;

namespace LiquidDock.Views;

/// <summary>
/// The dock itself: a slim, borderless glass overlay anchored to the
/// bottom-centre of the primary work area. Visibility is a state machine
/// (v0.3, from real-user screenshot feedback):
///   Shown        — desktop / normal windows: dock visible.
///   SlidAway     — foreground app maximized (or Start/Search open):
///                  dock slides below the screen edge, reveals when the
///                  mouse touches the bottom edge under the dock.
///   FullyHidden  — fullscreen game/video/presentation: dock is gone
///                  entirely (no peek strip, no overlay).
/// It draws over Windows; it never modifies the shell or any setting.
/// </summary>
public partial class DockWindow : Window
{
    private enum DockVisibility { Shown, SlidAway, FullyHidden }

    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly List<DockItem> _items = new();
    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _runningTimer;
    private readonly DispatcherTimer _clockTimer;

    // Real backdrop blur + refraction (v0.5). The timer only computes
    // the pill's physical rect and queues work; capture/blur/warp run
    // on a background thread in BackdropService (single-flight, ~30fps
    // cap, frame-diff skip). _captureExcluded is false on Windows
    // older than 10 2004, where we never capture at all (the pill
    // would photograph itself) and clear glass is used.
    private readonly BackdropService _backdrop = new();
    private readonly DispatcherTimer _backdropTimer;
    private bool _captureExcluded;
    private bool _sessionLocked;

    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private LauncherWindow? _launcher;
    private SettingsWindow? _settingsWindow;
    private DockVisibility _visibility = DockVisibility.Shown;
    private bool _userHidden;
    private bool _allowClose;
    private DateTime? _hideDeadline;
    private List<RunningApp> _runningApps = new();
    private string _runningSignature = string.Empty;
    private double _effectiveIconSize = 40;
    private bool _lastIsLight = true;
    private DateTime _nextThemeCheckUtc = DateTime.MinValue;

    // Launch/show grace: the dock must not slide away in the first
    // seconds after it appears, or a launch over a maximized app looks
    // like it failed. Grace runs until the deadline, or until the mouse
    // has hovered the dock and then left, whichever is later. Fullscreen
    // hiding still applies immediately (see Tick).
    private DateTime _graceUntilUtc = DateTime.UtcNow.AddSeconds(12);
    private bool _graceHoverSeen;

    private sealed record DockItem
    {
        public required string Key { get; init; }
        public required string Name { get; init; }
        public PinnedApp? Pin { get; init; }
        public RunningApp? Running { get; set; }
        public required Button Root { get; init; }
        public required Ellipse RunningDot { get; init; }
        public required ScaleTransform Scale { get; init; }
        public required TranslateTransform Lift { get; init; }
        public required Border Lens { get; init; }
        public required ScaleTransform LensScale { get; init; }
        public required ToolTip Tip { get; init; }
        public bool IsMissing { get; init; }
    }

    // Single-icon pop (v0.4): ONLY the icon under the cursor pops.
    // Neighbours never scale and layout never moves — the pop is a pure
    // render transform (scale + lift) into the reserved headroom, with
    // a glass lens bubble behind the popped icon.
    private DockItem? _popped;
    private readonly ScaleTransform _launcherScale;
    private readonly TranslateTransform _launcherLift;
    private bool _popPressed;

    public DockWindow(SettingsService settingsService, AppSettings settings)
    {
        InitializeComponent();
        _launcherScale = new ScaleTransform(1, 1);
        _launcherLift = new TranslateTransform();
        LauncherGlyph.RenderTransform = new TransformGroup
        {
            Children = { _launcherScale, _launcherLift },
        };
        LauncherGlyph.RenderTransformOrigin = new Point(0.5, 1.0);
        LauncherButton.MouseEnter += (_, _) => AnimateLauncherGlyph(popped: true);
        LauncherButton.MouseLeave += (_, _) => AnimateLauncherGlyph(popped: false);
        _settingsService = settingsService;
        _settings = settings;
        _lastIsLight = GlassPalette.For(_settings.Theme).IsLight;

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _tickTimer.Tick += (_, _) => Tick();

        _runningTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _runningTimer.Tick += (_, _) => RefreshRunningApps();

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _clockTimer.Tick += (_, _) => UpdateClock();

        _backdropTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _backdropTimer.Tick += (_, _) => BackdropTick();

        // No acrylic accent on this window: the HWND is mostly transparent
        // margin (magnification headroom + shadow), and the accent applies
        // to the whole rectangle, which renders as a frosted halo/slab
        // around the pill. Instead (v0.5) the pill's backdrop is a real
        // captured/blurred/refracted image of what is behind it, clipped
        // to the capsule by LiquidGlassPanel. Capture exclusion keeps
        // the pill out of its own photograph.
        SourceInitialized += (_, _) =>
        {
            NativeMethods.MakeToolWindow(this);
            ApplyCaptureExclusion();
        };
        SizeChanged += (_, _) => PositionDock();
        Closing += OnClosing;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Closed += OnClosed;

        RefreshRunningApps(forceRebuild: true);
        ApplyTheme();
        UpdateClock();
        CreateTrayIcon();

        _tickTimer.Start();
        _runningTimer.Start();
        _clockTimer.Start();
        _backdropTimer.Start();
        Tick();
    }

    // ------------------------------------------------------------- dock items

    private void RefreshRunningApps(bool forceRebuild = false)
    {
        _runningApps = WindowService.EnumerateRunningApps();
        var signature = string.Join("|",
            _runningApps.Select(a => $"{a.Key}:{a.Name}:{(a.IsMinimized ? 1 : 0)}"));
        if (forceRebuild || signature != _runningSignature)
        {
            _runningSignature = signature;
            RebuildDock();
        }
        else
        {
            // Same set: refresh window handles (windows come and go
            // within an app) without rebuilding the visual tree.
            foreach (var item in _items)
            {
                var match = MatchRunning(item);
                if (match is not null)
                    item.Running = match;
            }
        }
    }

    private RunningApp? MatchRunning(DockItem item) =>
        _runningApps.FirstOrDefault(a =>
            a.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase));

    private RunningApp? MatchRunningForPin(PinnedApp pin)
    {
        var exe = IconService.ResolveExecutable(pin.TargetPath);
        var pinAumid = PinAumid(pin);
        return _runningApps.FirstOrDefault(a =>
            (pinAumid is not null && a.Aumid is not null &&
             a.Aumid.Equals(pinAumid, StringComparison.OrdinalIgnoreCase)) ||
            (exe is not null && a.ExePath is not null &&
             a.ExePath.Equals(exe, StringComparison.OrdinalIgnoreCase)) ||
            a.ProcessName.Equals(pin.EffectiveProcessName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// AUMID equivalence for pins whose launch target is a URI or an
    /// app-execution alias stub, so e.g. the Settings pin merges with
    /// the running SystemSettings app instead of duplicating it.
    /// </summary>
    private static string? PinAumid(PinnedApp pin)
    {
        if (pin.TargetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ||
            pin.EffectiveProcessName.Equals("SystemSettings", StringComparison.OrdinalIgnoreCase))
            return IconService.SettingsAumid;
        if (pin.EffectiveProcessName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase) ||
            pin.EffectiveProcessName.Equals("wt", StringComparison.OrdinalIgnoreCase))
            return IconService.TerminalAumid;
        if (pin.EffectiveProcessName.Equals("notepad", StringComparison.OrdinalIgnoreCase))
            return IconService.NotepadAumid;
        return null;
    }

    private void RebuildDock()
    {
        _popped = null;
        _popPressed = false;
        PinsPanel.Children.Clear();
        RunningPanel.Children.Clear();
        _items.Clear();

        var matchedRunningKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pinMatches = new List<(PinnedApp Pin, RunningApp? Running)>();
        foreach (var pin in _settings.Pins)
        {
            var running = MatchRunningForPin(pin);
            if (running is not null)
                matchedRunningKeys.Add(running.Key);
            pinMatches.Add((pin, running));
        }

        var unpinnedRunning = _settings.ShowRunningApps
            ? _runningApps.Where(a => !matchedRunningKeys.Contains(a.Key)).ToList()
            : new List<RunningApp>();

        _effectiveIconSize = ComputeEffectiveIconSize(
            pinMatches.Count + unpinnedRunning.Count);

        foreach (var (pin, running) in pinMatches)
            PinsPanel.Children.Add(CreatePinItem(pin, running));

        SeparatorRunning.Visibility = unpinnedRunning.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        foreach (var running in unpinnedRunning)
            RunningPanel.Children.Add(CreateRunningItem(running));

        ApplyTheme();
        PositionDock();
    }

    /// <summary>
    /// Responsive sizing: shrink icons (floor 24) so pins + running apps
    /// never exceed ~92% of the work-area width at any DPI/scaling.
    /// </summary>
    private double ComputeEffectiveIconSize(int itemCount)
    {
        var baseSize = Math.Clamp(_settings.IconSize, 28, 64);
        if (itemCount <= 0)
            return baseSize;

        var workArea = SystemParameters.WorkArea;
        const double fixedWidth = 150; // launcher, separators, clock, padding, margins
        var available = workArea.Width * 0.92 - fixedWidth;
        var perItem = baseSize + 10; // icon + button padding
        if (itemCount * perItem <= available)
            return baseSize;
        return Math.Max(24, available / itemCount - 10);
    }

    private FrameworkElement CreatePinItem(PinnedApp pin, RunningApp? running)
    {
        var exe = IconService.ResolveExecutable(pin.TargetPath);
        var isUri = pin.TargetPath.Contains(':') &&
                    !System.IO.Path.IsPathFullyQualified(pin.TargetPath);
        var isMissing = !isUri && exe is null;

        var item = CreateItem(
            key: exe ?? pin.TargetPath,
            name: pin.Name,
            icon: IconService.GetIcon(pin.TargetPath) ??
                  (running is not null
                      ? IconService.GetIconForRunningApp(
                            running.Aumid, running.Window, running.ExePath, running.Name)
                      : null),
            isRunning: running is not null,
            isMissing: isMissing);
        item = item with { Pin = pin, Running = running };
        _items.Add(item);

        item.Root.Click += (_, _) =>
        {
            if (item.Running is not null)
                WindowService.FocusWindow(item.Running.Window);
            else if (!isMissing)
                WindowService.OpenOrFocus(pin);
        };
        item.Root.ContextMenu = BuildPinContextMenu(pin, item, isMissing);
        return item.Root;
    }

    private FrameworkElement CreateRunningItem(RunningApp running)
    {
        var item = CreateItem(
            key: running.Key,
            name: running.Name,
            // Taskbar-identity icon chain (AUMID → window icon → exe →
            // shortcut), generic defaults rejected. This is what gives
            // Muse/WhatsApp/Store apps their real icons.
            icon: IconService.GetIconForRunningApp(
                running.Aumid, running.Window, running.ExePath, running.Name),
            isRunning: true,
            isMissing: false);
        item = item with { Running = running };
        _items.Add(item);

        item.Root.Click += (_, _) =>
        {
            if (item.Running is not null)
                WindowService.FocusWindow(item.Running.Window);
        };
        item.Root.ContextMenu = BuildRunningContextMenu(running, item);
        return item.Root;
    }

    private DockItem CreateItem(
        string key, string name, ImageSource? icon, bool isRunning, bool isMissing)
    {
        var size = _effectiveIconSize;
        var palette = GlassPalette.For(_settings.Theme);

        FrameworkElement iconVisual;
        if (!isMissing && icon is not null)
        {
            iconVisual = new Image
            {
                Source = icon,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                // Crisp downscale of the 256px shell icon.
                SnapsToDevicePixels = true,
            };
            RenderOptions.SetBitmapScalingMode(iconVisual, BitmapScalingMode.HighQuality);
        }
        else
        {
            // Last-resort tile (app with no extractable non-generic
            // icon): glass tile in a colour derived from the app name,
            // so different apps are visually distinct — never identical
            // generic blue windows.
            iconVisual = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size * 0.24),
                Background = TileBrushFor(name),
                BorderBrush = palette.Border,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = string.IsNullOrEmpty(name) ? "?" : name[..1].ToUpperInvariant(),
                    FontSize = size * 0.42,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        if (isMissing)
            iconVisual.Opacity = 0.4;

        // Pop transforms: scale about the icon's bottom edge + lift, so
        // the icon rises out of the pill into the reserved headroom.
        // Render transforms only — layout (and neighbours) never move.
        var scale = new ScaleTransform(1, 1);
        var lift = new TranslateTransform();
        iconVisual.RenderTransform = new TransformGroup
        {
            Children = { scale, lift },
        };
        iconVisual.RenderTransformOrigin = new Point(0.5, 1.0);
        iconVisual.HorizontalAlignment = HorizontalAlignment.Center;
        iconVisual.VerticalAlignment = VerticalAlignment.Top;

        var dot = new Ellipse
        {
            Width = 4,
            Height = 4,
            Opacity = 0.95,
            Fill = palette.Foreground,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = isRunning ? Visibility.Visible : Visibility.Hidden,
        };

        // Droplet lens bubble behind the popped icon: clear glass disc
        // with specular rim, larger than the cell (overflows the fixed
        // cell grid without affecting layout), invisible until pop.
        var lensScale = new ScaleTransform(0.8, 0.8);
        var lens = new Border
        {
            Width = size * 1.34,
            Height = size * 1.34,
            CornerRadius = new CornerRadius(size * 0.67),
            Background = palette.LensFill,
            BorderBrush = palette.LensRim,
            BorderThickness = new Thickness(1.2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -size * 0.17, 0, 0),
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransform = lensScale,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };

        // Fixed cell: icon area + running-dot row. The whole cell is
        // the hit area (button padding included), so the pop triggers
        // anywhere in the icon's area, not just on icon pixels. The
        // dot is anchored to the cell bottom and never scales.
        var cell = new Grid
        {
            Width = size + 10,
            Height = size + 10,
        };
        cell.Children.Add(lens);
        cell.Children.Add(iconVisual);
        cell.Children.Add(dot);

        var tooltip = new ToolTip
        {
            Content = isMissing ? $"{name} (not found)" : name,
            Style = (Style)FindResource(palette.IsLight ? "GlassToolTipLight" : "GlassToolTip"),
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
            // Sit above the popped icon, clear of its lifted top edge.
            VerticalOffset = -(size * 0.55),
        };

        var button = new Button
        {
            Style = (Style)FindResource(palette.IsLight ? "GlassButtonLight" : "GlassButton"),
            Content = cell,
            ToolTip = tooltip,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var item = new DockItem
        {
            Key = key,
            Name = name,
            Root = button,
            RunningDot = dot,
            Scale = scale,
            Lift = lift,
            Lens = lens,
            LensScale = lensScale,
            Tip = tooltip,
            IsMissing = isMissing,
        };

        // Press feedback: popped icon compresses slightly while held.
        button.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (ReferenceEquals(_popped, item))
            {
                _popPressed = true;
                AnimatePop(item, pressed: true);
            }
        };
        button.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (_popPressed && ReferenceEquals(_popped, item))
            {
                _popPressed = false;
                AnimatePop(item, pressed: false);
            }
        };

        return item;
    }

    /// <summary>Stable per-app tile colour (name hash → hue).</summary>
    private static Brush TileBrushFor(string name)
    {
        var hash = 0;
        foreach (var ch in name.ToUpperInvariant())
            hash = unchecked(hash * 31 + ch);
        var hue = (hash & 0x7fffffff) % 360;
        var (r, g, b) = HslToRgb(hue, 0.55, 0.42);
        var brush = new LinearGradientBrush(
            Color.FromArgb(0xE6, r, g, b),
            Color.FromArgb(0xCC, (byte)(r * 0.72), (byte)(g * 0.72), (byte)(b * 0.72)),
            new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static (byte R, byte G, byte B) HslToRgb(double h, double s, double l)
    {
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return ((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    private ContextMenu BuildPinContextMenu(PinnedApp pin, DockItem item, bool isMissing)
    {
        var menu = new ContextMenu();

        var open = new MenuItem { Header = item.Running is not null ? "Focus" : "Open" };
        open.Click += (_, _) =>
        {
            if (item.Running is not null)
                WindowService.FocusWindow(item.Running.Window);
            else if (!isMissing)
                WindowService.OpenOrFocus(pin);
        };
        menu.Items.Add(open);

        var exe = IconService.ResolveExecutable(pin.TargetPath);
        if (exe is not null)
        {
            var location = new MenuItem { Header = "Open file location" };
            location.Click += (_, _) =>
                WindowService.Launch("explorer.exe", $"/select,\"{exe}\"");
            menu.Items.Add(location);
        }

        menu.Items.Add(new Separator());

        var remove = new MenuItem
        {
            Header = isMissing ? "Remove (app not found)" : "Remove from dock",
        };
        remove.Click += (_, _) =>
        {
            _settings.Pins.Remove(pin);
            _settingsService.Save(_settings);
            RebuildDock();
        };
        menu.Items.Add(remove);
        return menu;
    }

    private ContextMenu BuildRunningContextMenu(RunningApp running, DockItem item)
    {
        var menu = new ContextMenu();

        var focus = new MenuItem { Header = "Focus" };
        focus.Click += (_, _) =>
        {
            if (item.Running is not null)
                WindowService.FocusWindow(item.Running.Window);
        };
        menu.Items.Add(focus);

        if (running.ExePath is not null)
        {
            var pinItem = new MenuItem { Header = "Pin to dock" };
            pinItem.Click += (_, _) =>
            {
                if (!_settings.Pins.Any(p =>
                        (IconService.ResolveExecutable(p.TargetPath) ?? p.TargetPath)
                        .Equals(running.ExePath, StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.Pins.Add(new PinnedApp
                    {
                        Name = running.Name,
                        TargetPath = running.ExePath,
                        ProcessName = running.ProcessName,
                    });
                    _settingsService.Save(_settings);
                    RebuildDock();
                }
            };
            menu.Items.Add(pinItem);
        }

        menu.Items.Add(new Separator());

        var close = new MenuItem { Header = "Close window" };
        close.Click += (_, _) =>
        {
            if (item.Running is not null)
                WindowService.CloseWindow(item.Running.Window);
        };
        menu.Items.Add(close);
        return menu;
    }

    // -------------------------------------------------------- single-icon pop

    /// <summary>Pop scale from the strength setting (default 1.45x).</summary>
    private double PopScale =>
        1 + Math.Clamp(_settings.MagnificationStrength, 0.1, 0.65);

    private void OnDockMouseMove(object sender, MouseEventArgs e)
    {
        if (!_settings.MagnificationEnabled || _visibility != DockVisibility.Shown)
        {
            ResetMagnification();
            return;
        }

        var mouse = e.GetPosition(this);

        // Core hit test: the full cell of each icon (button bounds,
        // padding included) — anywhere in the icon's area pops it.
        DockItem? core = null;
        foreach (var item in _items)
        {
            if (CellBounds(item).Contains(mouse))
            {
                core = item;
                break;
            }
        }

        if (core is not null)
        {
            if (!ReferenceEquals(core, _popped))
                SetPopped(core);
            return;
        }

        // Hysteresis: while an icon is popped it grows beyond its cell
        // into the headroom; keep it popped until the cursor leaves the
        // cell expanded slightly (more above, where the icon now is),
        // so hovering the enlarged icon never flickers. Entering
        // another icon's core cell above still hands off immediately.
        if (_popped is not null)
        {
            var bounds = CellBounds(_popped);
            var expanded = new Rect(
                bounds.X - 5, bounds.Y - _effectiveIconSize * 0.75,
                bounds.Width + 10, bounds.Height + _effectiveIconSize * 0.75 + 4);
            if (expanded.Contains(mouse))
                return;
            SetPopped(null);
        }
    }

    private Rect CellBounds(DockItem item)
    {
        var topLeft = item.Root.TranslatePoint(new Point(0, 0), this);
        return new Rect(topLeft, new Size(item.Root.ActualWidth, item.Root.ActualHeight));
    }

    private void SetPopped(DockItem? item)
    {
        if (ReferenceEquals(item, _popped))
            return;
        var previous = _popped;
        _popped = item;
        _popPressed = false;
        if (previous is not null)
        {
            System.Windows.Controls.Panel.SetZIndex(previous.Root, 0);
            AnimateUnpop(previous);
        }
        if (item is not null)
        {
            // Popped icon + lens render above neighbours and pill edge.
            System.Windows.Controls.Panel.SetZIndex(item.Root, 10);
            AnimatePop(item, pressed: false);
        }
    }

    /// <summary>
    /// Spring-like pop: BackEase overshoot, ~200ms, icon scales to
    /// ~1.45x and lifts above the pill; lens bubble fades/scales in
    /// behind it. Only this icon moves — neighbours stay exactly 1.0.
    /// </summary>
    private void AnimatePop(DockItem item, bool pressed)
    {
        var target = PopScale * (pressed ? 0.92 : 1.0);
        var liftTarget = -_effectiveIconSize * (pressed ? 0.17 : 0.22);
        var duration = TimeSpan.FromMilliseconds(pressed ? 90 : 205);
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.38 };

        item.Scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(target, duration) { EasingFunction = ease });
        item.Scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(target, duration) { EasingFunction = ease });
        item.Lift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(liftTarget, duration) { EasingFunction = ease });
        item.Lens.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(160))
                { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        item.LensScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, duration) { EasingFunction = ease });
        item.LensScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1, duration) { EasingFunction = ease });
    }

    private void AnimateUnpop(DockItem item)
    {
        var duration = TimeSpan.FromMilliseconds(165);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        item.Scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, duration) { EasingFunction = ease });
        item.Scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1, duration) { EasingFunction = ease });
        item.Lift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, duration) { EasingFunction = ease });
        item.Lens.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        item.LensScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.8, duration) { EasingFunction = ease });
        item.LensScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.8, duration) { EasingFunction = ease });
    }

    private void AnimateLauncherGlyph(bool popped)
    {
        if (!_settings.MagnificationEnabled)
            popped = false;
        var duration = TimeSpan.FromMilliseconds(popped ? 205 : 165);
        IEasingFunction ease = popped
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.38 }
            : new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var target = popped ? 1.35 : 1.0;
        _launcherScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(target, duration) { EasingFunction = ease });
        _launcherScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(target, duration) { EasingFunction = ease });
        _launcherLift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(popped ? -5 : 0, duration) { EasingFunction = ease });
    }

    private void OnDockMouseLeave(object sender, MouseEventArgs e) => ResetMagnification();

    /// <summary>Settle any popped icon (mouse left, dock hiding, pop off).</summary>
    private void ResetMagnification() => SetPopped(null);

    // ------------------------------------------------------------------ drag

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasPinnableFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        var changed = false;
        foreach (var file in files)
        {
            var ext = System.IO.Path.GetExtension(file);
            if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                continue;

            var key = IconService.ResolveExecutable(file) ?? file;
            if (_settings.Pins.Any(p =>
                    (IconService.ResolveExecutable(p.TargetPath) ?? p.TargetPath)
                    .Equals(key, StringComparison.OrdinalIgnoreCase)))
                continue;

            _settings.Pins.Add(new PinnedApp
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(file),
                TargetPath = file,
            });
            changed = true;
        }

        if (changed)
        {
            _settingsService.Save(_settings);
            RebuildDock();
        }
    }

    private static bool HasPinnableFiles(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return false;
        return files.Any(f =>
        {
            var ext = System.IO.Path.GetExtension(f);
            return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
        });
    }

    // ----------------------------------------------------------------- clock

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm");
        ClockHalo.Text = ClockText.Text;
        ClockHalo2.Text = ClockText.Text;
        ClockText.ToolTip = new ToolTip
        {
            Content = now.ToString("dddd, d MMMM yyyy"),
            Style = (Style)FindResource(
                GlassPalette.For(_settings.Theme).IsLight
                    ? "GlassToolTipLight" : "GlassToolTip"),
        };
    }

    // -------------------------------------------------------------- launcher

    private void OnLauncherClick(object sender, RoutedEventArgs e)
    {
        if (_launcher is { IsVisible: true })
        {
            _launcher.Close();
            return;
        }

        _launcher = new LauncherWindow(_settings.Theme, ActualHeight);
        _launcher.Closed += (_, _) => _launcher = null;
        _launcher.Show();
        _launcher.Activate();
    }

    // --------------------------------------------------------------- settings

    public void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, ApplySettings);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>Called by the settings window whenever a value changes.</summary>
    private void ApplySettings()
    {
        _settingsService.Save(_settings);
        StartupService.SetEnabled(_settings.StartWithWindows);
        // Backdrop toggle / theme change: re-apply capture exclusion
        // and clear any failure fallback so it takes effect live.
        _backdrop.Reset();
        ApplyCaptureExclusion();
        _hideDeadline = null;
        RebuildDock();
        ApplyTheme();
        Tick();
    }

    private void ApplyTheme()
    {
        var palette = GlassPalette.For(_settings.Theme);
        _lastIsLight = palette.IsLight;
        Panel.Palette = palette;
        Separator1.Background = palette.Separator;
        SeparatorRunning.Background = palette.Separator;
        Separator2.Background = palette.Separator;
        ClockText.Foreground = palette.Foreground;
        ClockHalo.Foreground = palette.Halo;
        ClockHalo2.Foreground = palette.Halo;

        var buttonStyle = (Style)FindResource(
            palette.IsLight ? "GlassButtonLight" : "GlassButton");
        LauncherButton.Style = buttonStyle;
        LauncherButton.ToolTip = new ToolTip
        {
            Content = "All apps",
            Style = (Style)FindResource(
                palette.IsLight ? "GlassToolTipLight" : "GlassToolTip"),
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
            VerticalOffset = -14,
        };
        var tipStyle = (Style)FindResource(
            palette.IsLight ? "GlassToolTipLight" : "GlassToolTip");
        foreach (var item in _items)
        {
            item.Root.Style = buttonStyle;
            item.RunningDot.Fill = palette.Foreground;
            item.Lens.Background = palette.LensFill;
            item.Lens.BorderBrush = palette.LensRim;
            item.Tip.Style = tipStyle;
        }
    }

    // ------------------------------------------------- real backdrop (v0.5)

    /// <summary>
    /// Exclude/include this window in screen capture to match the
    /// backdrop setting. Exclusion is what makes self-capture safe;
    /// it also hides the dock from screenshots, which is why turning
    /// the backdrop off restores normal capture visibility.
    /// </summary>
    private void ApplyCaptureExclusion()
    {
        if (_settings.BackdropBlurEnabled)
        {
            _captureExcluded = NativeMethods.ExcludeFromCapture(this);
            if (!_captureExcluded)
                Panel.Backdrop = null; // older Windows: clear glass
        }
        else
        {
            _captureExcluded = false;
            NativeMethods.IncludeInCapture(this);
            Panel.Backdrop = null;
        }
    }

    private void BackdropTick()
    {
        // Pause whenever the pill is not on screen: user-hidden,
        // fullscreen-hidden, slid away and settled, session locked.
        // During slide animations Top is between resting spots and we
        // keep updating from the actual position, so the backdrop
        // tracks the pill instead of swimming with it.
        if (!_settings.BackdropBlurEnabled || !_captureExcluded ||
            _sessionLocked || _userHidden || !IsVisible ||
            _visibility == DockVisibility.FullyHidden ||
            Panel.ActualWidth <= 0 || Panel.ActualHeight <= 0)
            return;
        if (_visibility == DockVisibility.SlidAway &&
            Math.Abs(Top - HiddenTop()) < 1)
            return;

        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
            return;
        var toDevice = source.CompositionTarget.TransformToDevice;
        var panelOffset = Panel.TranslatePoint(new Point(0, 0), this);
        var topLeft = toDevice.Transform(
            new Point(Left + panelOffset.X, Top + panelOffset.Y));
        var bottomRight = toDevice.Transform(new Point(
            Left + panelOffset.X + Panel.ActualWidth,
            Top + panelOffset.Y + Panel.ActualHeight));

        // _lastIsLight is maintained by ApplyTheme/theme polling; do
        // not re-read the registry 30x/second here.
        var request = new BackdropRequest(
            PillX: (int)Math.Round(topLeft.X),
            PillY: (int)Math.Round(topLeft.Y),
            PillWidth: Math.Max(1, (int)Math.Round(bottomRight.X - topLeft.X)),
            PillHeight: Math.Max(1, (int)Math.Round(bottomRight.Y - topLeft.Y)),
            CornerRadiusPhysical: Panel.CornerRadius.TopLeft * toDevice.M11,
            IsLight: _lastIsLight,
            IsClearTheme: _settings.Theme == DockTheme.Clear);

        _backdrop.TryQueue(request, frame =>
            Dispatcher.BeginInvoke(() =>
            {
                // Adaptive rate: slow processing (weak GPU/CPU, huge
                // pill) backs the refresh off instead of burning CPU.
                _backdropTimer.Interval = TimeSpan.FromMilliseconds(
                    frame.ProcessMilliseconds > 22 ? 100 :
                    frame.ProcessMilliseconds > 12 ? 50 : 33);
                if (_settings.BackdropBlurEnabled && _captureExcluded)
                    Panel.Backdrop = frame.Image; // null = clear fallback
            }));
    }

    // ------------------------------------------------------------ positioning

    private double ShownTop()
    {
        var workArea = SystemParameters.WorkArea;
        var bottomLimit = workArea.Bottom;

        // Floating (Windhawk-style) or auto-hide-revealed taskbars do
        // not shrink the work area, so anchoring to the work area alone
        // puts the dock ON TOP of the taskbar (user screenshot v0.3.1:
        // dock covering taskbar icons/tray). Respect the real taskbar
        // rect: when a visible taskbar occupies the bottom strip, the
        // pill sits above it with a clear margin. A normal docked
        // taskbar already bounds the work area, so this is a no-op
        // there; an auto-hidden taskbar (only a sliver visible) is
        // ignored until it reveals, and Tick repositions then.
        var taskbar = NativeMethods.GetTaskbarRect();
        if (taskbar is { } rect)
        {
            var transform = PresentationSource.FromVisual(this)
                ?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var topLogical = transform.Transform(new Point(rect.Left, rect.Top)).Y;
            var bottomLogical = transform.Transform(new Point(rect.Left, rect.Bottom)).Y;
            var screenBottom = SystemParameters.PrimaryScreenHeight;
            var visibleHeight = bottomLogical - topLogical;
            var atBottom = bottomLogical >= screenBottom - 4 &&
                           topLogical > screenBottom / 2;
            if (atBottom && visibleHeight >= 16)
                bottomLimit = Math.Min(bottomLimit, topLogical);
        }

        // Grid bottom margin is 10; DockBottomMargin is the user's
        // extra distance above the taskbar/work-area bottom.
        var margin = Math.Clamp(_settings.DockBottomMargin, 0, 120);
        return bottomLimit - ActualHeight + 10 - margin;
    }

    private double HiddenTop()
    {
        // Fully below the primary screen bottom (pill top margin is 34,
        // so this puts the pill itself off-screen with no peek strip).
        return SystemParameters.PrimaryScreenHeight - 24;
    }

    private void PositionDock()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
            return;

        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - ActualWidth) / 2;

        // TransitionTo animates Top with HoldEnd, and a held animation
        // overrides local-value sets — so clear it before setting Top,
        // or repositioning (display/size change) silently does nothing.
        // Snap to the current state's resting position in every state,
        // not just Shown, so a slid-away/hidden dock also tracks the
        // new display geometry.
        BeginAnimation(TopProperty, null);
        Top = _visibility == DockVisibility.Shown ? ShownTop() : HiddenTop();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            RebuildDock();
            PositionDock();
            Tick();
        });

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            // Windows light/dark may have flipped.
            if (GlassPalette.For(_settings.Theme).IsLight != _lastIsLight)
                ApplyTheme();
            PositionDock();
        });

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            // Pause backdrop capture while locked/disconnected; resume
            // (with a fresh frame) on unlock/connect.
            _sessionLocked = e.Reason is SessionSwitchReason.SessionLock
                or SessionSwitchReason.ConsoleDisconnect
                or SessionSwitchReason.RemoteDisconnect;
            if (!_sessionLocked)
                _backdrop.Reset();
            // Unlock / fast-user-switch: reposition and re-evaluate.
            PositionDock();
            RefreshRunningApps(forceRebuild: true);
            Tick();
        });

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (e.Mode == PowerModes.Resume)
            {
                PositionDock();
                Tick();
            }
        });

    // ------------------------------------------------------ visibility machine

    private void Tick()
    {
        // Poll fast while slid away so the bottom-edge reveal feels
        // instant; poll slowly otherwise. Adjusted here (only on change)
        // so the rate always matches the current state.
        var desiredInterval = !_userHidden && _visibility == DockVisibility.SlidAway
            ? TimeSpan.FromMilliseconds(120)
            : TimeSpan.FromMilliseconds(500);
        if (_tickTimer.Interval != desiredInterval)
            _tickTimer.Interval = desiredInterval;

        // Follow Windows light/dark flips even without a preference event.
        if (DateTime.UtcNow >= _nextThemeCheckUtc)
        {
            _nextThemeCheckUtc = DateTime.UtcNow.AddSeconds(2);
            if (GlassPalette.For(_settings.Theme).IsLight != _lastIsLight)
                ApplyTheme();
        }

        if (_userHidden)
            return;

        // Follow the taskbar revealing/hiding (auto-hide or floating):
        // if the resting position moved, glide to the new one so the
        // dock never ends up covering the taskbar.
        if (_visibility == DockVisibility.Shown && IsVisible &&
            Math.Abs(Top - ShownTop()) > 2)
        {
            BeginAnimation(TopProperty,
                new DoubleAnimation(ShownTop(), TimeSpan.FromMilliseconds(240))
                    { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }

        // Our own launcher/settings open: stay visible.
        if (_launcher is { IsVisible: true } || _settingsWindow is { IsVisible: true })
        {
            _hideDeadline = null;
            TransitionTo(DockVisibility.Shown);
            return;
        }

        var foreground = WindowService.GetForegroundState();
        if (foreground.IsOwnWindow)
        {
            _hideDeadline = null;
            TransitionTo(DockVisibility.Shown);
            return;
        }

        // Fullscreen game/video/presentation: gone completely, instantly.
        if (_settings.HideInFullscreen && foreground.IsFullscreen)
        {
            _hideDeadline = null;
            TransitionTo(DockVisibility.FullyHidden);
            return;
        }

        var mouse = MousePositionLogical();
        var overDock = _visibility == DockVisibility.Shown && IsMouseOverDock(mouse);
        var atRevealEdge = IsMouseAtRevealEdge(mouse);

        // Launch/show grace (see field comment): stay shown over a
        // maximized app for the first seconds after appearing, extended
        // while a hover that began during grace is still in progress.
        // Fullscreen was handled above and still hides immediately;
        // Start/Search still slides away so the dock never covers them.
        if (overDock && DateTime.UtcNow < _graceUntilUtc)
            _graceHoverSeen = true;
        var inGrace = DateTime.UtcNow < _graceUntilUtc ||
                      (_graceHoverSeen && overDock);
        if (inGrace && !foreground.IsStartOrSearch)
        {
            _hideDeadline = null;
            TransitionTo(DockVisibility.Shown);
            return;
        }

        var shouldSlideAway =
            foreground.IsStartOrSearch ||
            (_settings.AutoHideOverMaximized && foreground.IsMaximized) ||
            _settings.AutoHide; // legacy always-auto-hide

        if (!shouldSlideAway || overDock || atRevealEdge)
        {
            _hideDeadline = null;
            TransitionTo(DockVisibility.Shown);
            return;
        }

        // Hysteresis: only slide away after the condition holds and the
        // mouse stays away for a beat, so alt-tabbing doesn't flap.
        _hideDeadline ??= DateTime.UtcNow.AddMilliseconds(
            foreground.IsStartOrSearch ? 0 : 700);
        if (DateTime.UtcNow >= _hideDeadline.Value)
            TransitionTo(DockVisibility.SlidAway);
    }

    private Point MousePositionLogical()
    {
        if (!NativeMethods.GetCursorPos(out var cursor))
            return new Point(-1, -1);
        var source = PresentationSource.FromVisual(this);
        var transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return transform.Transform(new Point(cursor.X, cursor.Y));
    }

    private bool IsMouseOverDock(Point mouse) =>
        mouse.X >= Left && mouse.X <= Left + ActualWidth &&
        mouse.Y >= Top && mouse.Y <= SystemParameters.PrimaryScreenHeight;

    private bool IsMouseAtRevealEdge(Point mouse)
    {
        // Bottom 14 logical px of the screen, horizontally within the
        // dock's span plus 60px slack each side. (The original 3px strip
        // was effectively undiscoverable.) Works whether the taskbar is
        // shown (mouse over the taskbar's bottom band) or auto-hidden
        // (mouse at the true edge).
        return mouse.Y >= SystemParameters.PrimaryScreenHeight - 14 &&
               mouse.X >= Left - 60 && mouse.X <= Left + ActualWidth + 60;
    }

    private void TransitionTo(DockVisibility target)
    {
        if (_visibility == target && (target != DockVisibility.Shown || IsVisible))
            return;
        _visibility = target;

        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        switch (target)
        {
            case DockVisibility.Shown:
                Visibility = Visibility.Visible;
                BeginAnimation(TopProperty,
                    new DoubleAnimation(ShownTop(), TimeSpan.FromMilliseconds(240))
                        { EasingFunction = easing });
                BeginAnimation(OpacityProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(180))
                        { EasingFunction = easing });
                break;

            case DockVisibility.SlidAway:
                ResetMagnification();
                BeginAnimation(TopProperty,
                    new DoubleAnimation(HiddenTop(), TimeSpan.FromMilliseconds(240))
                        { EasingFunction = easing });
                BeginAnimation(OpacityProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(120))
                        { EasingFunction = easing });
                break;

            case DockVisibility.FullyHidden:
                ResetMagnification();
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160))
                    { EasingFunction = easing };
                fade.Completed += (_, _) =>
                {
                    if (_visibility == DockVisibility.FullyHidden)
                        Visibility = Visibility.Hidden;
                };
                BeginAnimation(TopProperty,
                    new DoubleAnimation(HiddenTop(), TimeSpan.FromMilliseconds(200))
                        { EasingFunction = easing });
                BeginAnimation(OpacityProperty, fade);
                break;
        }
    }

    // ------------------------------------------------------------------- tray

    private void CreateTrayIcon()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();

        var showHide = new System.Windows.Forms.ToolStripMenuItem("Show / hide dock");
        showHide.Click += (_, _) => ToggleVisibility();
        menu.Items.Add(showHide);

        var settingsItem = new System.Windows.Forms.ToolStripMenuItem("Settings");
        settingsItem.Click += (_, _) => Dispatcher.BeginInvoke(OpenSettings);
        menu.Items.Add(settingsItem);

        var startupItem = new System.Windows.Forms.ToolStripMenuItem("Start with Windows")
        {
            Checked = _settings.StartWithWindows,
            CheckOnClick = true,
        };
        startupItem.Click += (_, _) =>
        {
            _settings.StartWithWindows = startupItem.Checked;
            ApplySettings();
        };
        menu.Items.Add(startupItem);

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var exit = new System.Windows.Forms.ToolStripMenuItem("Exit LiquidDock");
        exit.Click += (_, _) =>
        {
            _allowClose = true;
            System.Windows.Application.Current.Shutdown();
        };
        menu.Items.Add(exit);

        System.Drawing.Icon trayIcon;
        try
        {
            trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(
                           Environment.ProcessPath ?? string.Empty)
                       ?? System.Drawing.SystemIcons.Application;
        }
        catch
        {
            trayIcon = System.Drawing.SystemIcons.Application;
        }

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = trayIcon,
            Text = "LiquidDock",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _trayIcon.DoubleClick += (_, _) => ToggleVisibility();
    }

    /// <summary>
    /// Keep the dock shown over a maximized app for the next
    /// <paramref name="seconds"/> (extended by an in-progress hover).
    /// Fullscreen hiding still applies immediately.
    /// </summary>
    public void GrantShowGrace(double seconds)
    {
        _graceUntilUtc = DateTime.UtcNow.AddSeconds(seconds);
        _graceHoverSeen = false;
        _hideDeadline = null;
    }

    public void ShowDock()
    {
        // Second-instance launch / tray show: grant grace so the dock
        // visibly comes back and stays long enough to be seen, instead
        // of sliding away again after the 700ms hysteresis.
        GrantShowGrace(8);
        _userHidden = false;
        Show();
        // Position before transitioning: PositionDock clears any held
        // Top animation and snaps to the old state's resting spot, then
        // TransitionTo animates from there to Shown.
        PositionDock();
        TransitionTo(DockVisibility.Shown);
    }

    private void ToggleVisibility()
    {
        if (IsVisible && !_userHidden && _visibility == DockVisibility.Shown)
        {
            _userHidden = true;
            Hide();
        }
        else
        {
            ShowDock();
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // The dock is a tray app: closing its window hides it instead of
        // leaving an invisible process. Real exit is via the tray menu.
        if (_allowClose)
            return;
        e.Cancel = true;
        _userHidden = true;
        Hide();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _tickTimer.Stop();
        _runningTimer.Stop();
        _clockTimer.Stop();
        _backdropTimer.Stop();
        _backdrop.Dispose();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
    }
}

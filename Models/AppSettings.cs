namespace LiquidDock.Models;

/// <summary>Visual theme for the dock and launcher panels.</summary>
public enum DockTheme
{
    /// <summary>Follow the Windows app theme (light/dark) — the default.</summary>
    Auto,
    GlassDark,
    GlassLight,
    Clear,
}

/// <summary>One app pinned to the dock.</summary>
public sealed class PinnedApp
{
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Launch target: a full path to an .exe/.lnk, or a URI such as
    /// "ms-settings:" for system pages.
    /// </summary>
    public string TargetPath { get; set; } = string.Empty;

    public string? Arguments { get; set; }

    /// <summary>
    /// Process name (without extension) used for the running indicator and
    /// click-to-focus. Derived from <see cref="TargetPath"/> when not set.
    /// </summary>
    public string? ProcessName { get; set; }

    public string EffectiveProcessName =>
        !string.IsNullOrWhiteSpace(ProcessName)
            ? ProcessName
            : Path.GetFileNameWithoutExtension(TargetPath);
}

/// <summary>All user settings, persisted as JSON in %AppData%\LiquidDock.</summary>
public sealed class AppSettings
{
    public double IconSize { get; set; } = 40;
    public bool MagnificationEnabled { get; set; } = true;

    /// <summary>Extra scale for the single popped icon (0.45 = 1.45x). Property name kept for settings compatibility.</summary>
    public double MagnificationStrength { get; set; } = 0.45;

    /// <summary>Legacy v0.1/v0.2 always-auto-hide flag (kept for migration).</summary>
    public bool AutoHide { get; set; }

    /// <summary>Hide completely while a fullscreen app/game/video is active.</summary>
    public bool HideInFullscreen { get; set; } = true;

    /// <summary>
    /// Slide away while the foreground app is maximized (reveal at the
    /// bottom screen edge), so the dock never covers app content.
    /// </summary>
    public bool AutoHideOverMaximized { get; set; } = true;

    /// <summary>Show running-but-unpinned apps in the dock, macOS style.</summary>
    public bool ShowRunningApps { get; set; } = true;

    /// <summary>
    /// Distance (logical px) between the dock pill and the top of the
    /// taskbar / bottom of the work area. The dock also detects a
    /// floating or auto-hide-revealed taskbar and sits above it.
    /// </summary>
    public double DockBottomMargin { get; set; } = 6;

    /// <summary>Auto follows the Windows light/dark app theme.</summary>
    public DockTheme Theme { get; set; } = DockTheme.Auto;

    /// <summary>
    /// Real Liquid Glass backdrop (v0.5): capture the region behind
    /// the pill, blur + saturate + refract it at the rim. Pixels are
    /// processed in memory only, never stored or transmitted. While
    /// enabled the dock is excluded from screen capture, so it does
    /// not appear in screenshots/recordings — turn this off to
    /// screenshot the dock. Default on; old settings files without
    /// the field deserialize to true.
    /// </summary>
    public bool BackdropBlurEnabled { get; set; } = true;

    /// <summary>Current visual-style generation (v0.5 real backdrop).</summary>
    public const int CurrentStyleVersion = 6;

    /// <summary>
    /// Visual-style generation. Defaults to 0 on purpose: a settings file
    /// written before this field existed (v0.1/v0.2) has no value for it,
    /// so deserialization must yield 0 — not the current version — or the
    /// one-time migration in SettingsService would never fire and the old
    /// dark theme / oversized icons / legacy AutoHide would persist.
    /// Fresh installs are stamped with <see cref="CurrentStyleVersion"/>
    /// explicitly when their defaults are created.
    /// </summary>
    public int StyleVersion { get; set; }
    public bool StartWithWindows { get; set; }
    public bool HasSeenWelcome { get; set; }
    public List<PinnedApp> Pins { get; set; } = new();
}

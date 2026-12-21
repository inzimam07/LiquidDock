using System.Windows.Media;
using LiquidDock.Models;
using Microsoft.Win32;

namespace LiquidDock.Services;

/// <summary>
/// Reads the Windows light/dark app theme from HKCU (read-only). This is
/// the only registry value LiquidDock reads; the only one it ever writes
/// is the per-user Run entry behind the explicit startup toggle.
/// </summary>
internal static class WindowsTheme
{
    public static bool IsLightMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            // AppsUseLightTheme: 1 = light, 0 = dark. Missing = light.
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch
        {
            return true;
        }
    }
}

/// <summary>
/// The Liquid Glass material (v0.4), modelled on Apple's reference: a
/// CLEAR lens capsule — background colour shows through, a bright
/// specular rim runs strongest along the top and bottom edges and fades
/// at the sides, the edge band bends light (brighter, slightly saturated
/// inner band with faint cyan/magenta chromatic fringe), a soft gloss
/// band crosses the upper third, and corner caustics glow where the rim
/// curves. Since v0.5 the dock pill's base is a real captured/blurred/
/// refracted backdrop (BackdropService); these palette layers are
/// painted over it by <see cref="LiquidDock.Views.LiquidGlassPanel"/>:
/// backdrop → tint fill → edge band → chromatic fringe → gloss →
/// caustics → inner rim → specular rim. No acrylic accent and no
/// DropShadowEffect anywhere (both fill the window rectangle — the
/// v0.3.0 black box).
/// v0.4.1: the dock body is CLEAR in every theme (fill alpha ~5-15%
/// through the middle) like the user's Windhawk liquid-glass taskbar —
/// wallpaper colour dominates and definition comes from the rim and
/// optics, not from fill. Auto only adapts glyph/clock/rim contrast;
/// it never switches the body to white frost in Windows light mode
/// (that read as white plastic in the v0.4 screenshot). Dialog
/// surfaces keep a stronger (but reduced) frost for body text.
/// </summary>
internal sealed class GlassPalette
{
    // Brushes kept for non-panel consumers (tiles, separators, search box).
    public required Brush Panel { get; init; }
    public required Brush Border { get; init; }
    public required Brush Specular { get; init; }
    public required Brush Foreground { get; init; }
    /// <summary>
    /// Contrasting halo behind clock/glyphs so they stay readable on
    /// clear glass over any wallpaper (duplicated offset text, never
    /// DropShadowEffect).
    /// </summary>
    public required Brush Halo { get; init; }
    public required Brush MutedForeground { get; init; }
    public required Brush Separator { get; init; }
    public required Brush Tile { get; init; }

    // --- Liquid Glass material stops (painted by LiquidGlassPanel) ---
    /// <summary>Clear lens fill, top → middle → bottom.</summary>
    public required Color FillTop { get; init; }
    public required Color FillMid { get; init; }
    public required Color FillBottom { get; init; }
    /// <summary>Specular rim: bright at top/bottom edges, faded at sides.</summary>
    public required Color RimTop { get; init; }
    public required Color RimSide { get; init; }
    public required Color RimBottom { get; init; }
    /// <summary>Inner edge band that fakes refraction bending.</summary>
    public required Color EdgeBand { get; init; }
    /// <summary>Soft gloss band across the upper third (alpha at crest).</summary>
    public required byte GlossAlpha { get; init; }
    /// <summary>Corner caustic glow strength.</summary>
    public required byte CausticAlpha { get; init; }
    /// <summary>Hover lens bubble behind the popped icon.</summary>
    public required Brush LensFill { get; init; }
    public required Brush LensRim { get; init; }

    /// <summary>True when glyphs are dark (light glass).</summary>
    public required bool IsLight { get; init; }

    /// <summary>Resolve a theme choice to a concrete palette.</summary>
    public static GlassPalette For(DockTheme theme) => theme switch
    {
        DockTheme.GlassLight => Light(clear: false),
        DockTheme.GlassDark => Dark(clear: false),
        DockTheme.Clear => WindowsTheme.IsLightMode() ? Light(clear: true) : Dark(clear: true),
        _ => WindowsTheme.IsLightMode() ? Light(clear: false) : Dark(clear: false), // Auto
    };

    /// <summary>
    /// Dialog palette (welcome/settings/launcher): stronger (but reduced, v0.4.1) frost than
    /// the clear dock so body text stays readable, same liquid-glass layers.
    /// </summary>
    public static GlassPalette DialogFor(DockTheme theme)
    {
        var light = theme switch
        {
            DockTheme.GlassLight => true,
            DockTheme.GlassDark => false,
            _ => WindowsTheme.IsLightMode(),
        };
        return light ? Light(clear: false, dialog: true) : Dark(clear: false, dialog: true);
    }

    private static GlassPalette Light(bool clear, bool dialog = false)
    {
        // CLEAR lens, faint white whisper only (max alpha 0x26): the
        // wallpaper shows through like his Windhawk taskbar; dark
        // glyphs + white halo carry contrast. Dialogs raise frost for
        // text, but well below the old near-opaque white.
        var fillTop = dialog ? A(0xAD, 0xFC, 0xFD, 0xFF)
            : clear ? A(0x1F, 0xFF, 0xFF, 0xFF) : A(0x26, 0xFF, 0xFF, 0xFF);
        var fillMid = dialog ? A(0x99, 0xF4, 0xF7, 0xFB)
            : clear ? A(0x0F, 0xF6, 0xF9, 0xFC) : A(0x14, 0xF2, 0xF5, 0xF9);
        var fillBottom = dialog ? A(0xA3, 0xEA, 0xEF, 0xF6)
            : clear ? A(0x17, 0xE9, 0xEF, 0xF6) : A(0x1F, 0xE6, 0xEC, 0xF4);
        return new GlassPalette
        {
            Panel = Gradient(fillTop, fillMid, fillBottom),
            Border = RimGradient(A(0xF2, 0xFF, 0xFF, 0xFF), A(0x73, 0xFF, 0xFF, 0xFF), A(0xE6, 0xFF, 0xFF, 0xFF)),
            Specular = SpecularGradient(0x40),
            Foreground = Solid(Color.FromRgb(0x18, 0x1C, 0x24)),
            Halo = Solid(A(0xCC, 0xFF, 0xFF, 0xFF)),
            MutedForeground = Solid(A(0xCC, 0x18, 0x1C, 0x24)),
            Separator = Solid(A(0x59, 0x18, 0x1C, 0x24)),
            Tile = Solid(dialog ? A(0x40, 0xFF, 0xFF, 0xFF) : A(0x2E, 0xFF, 0xFF, 0xFF)),
            FillTop = fillTop,
            FillMid = fillMid,
            FillBottom = fillBottom,
            RimTop = A(0xF2, 0xFF, 0xFF, 0xFF),
            RimSide = A(0x73, 0xFF, 0xFF, 0xFF),
            RimBottom = A(0xE6, 0xFF, 0xFF, 0xFF),
            EdgeBand = A(0x33, 0xFF, 0xFF, 0xFF),
            GlossAlpha = dialog ? (byte)0x26 : (byte)0x30,
            CausticAlpha = 0x4D,
            LensFill = LensGradient(A(0x33, 0xFF, 0xFF, 0xFF), A(0x0F, 0xFF, 0xFF, 0xFF)),
            LensRim = RimGradient(A(0xE6, 0xFF, 0xFF, 0xFF), A(0x59, 0xFF, 0xFF, 0xFF), A(0xCC, 0xFF, 0xFF, 0xFF)),
            IsLight = true,
        };
    }

    private static GlassPalette Dark(bool clear, bool dialog = false)
    {
        // CLEAR lens, faint neutral smoke only (max alpha 0x2E, NOT
        // navy): wallpaper colour dominates like his Windhawk taskbar;
        // bright rim/gloss define the capsule, white glyphs + dark
        // halo carry contrast over bright content too.
        var fillTop = dialog ? A(0xA6, 0x3A, 0x3D, 0x46)
            : clear ? A(0x24, 0x3A, 0x3D, 0x46) : A(0x2E, 0x3A, 0x3D, 0x46);
        var fillMid = dialog ? A(0x94, 0x26, 0x28, 0x30)
            : clear ? A(0x14, 0x22, 0x24, 0x2A) : A(0x1C, 0x22, 0x24, 0x2A);
        var fillBottom = dialog ? A(0x9E, 0x1B, 0x1C, 0x22)
            : clear ? A(0x1C, 0x17, 0x18, 0x1E) : A(0x26, 0x17, 0x18, 0x1E);
        return new GlassPalette
        {
            Panel = Gradient(fillTop, fillMid, fillBottom),
            Border = RimGradient(A(0xF2, 0xFF, 0xFF, 0xFF), A(0x59, 0xFF, 0xFF, 0xFF), A(0xE6, 0xFF, 0xFF, 0xFF)),
            Specular = SpecularGradient(0x33),
            Foreground = Brushes.White,
            Halo = Solid(A(0xB3, 0x0A, 0x0C, 0x12)),
            MutedForeground = Solid(A(0xE6, 0xFF, 0xFF, 0xFF)),
            Separator = Solid(A(0x66, 0xFF, 0xFF, 0xFF)),
            Tile = Solid(dialog ? A(0x33, 0xFF, 0xFF, 0xFF) : A(0x26, 0xFF, 0xFF, 0xFF)),
            FillTop = fillTop,
            FillMid = fillMid,
            FillBottom = fillBottom,
            RimTop = A(0xF2, 0xFF, 0xFF, 0xFF),
            RimSide = A(0x59, 0xFF, 0xFF, 0xFF),
            RimBottom = A(0xE6, 0xFF, 0xFF, 0xFF),
            EdgeBand = A(0x2E, 0xFF, 0xFF, 0xFF),
            GlossAlpha = dialog ? (byte)0x1F : (byte)0x28,
            CausticAlpha = 0x40,
            LensFill = LensGradient(A(0x2E, 0xFF, 0xFF, 0xFF), A(0x0D, 0xFF, 0xFF, 0xFF)),
            LensRim = RimGradient(A(0xE6, 0xFF, 0xFF, 0xFF), A(0x4D, 0xFF, 0xFF, 0xFF), A(0xCC, 0xFF, 0xFF, 0xFF)),
            IsLight = false,
        };
    }

    private static Color A(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Gradient(Color top, Color mid, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1),
            GradientStops =
            {
                new GradientStop(top, 0),
                new GradientStop(mid, 0.5),
                new GradientStop(bottom, 1),
            },
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Specular rim: bright top/bottom, faded sides.</summary>
    private static LinearGradientBrush RimGradient(Color top, Color side, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1),
            GradientStops =
            {
                new GradientStop(top, 0),
                new GradientStop(side, 0.22),
                new GradientStop(side, 0.78),
                new GradientStop(bottom, 1),
            },
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Droplet lens fill: bright crest fading to clear.</summary>
    private static LinearGradientBrush LensGradient(Color top, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1),
            GradientStops =
            {
                new GradientStop(top, 0),
                new GradientStop(bottom, 0.55),
                new GradientStop(top, 1),
            },
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Top-edge light catch that fades out by mid-panel.</summary>
    private static LinearGradientBrush SpecularGradient(byte topAlpha)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(topAlpha, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.45),
            },
        };
        brush.Freeze();
        return brush;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiquidDock.Services;

namespace LiquidDock.Views;

/// <summary>
/// A panel painted as an Apple-style Liquid Glass lens. Since v0.5 the
/// dock pill's base layer is a REAL backdrop — the screen region behind
/// the pill, captured, blurred, saturated and rim-refracted by
/// <see cref="LiquidDock.Services.BackdropService"/> — with the optical
/// layers painted over it. When no backdrop frame is available
/// (disabled, capture unavailable, fallback) the v0.4.1 clear lens
/// fill shows instead. Layers, back to front:
///
///   1. Clear lens fill — vertical gradient, brighter where light
///      enters at the top, clearest through the middle so wallpaper
///      colour shows through, slightly deeper at the bottom.
///   2. Edge refraction band — a brighter, slightly saturated inner
///      band just inside the rim, faking the way a real lens bends and
///      compresses the background at its edges.
///   3. Chromatic fringe — faint cyan/magenta rim copies offset by a
///      pixel on opposite sides, like the colour splitting visible on
///      the reference capsule's left/right edges.
///   4. Gloss — a soft specular band across the upper third with
///      feathered edges (gradient, never a hard line).
///   5. Corner caustics — radial glows where the rim curves at the
///      top corners, plus a fainter pair at the bottom.
///   6. Inner rim — a faint second edge inside the first (glass
///      thickness).
///   7. Specular rim — 1.2px, bright along the top and bottom edges,
///      fading at the sides, exactly as in the reference.
///
/// Everything is clipped to the rounded panel shape and painted inside
/// the panel bounds: no acrylic accent, no DropShadowEffect, nothing
/// that can fill the window rectangle (the v0.3.0 black-box lesson).
/// The soft outer shadow remains the layered translucent borders in
/// each window's XAML.
/// </summary>
internal sealed class LiquidGlassPanel : Border
{
    private GlassPalette? _palette;
    private ImageSource? _backdrop;

    /// <summary>Material stops; setting it repaints the lens.</summary>
    public GlassPalette? Palette
    {
        get => _palette;
        set
        {
            _palette = value;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Real blurred/refracted backdrop frame (v0.5), or null for the
    /// clear-glass fallback. Setting it repaints only this panel;
    /// child icons/clock are separate visuals and do not repaint.
    /// </summary>
    public ImageSource? Backdrop
    {
        get => _backdrop;
        set
        {
            if (ReferenceEquals(_backdrop, value))
                return;
            _backdrop = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Border's own Background/BorderBrush are intentionally unused;
        // the lens is painted here so every layer can be clipped and
        // blended precisely. Child content renders after this.
        if (_palette is not { } palette || ActualWidth <= 2 || ActualHeight <= 2)
            return;

        var radius = Math.Min(
            Math.Max(CornerRadius.TopLeft, 0),
            Math.Min(ActualWidth, ActualHeight) / 2);
        var rect = new Rect(0.6, 0.6, ActualWidth - 1.2, ActualHeight - 1.2);
        var shape = RoundedRect(rect, radius);

        dc.PushClip(shape);

        // 0. Real backdrop (v0.5): blurred, saturated, rim-refracted
        //    image of what is behind the pill, clipped to the capsule.
        //    Drawn slightly oversized so the rim stroke never reveals
        //    an unpainted hairline at the edge.
        if (_backdrop is not null)
            dc.DrawImage(_backdrop, Inflate(rect, 1));

        // 1. Clear lens fill. Over a real backdrop it becomes a mere
        //    tint whisper (the backdrop already carries colour and
        //    theme grade); without one it is the v0.4.1 clear body.
        var fillScale = _backdrop is null ? 1.0 : 0.45;
        dc.DrawGeometry(new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(ScaleAlpha(palette.FillTop, fillScale), 0),
                new GradientStop(ScaleAlpha(palette.FillMid, fillScale), 0.48),
                new GradientStop(ScaleAlpha(palette.FillBottom, fillScale), 1),
            },
        }, null, shape);

        // 2. Edge refraction band: thick inner stroke, brightest at the
        //    top/bottom edges where the lens curve is steepest.
        var bandPen = new Pen(new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(palette.EdgeBand, 0),
                new GradientStop(WithAlpha(palette.EdgeBand, 0x0A), 0.3),
                new GradientStop(WithAlpha(palette.EdgeBand, 0x0A), 0.7),
                new GradientStop(palette.EdgeBand, 1),
            },
        }, 7);
        dc.DrawGeometry(null, bandPen, RoundedRect(Inflate(rect, -3.5), Math.Max(radius - 3.5, 0)));

        // 3. Chromatic fringe: cyan copy nudged left, magenta right,
        //    both whisper-faint. Only the side edges show them because
        //    the top/bottom strokes overlap the bright rim.
        var fringeAlpha = (byte)(palette.IsLight ? 0x2E : 0x38);
        dc.DrawGeometry(null,
            new Pen(new SolidColorBrush(Color.FromArgb(fringeAlpha, 0x64, 0xE8, 0xFF)), 1.4),
            RoundedRect(Offset(rect, -1.1, 0), radius));
        dc.DrawGeometry(null,
            new Pen(new SolidColorBrush(Color.FromArgb(fringeAlpha, 0xFF, 0x7A, 0xD9)), 1.4),
            RoundedRect(Offset(rect, 1.1, 0), radius));

        // 4. Gloss band across the upper third, feathered by gradient.
        var glossRect = new Rect(rect.X, rect.Y, rect.Width, rect.Height * 0.52);
        dc.DrawRectangle(new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(palette.GlossAlpha, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb((byte)(palette.GlossAlpha / 3), 0xFF, 0xFF, 0xFF), 0.45),
                new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
            },
        }, null, glossRect);

        // 5. Corner caustics.
        DrawCaustic(dc, new Point(rect.X + radius * 0.9, rect.Y + 2), radius * 1.5, palette.CausticAlpha);
        DrawCaustic(dc, new Point(rect.Right - radius * 0.9, rect.Y + 2), radius * 1.5, palette.CausticAlpha);
        DrawCaustic(dc, new Point(rect.X + radius * 0.9, rect.Bottom - 2), radius * 1.2, (byte)(palette.CausticAlpha * 2 / 3));
        DrawCaustic(dc, new Point(rect.Right - radius * 0.9, rect.Bottom - 2), radius * 1.2, (byte)(palette.CausticAlpha * 2 / 3));

        // 6. Inner rim (glass thickness).
        dc.DrawGeometry(null,
            new Pen(new SolidColorBrush(Color.FromArgb(
                palette.IsLight ? (byte)0x66 : (byte)0x4D, 0xFF, 0xFF, 0xFF)), 1),
            RoundedRect(Inflate(rect, -1.8), Math.Max(radius - 1.8, 0)));

        dc.Pop();

        // 7. Specular rim, bright top/bottom, faded sides. Drawn after
        //    the clip pop so the full stroke width survives.
        var rimPen = new Pen(new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(palette.RimTop, 0),
                new GradientStop(palette.RimSide, 0.22),
                new GradientStop(palette.RimSide, 0.78),
                new GradientStop(palette.RimBottom, 1),
            },
        }, 1.2);
        dc.DrawGeometry(null, rimPen, shape);
    }

    private static void DrawCaustic(DrawingContext dc, Point centre, double radius, byte alpha)
    {
        if (alpha == 0 || radius <= 0)
            return;
        var brush = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
            },
        };
        dc.DrawEllipse(brush, null, centre, radius, radius * 0.55);
    }

    private static Geometry RoundedRect(Rect rect, double radius)
    {
        var geometry = new RectangleGeometry(rect, radius, radius);
        geometry.Freeze();
        return geometry;
    }

    private static Rect Inflate(Rect rect, double amount) =>
        new(rect.X - amount, rect.Y - amount,
            Math.Max(rect.Width + amount * 2, 0),
            Math.Max(rect.Height + amount * 2, 0));

    private static Rect Offset(Rect rect, double dx, double dy) =>
        new(rect.X + dx, rect.Y + dy, rect.Width, rect.Height);

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Color ScaleAlpha(Color color, double scale) =>
        Color.FromArgb((byte)(color.A * scale), color.R, color.G, color.B);
}

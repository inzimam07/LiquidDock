using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiquidDock.Services;

/// <summary>
/// One backdrop frame request: the dock pill's physical-pixel rect on
/// screen plus how to render it. Computed on the UI thread (window
/// geometry), processed on a background thread.
/// </summary>
internal sealed record BackdropRequest(
    int PillX, int PillY, int PillWidth, int PillHeight,
    double CornerRadiusPhysical, bool IsLight, bool IsClearTheme);

/// <summary>Result of a backdrop frame: image, or null = use clear glass.</summary>
internal sealed record BackdropFrame(BitmapSource? Image, double ProcessMilliseconds);

/// <summary>
/// Real Liquid Glass backdrop (v0.5): captures ONLY the screen region
/// behind the dock pill, blurs it, boosts saturation, and warps it at
/// the rim so the background bends like a lens — the Apple reference
/// material (blurred Control Center panels, the music pill bending
/// artwork at its edges, the clear capsule refracting app icons).
///
/// Privacy by construction: pixels are processed in memory on this
/// device, never saved, logged, or transmitted, and buffers are reused
/// and overwritten every frame. The dock window itself is excluded
/// from capture (WDA_EXCLUDEFROMCAPTURE, see NativeMethods), so the
/// pill never photographs itself — a side effect is that the dock is
/// also invisible in screenshots/screen recordings while the backdrop
/// is enabled; the Settings toggle turns it off for screenshots.
///
/// Performance: capture is region-limited, processing runs at 1/3
/// resolution on a background thread (single-flight: frames are dropped,
/// never queued), unchanged backdrops are detected by a cheap hash and
/// skipped, and repeated failures or an all-black capture (protected
/// content, RDP) fall back to the v0.4.1 clear-glass material.
/// </summary>
internal sealed class BackdropService : IDisposable
{
    /// <summary>Capture margin around the pill for refraction sampling.</summary>
    private const int MarginPhysical = 30;

    /// <summary>Processing downscale: 1/3 resolution, upscaled smoothly by WPF.</summary>
    private const int Downscale = 3;

    private readonly object _gate = new();
    private bool _busy;
    private bool _disposed;
    private int _consecutiveFailures;
    private DateTime _fallbackUntilUtc = DateTime.MinValue;
    private ulong _lastHash;
    private BackdropRequest? _lastRequest;
    private bool _hasFrame;

    // Reused buffers (background thread only).
    private byte[] _capture = Array.Empty<byte>();
    private byte[] _small = Array.Empty<byte>();
    private byte[] _blurTmp = Array.Empty<byte>();
    private byte[] _output = Array.Empty<byte>();
    private IntPtr _memDc;
    private IntPtr _bitmap;
    private IntPtr _oldBitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;

    /// <summary>
    /// Queue a frame if the worker is idle. Returns false when a frame
    /// is already processing (drop, don't queue — stale frames are
    /// worse than skipped ones) or while in failure fallback.
    /// The callback runs on the background thread; marshal to UI there.
    /// </summary>
    public bool TryQueue(BackdropRequest request, Action<BackdropFrame> onFrame)
    {
        lock (_gate)
        {
            if (_disposed || _busy)
                return false;
            if (DateTime.UtcNow < _fallbackUntilUtc)
                return false;
            _busy = true;
        }

        Task.Run(() =>
        {
            var watch = Stopwatch.StartNew();
            BitmapSource? image = null;
            var publish = false;
            try
            {
                image = Process(request, out publish);
                lock (_gate)
                    _consecutiveFailures = 0;
            }
            catch
            {
                publish = true; // signal fallback (clear glass)
                lock (_gate)
                {
                    _hasFrame = false;
                    if (++_consecutiveFailures >= 5)
                    {
                        // Auto-fallback for a while; retry later in case
                        // the cause was transient (RDP reconnect, driver
                        // reset). Settings toggle re-enables immediately
                        // via Reset().
                        _fallbackUntilUtc = DateTime.UtcNow.AddSeconds(30);
                        _consecutiveFailures = 0;
                    }
                }
            }
            finally
            {
                watch.Stop();
                lock (_gate)
                    _busy = false;
            }

            if (publish)
                onFrame(new BackdropFrame(image, watch.Elapsed.TotalMilliseconds));
        });
        return true;
    }

    /// <summary>Clear failure fallback (settings toggle / re-enable).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _consecutiveFailures = 0;
            _fallbackUntilUtc = DateTime.MinValue;
            _lastHash = 0;
            _lastRequest = null;
            _hasFrame = false;
        }
    }

    private BitmapSource? Process(BackdropRequest request, out bool publish)
    {
        publish = false;
        var captureX = request.PillX - MarginPhysical;
        var captureY = request.PillY - MarginPhysical;
        var captureW = request.PillWidth + MarginPhysical * 2;
        var captureH = request.PillHeight + MarginPhysical * 2;
        if (captureW <= 0 || captureH <= 0)
            throw new InvalidOperationException("Empty capture rect.");

        CaptureRegion(captureX, captureY, captureW, captureH,
            out var validX, out var validY, out var validW, out var validH);

        // Downscale by box averaging. Sample coords clamp to the valid
        // (on-screen) sub-rect so a pill sliding off the bottom edge
        // replicates edge pixels instead of showing garbage.
        var smallW = Math.Max(1, captureW / Downscale);
        var smallH = Math.Max(1, captureH / Downscale);
        EnsureBuffer(ref _small, smallW * smallH * 4);
        DownscaleBox(captureW, captureH, validX, validY, validW, validH, smallW, smallH);

        // All-black / uniform capture = protected content, RDP, or a
        // genuinely black background. A black pill would look broken;
        // clear glass over black looks correct, so fall back.
        if (IsUniformBlack(smallW, smallH))
        {
            lock (_gate)
                _hasFrame = false;
            publish = true;
            return null;
        }

        // Frame-diff: identical backdrop + identical geometry/theme
        // means the published frame is already correct. Hash the
        // downscaled capture (cheap) before paying for blur/warp.
        var hash = HashPixels(smallW, smallH);
        lock (_gate)
        {
            if (_hasFrame && hash == _lastHash && request.Equals(_lastRequest))
                return null; // publish stays false: nothing changed
            _lastHash = hash;
            _lastRequest = request;
        }

        // Blur: three separable box passes ≈ gaussian. Radius at 1/3
        // resolution; effective sigma ≈ 15-18 physical px, matching the
        // heavy softening in the Control Center reference.
        EnsureBuffer(ref _blurTmp, smallW * smallH * 4);
        var radius = Math.Clamp(smallH / 8, 3, 8);
        for (var pass = 0; pass < 3; pass++)
        {
            BoxBlurHorizontal(smallW, smallH, radius, _small, _blurTmp);
            BoxBlurVertical(smallW, smallH, radius, _blurTmp, _small);
        }

        // Colour grade + refraction warp into the output (pill only).
        var outW = Math.Max(1, request.PillWidth / Downscale);
        var outH = Math.Max(1, request.PillHeight / Downscale);
        EnsureBuffer(ref _output, outW * outH * 4);
        WarpAndGrade(request, smallW, smallH, outW, outH);

        var bitmap = BitmapSource.Create(
            outW, outH, 96, 96, PixelFormats.Bgra32, null, _output, outW * 4);
        bitmap.Freeze();
        lock (_gate)
            _hasFrame = true;
        publish = true;
        return bitmap;
    }

    // ------------------------------------------------------------- capture

    private void CaptureRegion(
        int x, int y, int width, int height,
        out int validX, out int validY, out int validW, out int validH)
    {
        EnsureBuffer(ref _capture, width * height * 4);

        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            throw new InvalidOperationException("GetDC failed.");
        try
        {
            EnsureBitmap(screenDc, width, height);

            // Clamp to the virtual screen; the rest is edge-replicated
            // during downscale.
            var vx = GetSystemMetrics(SmXVirtualScreen);
            var vy = GetSystemMetrics(SmYVirtualScreen);
            var vw = GetSystemMetrics(SmCxVirtualScreen);
            var vh = GetSystemMetrics(SmCyVirtualScreen);
            var ix = Math.Max(x, vx);
            var iy = Math.Max(y, vy);
            var ix2 = Math.Min(x + width, vx + vw);
            var iy2 = Math.Min(y + height, vy + vh);
            validX = ix - x;
            validY = iy - y;
            validW = Math.Max(0, ix2 - ix);
            validH = Math.Max(0, iy2 - iy);
            if (validW <= 0 || validH <= 0)
                throw new InvalidOperationException("Capture rect off-screen.");

            // CAPTUREBLT so layered windows behind the dock (taskbar,
            // other overlays) are included in the backdrop.
            if (!BitBlt(_memDc, validX, validY, validW, validH,
                    screenDc, ix, iy, Srccopy | CaptureBlt))
                throw new InvalidOperationException("BitBlt failed.");

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height, // top-down
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0, // BI_RGB
                },
            };
            if (GetDIBits(_memDc, _bitmap, 0, (uint)height, _capture, ref info, 0) == 0)
                throw new InvalidOperationException("GetDIBits failed.");
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void EnsureBitmap(IntPtr screenDc, int width, int height)
    {
        if (_memDc != IntPtr.Zero && _bitmapWidth == width && _bitmapHeight == height)
            return;
        ReleaseBitmap();
        _memDc = CreateCompatibleDC(screenDc);
        if (_memDc == IntPtr.Zero)
            throw new InvalidOperationException("CreateCompatibleDC failed.");
        _bitmap = CreateCompatibleBitmap(screenDc, width, height);
        if (_bitmap == IntPtr.Zero)
            throw new InvalidOperationException("CreateCompatibleBitmap failed.");
        _oldBitmap = SelectObject(_memDc, _bitmap);
        _bitmapWidth = width;
        _bitmapHeight = height;
    }

    private void ReleaseBitmap()
    {
        if (_memDc != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero)
                SelectObject(_memDc, _oldBitmap);
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
        if (_bitmap != IntPtr.Zero)
        {
            DeleteObject(_bitmap);
            _bitmap = IntPtr.Zero;
        }
        _oldBitmap = IntPtr.Zero;
        _bitmapWidth = 0;
        _bitmapHeight = 0;
    }

    // ----------------------------------------------------------- processing

    private void DownscaleBox(
        int captureW, int captureH, int validX, int validY, int validW, int validH,
        int smallW, int smallH)
    {
        var maxValidX = validX + validW - 1;
        var maxValidY = validY + validH - 1;
        for (var sy = 0; sy < smallH; sy++)
        {
            for (var sx = 0; sx < smallW; sx++)
            {
                long b = 0, g = 0, r = 0;
                var count = 0;
                for (var dy = 0; dy < Downscale; dy++)
                {
                    var cy = Math.Clamp(sy * Downscale + dy, validY, maxValidY);
                    var row = cy * captureW;
                    for (var dx = 0; dx < Downscale; dx++)
                    {
                        var cx = Math.Clamp(sx * Downscale + dx, validX, maxValidX);
                        var i = (row + cx) * 4;
                        b += _capture[i];
                        g += _capture[i + 1];
                        r += _capture[i + 2];
                        count++;
                    }
                }
                var o = (sy * smallW + sx) * 4;
                _small[o] = (byte)(b / count);
                _small[o + 1] = (byte)(g / count);
                _small[o + 2] = (byte)(r / count);
                _small[o + 3] = 255;
            }
        }
    }

    private bool IsUniformBlack(int width, int height)
    {
        // Sample a grid; protected/RDP captures come back pure black.
        var maxLuma = 0;
        for (var y = 0; y < height; y += 2)
        {
            for (var x = 0; x < width; x += 2)
            {
                var i = (y * width + x) * 4;
                var luma = (_small[i] + _small[i + 1] * 2 + _small[i + 2]) / 4;
                if (luma > maxLuma)
                    maxLuma = luma;
                if (maxLuma > 10)
                    return false;
            }
        }
        return true;
    }

    private ulong HashPixels(int width, int height)
    {
        // FNV-1a over a strided sample — enough to catch any visible
        // backdrop change (window move, video, wallpaper) cheaply.
        var hash = 14695981039346656037UL;
        var total = width * height;
        for (var p = 0; p < total; p += 3)
        {
            var i = p * 4;
            hash = (hash ^ _small[i]) * 1099511628211UL;
            hash = (hash ^ _small[i + 1]) * 1099511628211UL;
            hash = (hash ^ _small[i + 2]) * 1099511628211UL;
        }
        return hash;
    }

    private static void BoxBlurHorizontal(
        int width, int height, int radius, byte[] source, byte[] dest)
    {
        var window = radius * 2 + 1;
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            long b = 0, g = 0, r = 0;
            for (var x = -radius; x <= radius; x++)
            {
                var i = (row + Math.Clamp(x, 0, width - 1)) * 4;
                b += source[i];
                g += source[i + 1];
                r += source[i + 2];
            }
            for (var x = 0; x < width; x++)
            {
                var o = (row + x) * 4;
                dest[o] = (byte)(b / window);
                dest[o + 1] = (byte)(g / window);
                dest[o + 2] = (byte)(r / window);
                dest[o + 3] = 255;
                var outI = (row + Math.Clamp(x - radius, 0, width - 1)) * 4;
                var inI = (row + Math.Clamp(x + radius + 1, 0, width - 1)) * 4;
                b += source[inI] - source[outI];
                g += source[inI + 1] - source[outI + 1];
                r += source[inI + 2] - source[outI + 2];
            }
        }
    }

    private static void BoxBlurVertical(
        int width, int height, int radius, byte[] source, byte[] dest)
    {
        var window = radius * 2 + 1;
        for (var x = 0; x < width; x++)
        {
            long b = 0, g = 0, r = 0;
            for (var y = -radius; y <= radius; y++)
            {
                var i = (Math.Clamp(y, 0, height - 1) * width + x) * 4;
                b += source[i];
                g += source[i + 1];
                r += source[i + 2];
            }
            for (var y = 0; y < height; y++)
            {
                var o = (y * width + x) * 4;
                dest[o] = (byte)(b / window);
                dest[o + 1] = (byte)(g / window);
                dest[o + 2] = (byte)(r / window);
                dest[o + 3] = 255;
                var outI = (Math.Clamp(y - radius, 0, height - 1) * width + x) * 4;
                var inI = (Math.Clamp(y + radius + 1, 0, height - 1) * width + x) * 4;
                b += source[inI] - source[outI];
                g += source[inI + 1] - source[outI + 1];
                r += source[inI + 2] - source[outI + 2];
            }
        }
    }

    /// <summary>
    /// Refraction warp + Apple-style grade. For each output pixel the
    /// signed distance to the pill's rounded-rect edge decides the
    /// lens bend: within ~14 physical px of the rim, the sample point
    /// is pulled inward along the edge normal (strongest at the rim,
    /// smooth quadratic falloff), so background content compresses and
    /// bends at the edges exactly like the music-pill reference.
    /// R/B channels sample ±0.7px along the normal near the rim for
    /// the faint chromatic fringe. Saturation/brightness lift and a
    /// whisper of theme tint finish the material.
    /// </summary>
    private void WarpAndGrade(
        BackdropRequest request, int smallW, int smallH, int outW, int outH)
    {
        var marginSmall = MarginPhysical / (double)Downscale;
        var radiusOut = Math.Min(
            request.CornerRadiusPhysical / Downscale, Math.Min(outW, outH) / 2.0);
        var bandOut = 14.0 / Downscale;          // refraction band, output px
        var maxPullOut = 9.0 / Downscale;        // max inward sample pull
        var saturation = 1.25;
        var brightness = request.IsLight ? 1.04 : 1.07;
        // Theme tint mixed over the backdrop: light = white whisper,
        // dark = neutral smoke, Clear theme = almost none.
        var (tintR, tintG, tintB, tintMix) = (request.IsLight, request.IsClearTheme) switch
        {
            (true, true) => (255.0, 255.0, 255.0, 0.05),
            (true, false) => (248.0, 250.0, 253.0, 0.14),
            (false, true) => (30.0, 32.0, 38.0, 0.06),
            (false, false) => (26.0, 28.0, 34.0, 0.20),
        };

        for (var y = 0; y < outH; y++)
        {
            for (var x = 0; x < outW; x++)
            {
                // Signed distance to rounded-rect edge (negative inside).
                var dist = RoundedRectSdf(x + 0.5, y + 0.5, outW, outH, radiusOut);
                var depth = -dist; // px inside the pill
                double pullX = 0, pullY = 0, fringe = 0;
                if (depth < bandOut)
                {
                    var t = Math.Clamp(1 - Math.Max(depth, 0) / bandOut, 0, 1);
                    var strength = t * t * maxPullOut;
                    // Edge normal via SDF gradient (numeric).
                    var e = 0.75;
                    var gx = RoundedRectSdf(x + 0.5 + e, y + 0.5, outW, outH, radiusOut)
                           - RoundedRectSdf(x + 0.5 - e, y + 0.5, outW, outH, radiusOut);
                    var gy = RoundedRectSdf(x + 0.5, y + 0.5 + e, outW, outH, radiusOut)
                           - RoundedRectSdf(x + 0.5, y + 0.5 - e, outW, outH, radiusOut);
                    var len = Math.Sqrt(gx * gx + gy * gy);
                    if (len > 0.0001)
                    {
                        // Gradient points outward; pull the sample
                        // inward (toward pill centre) = -gradient.
                        pullX = -gx / len * strength;
                        pullY = -gy / len * strength;
                        fringe = t * 0.7;
                    }
                }

                var sampleX = marginSmall + x + 0.5 + pullX;
                var sampleY = marginSmall + y + 0.5 + pullY;
                var (b, g, r) = SampleBilinear(smallW, smallH, sampleX, sampleY);
                if (fringe > 0.05 && (pullX != 0 || pullY != 0))
                {
                    var pullLen = Math.Sqrt(pullX * pullX + pullY * pullY);
                    var nx = pullX / pullLen;
                    var ny = pullY / pullLen;
                    var (_, _, rFringe) = SampleBilinear(
                        smallW, smallH, sampleX + nx * fringe, sampleY + ny * fringe);
                    var (bFringe, _, _) = SampleBilinear(
                        smallW, smallH, sampleX - nx * fringe, sampleY - ny * fringe);
                    r = rFringe;
                    b = bFringe;
                }

                // Saturation + brightness (Apple material is vivid).
                var luma = 0.114 * b + 0.587 * g + 0.299 * r;
                b = luma + (b - luma) * saturation;
                g = luma + (g - luma) * saturation;
                r = luma + (r - luma) * saturation;
                b *= brightness;
                g *= brightness;
                r *= brightness;

                // Theme tint.
                b = b * (1 - tintMix) + tintB * tintMix;
                g = g * (1 - tintMix) + tintG * tintMix;
                r = r * (1 - tintMix) + tintR * tintMix;

                var o = (y * outW + x) * 4;
                _output[o] = ClampByte(b);
                _output[o + 1] = ClampByte(g);
                _output[o + 2] = ClampByte(r);
                _output[o + 3] = 255;
            }
        }
    }

    private (double B, double G, double R) SampleBilinear(
        int width, int height, double x, double y)
    {
        var x0 = Math.Clamp((int)Math.Floor(x), 0, width - 1);
        var y0 = Math.Clamp((int)Math.Floor(y), 0, height - 1);
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        var fx = Math.Clamp(x - x0, 0, 1);
        var fy = Math.Clamp(y - y0, 0, 1);

        double Channel(int offset) =>
            _small[(y0 * width + x0) * 4 + offset] * (1 - fx) * (1 - fy) +
            _small[(y0 * width + x1) * 4 + offset] * fx * (1 - fy) +
            _small[(y1 * width + x0) * 4 + offset] * (1 - fx) * fy +
            _small[(y1 * width + x1) * 4 + offset] * fx * fy;

        return (Channel(0), Channel(1), Channel(2));
    }

    /// <summary>Signed distance to a rounded rect (negative inside).</summary>
    private static double RoundedRectSdf(
        double x, double y, double width, double height, double radius)
    {
        var cx = width / 2;
        var cy = height / 2;
        var qx = Math.Abs(x - cx) - (cx - radius);
        var qy = Math.Abs(y - cy) - (cy - radius);
        var ax = Math.Max(qx, 0);
        var ay = Math.Max(qy, 0);
        return Math.Sqrt(ax * ax + ay * ay) + Math.Min(Math.Max(qx, qy), 0) - radius;
    }

    private static byte ClampByte(double value) =>
        (byte)Math.Clamp(Math.Round(value), 0, 255);

    private static void EnsureBuffer(ref byte[] buffer, int size)
    {
        if (buffer.Length < size)
            buffer = new byte[size];
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        ReleaseBitmap();
    }

    // ---- GDI capture P/Invoke (documented Win32) ----

    private const uint Srccopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hDc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(
        IntPtr destDc, int destX, int destY, int width, int height,
        IntPtr sourceDc, int sourceX, int sourceY, uint rop);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        // Colour table unused for 32bpp BI_RGB; one slot keeps the
        // marshalled struct at least the size GDI expects to write.
        public uint Colors;
    }

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hDc, IntPtr bitmap, uint startScan, uint scanLines,
        byte[] bits, ref BitmapInfo info, uint usage);
}

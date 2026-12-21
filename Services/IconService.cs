using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiquidDock.Services;

/// <summary>
/// High-resolution app icons via the shell image factory
/// (IShellItemImageFactory, the same source Explorer/Start use), with
/// SHGetFileInfo and ExtractAssociatedIcon fallbacks. The v0.2 bug —
/// duplicate generic blue-window icons for Terminal/Notepad and a letter
/// tile for Settings — came from ExtractAssociatedIcon on app-execution
/// alias stubs (wt.exe / notepad.exe in WindowsApps) and URI targets.
/// Known Store apps are resolved through shell:AppsFolder so they get
/// their real icons. Failures return null; callers show a fallback tile.
/// </summary>
public static class IconService
{
    // Only successes are cached: a failed load (app mid-install, shell
    // hiccup, file temporarily missing) must be retried on the next dock
    // rebuild, not pinned as a letter tile for the whole session.
    private static readonly Dictionary<string, ImageSource> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> ShortcutTargetCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    // AppUserModelIDs for known apps whose launch target has no real icon.
    public const string SettingsAumid =
        "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    public const string NotepadAumid = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App";
    public const string TerminalAumid = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";

    public static ImageSource? GetIcon(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return null;

        lock (CacheLock)
        {
            if (Cache.TryGetValue(targetPath, out var cached))
                return cached;
        }

        var result = LoadIcon(targetPath);

        if (result is not null)
        {
            lock (CacheLock)
            {
                Cache[targetPath] = result;
            }
        }

        return result;
    }

    /// <summary>
    /// Icon for a RUNNING app, resolved by taskbar identity, not just by
    /// executable (v0.3.2 fix: apps hosted in msedgewebview2 /
    /// ApplicationFrameHost / svchost showed identical generic blue
    /// windows, and Muse never appeared with its own icon).
    /// Chain: (1) shell:AppsFolder\&lt;AUMID&gt; shell image,
    /// (2) the window's own icon (WM_GETICON / class icon — what the
    /// taskbar shows), (3) executable shell image, (4) matching Start
    /// Menu shortcut. Generic default icons are detected and rejected
    /// at every step; null means the caller shows a named initial tile
    /// — never an identical generic window.
    /// </summary>
    public static ImageSource? GetIconForRunningApp(
        string? aumid, IntPtr window, string? exePath, string name)
    {
        var cacheKey = "run:" + (aumid ?? exePath ?? name);
        lock (CacheLock)
        {
            if (Cache.TryGetValue(cacheKey, out var cached))
                return cached;
        }

        ImageSource? result = null;
        try
        {
            if (IsPlausibleAumid(aumid))
                result = NonGeneric(ShellImage($@"shell:AppsFolder\{aumid}"));

            result ??= NonGeneric(WindowIcon(window));

            if (result is null && exePath is not null && File.Exists(exePath))
            {
                var known = KnownAppsFolderPath(exePath);
                result = NonGeneric(known is not null ? ShellImage(known) : null)
                         ?? NonGeneric(ShellImage(exePath))
                         ?? NonGeneric(FileInfoIcon(exePath))
                         ?? NonGeneric(ExtractedIcon(exePath));
            }

            if (result is null && exePath is not null)
            {
                var shortcut = FindStartMenuShortcut(exePath);
                if (shortcut is not null)
                    result = NonGeneric(ShellImage(shortcut));
            }
        }
        catch
        {
            result = null;
        }

        if (result is not null)
        {
            lock (CacheLock)
            {
                Cache[cacheKey] = result;
            }
        }

        return result;
    }

    private static ImageSource? WindowIcon(IntPtr window)
    {
        if (window == IntPtr.Zero)
            return null;
        var handle = NativeMethods.GetWindowIconHandle(window);
        if (handle == IntPtr.Zero)
            return null;
        try
        {
            // HICON owned by the window/class — copy it, never destroy it.
            var source = Imaging.CreateBitmapSourceFromHIcon(
                handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------- generic-icon filter

    private static string? _genericIconHash;
    private static bool _genericHashComputed;

    /// <summary>Returns the icon, or null if it is the generic default.</summary>
    private static ImageSource? NonGeneric(ImageSource? icon) =>
        icon is not null && !IsGenericIcon(icon) ? icon : null;

    private static bool IsGenericIcon(ImageSource icon)
    {
        var generic = GenericIconHash();
        if (generic is null)
            return false; // cannot tell; keep the icon rather than a tile
        var hash = NormalizedHash(icon);
        return hash is not null && hash == generic;
    }

    /// <summary>
    /// Hash of the shell's generic ".exe with no icon" image, obtained
    /// via SHGetFileInfo + SHGFI_USEFILEATTRIBUTES on a nonexistent exe.
    /// </summary>
    private static string? GenericIconHash()
    {
        lock (CacheLock)
        {
            if (_genericHashComputed)
                return _genericIconHash;
            _genericHashComputed = true;
        }

        string? hash = null;
        var info = new NativeMethods.ShFileInfo();
        var result = NativeMethods.SHGetFileInfo(
            @"C:\__liquiddock_no_such_app__.exe",
            NativeMethods.FileAttributeNormal,
            ref info,
            (uint)Marshal.SizeOf<NativeMethods.ShFileInfo>(),
            NativeMethods.ShgfiIcon | NativeMethods.ShgfiLargeIcon |
            NativeMethods.ShgfiUseFileAttributes);
        if (result != IntPtr.Zero && info.Icon != IntPtr.Zero)
        {
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                hash = NormalizedHash(source);
            }
            catch
            {
                hash = null;
            }
            finally
            {
                NativeMethods.DestroyIcon(info.Icon);
            }
        }

        lock (CacheLock)
        {
            _genericIconHash = hash;
        }

        return hash;
    }

    /// <summary>
    /// Size-independent pixel hash: normalize to 32×32 BGRA, then hash
    /// the bytes. Lets a 256px shell generic match the 32px reference.
    /// </summary>
    private static string? NormalizedHash(ImageSource source)
    {
        try
        {
            if (source is not BitmapSource bitmap || bitmap.PixelWidth <= 0)
                return null;

            BitmapSource normalized = bitmap;
            if (bitmap.PixelWidth != 32 || bitmap.PixelHeight != 32)
            {
                normalized = new TransformedBitmap(bitmap, new ScaleTransform(
                    32.0 / bitmap.PixelWidth, 32.0 / bitmap.PixelHeight));
            }

            var converted = new FormatConvertedBitmap(
                normalized, PixelFormats.Bgra32, null, 0);
            var stride = 32 * 4;
            var pixels = new byte[stride * 32];
            converted.CopyPixels(pixels, stride, 0);
            return Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(pixels));
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------- Start Menu shortcut match

    private static List<(string Shortcut, string? Target)>? _shortcutIndex;
    private static DateTime _shortcutIndexBuiltUtc = DateTime.MinValue;

    private static string? FindStartMenuShortcut(string exePath)
    {
        try
        {
            lock (CacheLock)
            {
                if (_shortcutIndex is null ||
                    DateTime.UtcNow - _shortcutIndexBuiltUtc > TimeSpan.FromMinutes(5))
                {
                    _shortcutIndex = BuildShortcutIndex();
                    _shortcutIndexBuiltUtc = DateTime.UtcNow;
                }
            }

            foreach (var (shortcut, target) in _shortcutIndex)
            {
                if (target is not null &&
                    target.Equals(exePath, StringComparison.OrdinalIgnoreCase))
                    return shortcut;
            }
        }
        catch
        {
            // Shortcut matching is a last resort; failure is fine.
        }

        return null;
    }

    private static List<(string Shortcut, string? Target)> BuildShortcutIndex()
    {
        var index = new List<(string, string?)>();
        foreach (var root in StartMenuService.GetProgramsFolders())
        {
            if (!Directory.Exists(root))
                continue;
            try
            {
                foreach (var shortcut in Directory.EnumerateFiles(
                             root, "*.lnk", SearchOption.AllDirectories))
                {
                    index.Add((shortcut, ResolveShortcut(shortcut)));
                }
            }
            catch
            {
                // Unreadable folder; skip.
            }
        }

        return index;
    }

    private static ImageSource? LoadIcon(string targetPath)
    {
        try
        {
            // Known URI / alias-stub targets → real Store-app icons.
            var known = KnownAppsFolderPath(targetPath);
            if (known is not null)
            {
                var fromAppsFolder = ShellImage(known);
                if (fromAppsFolder is not null)
                    return fromAppsFolder;
            }

            if (targetPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                return ShellImage(targetPath);

            if (!File.Exists(targetPath))
                return null;

            // Shortcuts: icon of the resolved target (or the shortcut's
            // own icon location), never the generic .lnk glyph.
            if (targetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var resolved = ResolveShortcut(targetPath);
                if (resolved is not null)
                {
                    var knownResolved = KnownAppsFolderPath(resolved);
                    var icon = (knownResolved is not null ? ShellImage(knownResolved) : null)
                               ?? ShellImage(resolved)
                               ?? ShellImage(targetPath);
                    if (icon is not null)
                        return icon;
                }
            }

            // Generic defaults are rejected here too: a named initial
            // tile beats an identical blue generic window.
            return NonGeneric(ShellImage(targetPath))
                   ?? NonGeneric(FileInfoIcon(targetPath))
                   ?? NonGeneric(ExtractedIcon(targetPath));
        }
        catch
        {
            return null;
        }
    }

    private static string? KnownAppsFolderPath(string targetPath)
    {
        if (targetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            return $@"shell:AppsFolder\{SettingsAumid}";

        var fileName = Path.GetFileName(targetPath);
        var inWindowsApps = targetPath.Contains(
            @"\Microsoft\WindowsApps\", StringComparison.OrdinalIgnoreCase);
        if (inWindowsApps && fileName.Equals("wt.exe", StringComparison.OrdinalIgnoreCase))
            return $@"shell:AppsFolder\{TerminalAumid}";
        if (inWindowsApps && fileName.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase))
            return $@"shell:AppsFolder\{NotepadAumid}";
        if (fileName.Equals("WindowsTerminal.exe", StringComparison.OrdinalIgnoreCase))
            return $@"shell:AppsFolder\{TerminalAumid}";
        if (fileName.Equals("SystemSettings.exe", StringComparison.OrdinalIgnoreCase))
            return $@"shell:AppsFolder\{SettingsAumid}";
        return null;
    }

    // ------------------------------------------------------ shell image API

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        // Vtable order matters: BindToHandler, GetParent, GetDisplayName…
        [PreserveSig]
        int BindToHandler(IntPtr bindContext, ref Guid handlerId, ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out object? result);

        [PreserveSig]
        int GetParent([MarshalAs(UnmanagedType.Interface)] out IShellItem? parent);

        [PreserveSig]
        int GetDisplayName(uint sigdnName, out IntPtr name);
    }

    private const uint SigdnNormalDisplay = 0x00000000;

    /// <summary>
    /// Display name of a shell parsing path (e.g.
    /// shell:AppsFolder\&lt;AUMID&gt; → "Muse", "WhatsApp"), or null.
    /// </summary>
    public static string? GetShellDisplayName(string parsingPath)
    {
        object? item = null;
        var namePtr = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(parsingPath, IntPtr.Zero, ref iid, out var shellItem);
            item = shellItem;
            if (shellItem.GetDisplayName(SigdnNormalDisplay, out namePtr) != 0 ||
                namePtr == IntPtr.Zero)
                return null;
            var name = Marshal.PtrToStringUni(namePtr)?.Trim();
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (namePtr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(namePtr);
            if (item is not null && Marshal.IsComObject(item))
                Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>AppsFolder display name for an AUMID, cached; null if unknown.</summary>
    public static string? GetAppDisplayName(string aumid)
    {
        lock (CacheLock)
        {
            if (AppNameCache.TryGetValue(aumid, out var cached))
                return cached;
        }

        var name = IsPlausibleAumid(aumid)
            ? GetShellDisplayName($@"shell:AppsFolder\{aumid}")
            : null;
        // AppsFolder echoes the AUMID itself for unknown apps; that is
        // not a display name.
        if (name is not null && name.Equals(aumid, StringComparison.OrdinalIgnoreCase))
            name = null;

        if (name is not null)
        {
            lock (CacheLock)
            {
                AppNameCache[aumid] = name;
            }
        }

        return name;
    }

    private static readonly Dictionary<string, string> AppNameCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// AUMIDs are like "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App" or
    /// "Microsoft.AutoGenerated.{guid}". Reject anything path-like so a
    /// stray property value can never become a parsing path.
    /// </summary>
    public static bool IsPlausibleAumid(string? aumid) =>
        !string.IsNullOrWhiteSpace(aumid) &&
        aumid.Length <= 256 &&
        !aumid.Contains('\\') && !aumid.Contains('/') &&
        !aumid.Contains(':');

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(
            [In] ShellSize size,
            [In] int flags,
            out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellSize
    {
        public int Cx;
        public int Cy;
    }

    private const int SiigbfBiggerSizeOk = 0x1;
    private const int SiigbfIconOnly = 0x4;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string path,
        IntPtr bindContext,
        [In] ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem shellItem);

    private static ImageSource? ShellImage(string parsingPath)
    {
        object? item = null;
        var bitmap = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(parsingPath, IntPtr.Zero, ref iid, out var shellItem);
            item = shellItem;
            if (shellItem is not IShellItemImageFactory factory)
                return null;

            // 256px source, downscaled by WPF — crisp at 200% DPI and
            // under magnification.
            var hr = factory.GetImage(
                new ShellSize { Cx = 256, Cy = 256 },
                SiigbfBiggerSizeOk | SiigbfIconOnly,
                out bitmap);
            if (hr != 0 || bitmap == IntPtr.Zero)
                return null;

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                bitmap, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (bitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(bitmap);
            if (item is not null && Marshal.IsComObject(item))
                Marshal.ReleaseComObject(item);
        }
    }

    private static ImageSource? FileInfoIcon(string path)
    {
        var info = new NativeMethods.ShFileInfo();
        var result = NativeMethods.SHGetFileInfo(
            path,
            NativeMethods.FileAttributeNormal,
            ref info,
            (uint)Marshal.SizeOf<NativeMethods.ShFileInfo>(),
            NativeMethods.ShgfiIcon | NativeMethods.ShgfiLargeIcon);
        if (result == IntPtr.Zero || info.Icon == IntPtr.Zero)
            return null;
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            NativeMethods.DestroyIcon(info.Icon);
        }
    }

    private static ImageSource? ExtractedIcon(string path)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null)
                return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }

    // ---------------------------------------------------- shortcut resolving

    /// <summary>
    /// Resolves a .lnk to its target path (cached). Null when the shortcut
    /// is unreadable or points nowhere.
    /// </summary>
    public static string? ResolveShortcut(string shortcutPath)
    {
        lock (CacheLock)
        {
            if (ShortcutTargetCache.TryGetValue(shortcutPath, out var cached))
                return cached;
        }

        string? result = null;
        object? linkObject = null;
        try
        {
            var shellLinkType = Type.GetTypeFromCLSID(
                new Guid("00021401-0000-0000-C000-000000000046")); // ShellLink
            if (shellLinkType is not null)
            {
                linkObject = Activator.CreateInstance(shellLinkType);
                if (linkObject is IPersistFile persistFile &&
                    linkObject is IShellLinkW shellLink)
                {
                    persistFile.Load(shortcutPath, 0 /* STGM_READ */);
                    var builder = new StringBuilder(1024);
                    var findData = new Win32FindData();
                    shellLink.GetPath(builder, builder.Capacity, ref findData, 0);
                    var target = builder.ToString();
                    if (!string.IsNullOrWhiteSpace(target))
                        result = target;
                }
            }
        }
        catch
        {
            result = null;
        }
        finally
        {
            if (linkObject is not null && Marshal.IsComObject(linkObject))
                Marshal.ReleaseComObject(linkObject);
        }

        if (result is not null)
        {
            lock (CacheLock)
            {
                ShortcutTargetCache[shortcutPath] = result;
            }
        }

        return result;
    }

    /// <summary>
    /// The real executable behind a launch target (shortcut resolved),
    /// or null for URIs / missing files. Used for pin de-duplication and
    /// matching pins to running apps.
    /// </summary>
    public static string? ResolveExecutable(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath) ||
            targetPath.Contains(':') && !Path.IsPathFullyQualified(targetPath))
            return null;

        var path = targetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? ResolveShortcut(targetPath) ?? targetPath
            : targetPath;
        return File.Exists(path) ? path : null;
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile,
            int cchMaxPath,
            ref Win32FindData pfd,
            uint fFlags);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([In, MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([In, MarshalAs(UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
        void SaveCompleted([In, MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([Out, MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindData
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint Reserved0;
        public uint Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string FileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string AlternateFileName;
    }
}

using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace LiquidDock.Services;

/// <summary>
/// The documented Win32 calls LiquidDock uses. Everything here operates on
/// LiquidDock's own window or reads window state — no hooking, no
/// injection, no undocumented shell internals.
/// </summary>
internal static class NativeMethods
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExAppWindow = 0x00040000;
    private const int WsExNoActivate = 0x08000000;
    public const int WsExToolWindowStyle = WsExToolWindow;
    public const int WsExAppWindowStyle = WsExAppWindow;
    public const int WsExNoActivateStyle = WsExNoActivate;

    [DllImport("user32.dll")]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public static int GetExStyle(IntPtr hWnd) => GetWindowLong(hWnd, GwlExStyle);

    /// <summary>Keep the dock out of the taskbar and Alt-Tab.</summary>
    public static void MakeToolWindow(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        var style = GetWindowLong(handle, GwlExStyle);
        style = (style | WsExToolWindow) & ~WsExAppWindow;
        SetWindowLong(handle, GwlExStyle, style);
    }

    // ---- Capture exclusion (real backdrop blur, v0.5) ----

    private const uint WdaExcludeFromCapture = 0x00000011;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);

    /// <summary>
    /// Exclude LiquidDock's own window from screen capture so the
    /// backdrop engine photographs what is BEHIND the pill, never the
    /// pill itself (no feedback loop). Documented API, Windows 10
    /// version 2004+. Side effect, disclosed in Settings/README: the
    /// window is also invisible in screenshots and screen recordings
    /// while the backdrop is enabled. Returns false on older Windows —
    /// callers then fall back to clear glass with no capture at all.
    /// </summary>
    public static bool ExcludeFromCapture(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            return handle != IntPtr.Zero &&
                   SetWindowDisplayAffinity(handle, WdaExcludeFromCapture);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Restore normal capture visibility (backdrop disabled).</summary>
    public static void IncludeInCapture(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
                SetWindowDisplayAffinity(handle, 0); // WDA_NONE
        }
        catch
        {
            // Best effort; a failed restore only affects screenshots.
        }
    }

    // ---- Cursor position (for auto-hide) ----

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out Point point);

    // ---- Window enumeration / foreground ----

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumChildWindows(
        IntPtr hWndParent, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    public const uint GwOwner = 4;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(IntPtr hWnd, int cmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    public const int SwRestore = 9;
    public const uint WmClose = 0x0010;

    // ---- Window / monitor geometry (physical pixels) ----

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(
        IntPtr hWnd, int attribute, out Rect value, int valueSize);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(
        IntPtr hWnd, int attribute, out int value, int valueSize);

    public const int DwmwaExtendedFrameBounds = 9;
    public const int DwmwaCloaked = 14;

    /// <summary>Visible frame bounds (excludes invisible resize borders).</summary>
    public static bool TryGetFrameRect(IntPtr hWnd, out Rect rect)
    {
        rect = default;
        try
        {
            if (DwmGetWindowAttribute(hWnd, DwmwaExtendedFrameBounds, out rect,
                    Marshal.SizeOf<Rect>()) == 0 && rect.Width > 0)
                return true;
        }
        catch
        {
            // Fall through to GetWindowRect.
        }

        return GetWindowRect(hWnd, out rect);
    }

    public static bool IsCloaked(IntPtr hWnd)
    {
        try
        {
            return DwmGetWindowAttribute(hWnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0
                   && cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo info);

    public const uint MonitorDefaultToNearest = 2;

    public static bool TryGetMonitorRects(IntPtr hWnd, out Rect monitor, out Rect work)
    {
        monitor = default;
        work = default;
        var handle = MonitorFromWindow(hWnd, MonitorDefaultToNearest);
        if (handle == IntPtr.Zero)
            return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(handle, ref info))
            return false;
        monitor = info.Monitor;
        work = info.Work;
        return true;
    }

    // ---- Fullscreen / presentation state ----

    // QUERY_USER_NOTIFICATION_STATE values.
    public const int QunsNotPresent = 1;
    public const int QunsBusy = 2;
    public const int QunsRunningD3dFullScreen = 3;
    public const int QunsPresentationMode = 4;
    public const int QunsAcceptsNotifications = 5;
    public const int QunsQuietTime = 6;
    public const int QunsApp = 7;

    [DllImport("shell32.dll")]
    public static extern int SHQueryUserNotificationState(out int state);

    // ---- Process image path ----

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(
        IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    public static string? GetProcessImagePath(uint processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
            return null;
        try
        {
            var builder = new StringBuilder(1024);
            var size = (uint)builder.Capacity;
            return QueryFullProcessImageName(handle, 0, builder, ref size)
                ? builder.ToString()
                : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    // ---- Shell icons ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    public const uint ShgfiIcon = 0x100;
    public const uint ShgfiLargeIcon = 0x0;
    public const uint ShgfiUseFileAttributes = 0x10;
    public const uint FileAttributeNormal = 0x80;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(
        string path, uint fileAttributes, ref ShFileInfo info, uint infoSize, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr hObject);

    // ---- Taskbar geometry (dock must not cover a floating taskbar) ----

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    /// <summary>
    /// Physical-pixel rect of the primary taskbar (Shell_TrayWnd), or null
    /// when there is none / it is not visible. A floating (Windhawk-style)
    /// or auto-hide-revealed taskbar does not shrink the work area, so
    /// work-area anchoring alone puts the dock on top of it — callers
    /// must also respect this rect.
    /// </summary>
    public static Rect? GetTaskbarRect()
    {
        try
        {
            var taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar))
                return null;
            return GetWindowRect(taskbar, out var rect) && rect.Width > 0 && rect.Height > 0
                ? rect
                : null;
        }
        catch
        {
            return null;
        }
    }

    // ---- Window icon (WM_GETICON / class icon) ----

    private const uint WmGetIcon = 0x007F;
    private const int IconSmall = 0;
    private const int IconBig = 1;
    private const int IconSmall2 = 2;
    private const uint SmtoAbortIfHung = 0x0002;
    private const int GclpHIcon = -14;
    private const int GclpHIconSm = -34;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetClassLongW")]
    private static extern uint GetClassLong32(IntPtr hWnd, int index);

    private static IntPtr GetClassLongPtr(IntPtr hWnd, int index) =>
        IntPtr.Size == 8
            ? GetClassLongPtr64(hWnd, index)
            : new IntPtr(GetClassLong32(hWnd, index));

    /// <summary>
    /// The icon the window itself advertises — the same one the taskbar
    /// shows. This is the identity that matters for apps hosted inside a
    /// generic host process (WebView2, ApplicationFrameHost): the host
    /// exe's icon is a generic blue window, the window's icon is the
    /// app's. The returned HICON is owned by the window/class; do NOT
    /// DestroyIcon it. Zero when the window has no icon.
    /// </summary>
    public static IntPtr GetWindowIconHandle(IntPtr hWnd)
    {
        try
        {
            foreach (var which in new[] { IconBig, IconSmall2, IconSmall })
            {
                // Timeout + abort-if-hung: a wedged app must never stall
                // the dock's refresh loop.
                if (SendMessageTimeout(hWnd, WmGetIcon, new IntPtr(which), IntPtr.Zero,
                        SmtoAbortIfHung, 100, out var icon) != IntPtr.Zero &&
                    icon != IntPtr.Zero)
                    return icon;
            }

            var classIcon = GetClassLongPtr(hWnd, GclpHIcon);
            if (classIcon != IntPtr.Zero)
                return classIcon;
            return GetClassLongPtr(hWnd, GclpHIconSm);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    // ---- Window AppUserModelID (taskbar identity) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    // PROPVARIANT: vt + 3 reserved ushorts + union (16 bytes on x64).
    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(8)] public IntPtr PointerValue;
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")] // IID_IPropertyStore
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(
        IntPtr hWnd, ref Guid iid, out IPropertyStore propertyStore);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    private const ushort VtLpwstr = 31;
    private const ushort VtBstr = 8;

    /// <summary>
    /// The window's AppUserModelID (PKEY_AppUserModel_ID,
    /// {9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3},5) — the identity the
    /// taskbar groups by. Resolves Store apps and WebView2-hosted apps
    /// (e.g. Muse) to shell:AppsFolder\&lt;AUMID&gt; for their real
    /// name and icon. Null when the window carries no AUMID.
    /// </summary>
    public static string? GetWindowAppUserModelId(IntPtr hWnd)
    {
        IPropertyStore? store = null;
        var variant = new PropVariant();
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hWnd, ref iid, out store) != 0 || store is null)
                return null;

            var key = new PropertyKey
            {
                FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
                PropertyId = 5, // PKEY_AppUserModel_ID
            };
            if (store.GetValue(ref key, out variant) != 0)
                return null;
            if (variant.Vt is not (VtLpwstr or VtBstr) || variant.PointerValue == IntPtr.Zero)
                return null;

            var aumid = Marshal.PtrToStringUni(variant.PointerValue)?.Trim();
            return string.IsNullOrWhiteSpace(aumid) ? null : aumid;
        }
        catch
        {
            return null;
        }
        finally
        {
            try { PropVariantClear(ref variant); } catch { /* best effort */ }
            if (store is not null && Marshal.IsComObject(store))
                Marshal.ReleaseComObject(store);
        }
    }

    // ---- Parent process (host → real app) ----

    private const uint Th32csSnapProcess = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    /// <summary>pid → parent pid snapshot of all processes (one call).</summary>
    public static Dictionary<uint, uint> GetParentProcessMap()
    {
        var map = new Dictionary<uint, uint>();
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
            return map;
        try
        {
            var entry = new ProcessEntry32
            {
                Size = (uint)Marshal.SizeOf<ProcessEntry32>(),
                ExeFile = string.Empty,
            };
            if (!Process32First(snapshot, ref entry))
                return map;
            do
            {
                if (entry.ProcessId != 0)
                    map[entry.ProcessId] = entry.ParentProcessId;
                entry.Size = (uint)Marshal.SizeOf<ProcessEntry32>();
            } while (Process32Next(snapshot, ref entry));
        }
        catch
        {
            // Partial map is still useful.
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return map;
    }
}

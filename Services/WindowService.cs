using System.Diagnostics;
using System.Text;
using LiquidDock.Models;

namespace LiquidDock.Services;

/// <summary>
/// One running app with a visible window, identified by taskbar
/// identity (AUMID first, then executable) — not by host process.
/// </summary>
public sealed record RunningApp(
    string Key,
    string Name,
    string? ExePath,
    string ProcessName,
    IntPtr Window,
    bool IsMinimized,
    string? Aumid = null,
    string Title = "");

/// <summary>What the foreground window means for dock visibility.</summary>
public sealed record ForegroundState(
    bool IsFullscreen,
    bool IsMaximized,
    bool IsStartOrSearch,
    bool IsOwnWindow,
    bool IsDesktop);

/// <summary>
/// Launching, focusing, running-app enumeration and foreground-state
/// detection using documented Win32 APIs. LiquidDock never injects into
/// or modifies other processes; it only reads window state.
/// </summary>
public static class WindowService
{
    // Shell/host surfaces that are never "apps" in the dock, even though
    // they own top-level windows. (v0.3.1 let svchost/ShellHost through,
    // which rendered as identical generic blue-window icons.)
    private static readonly HashSet<string> ExcludedProcesses =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "StartMenuExperienceHost", "SearchHost", "ShellExperienceHost",
            "ShellHost", "TextInputHost", "LockApp", "LogonUI", "dwm",
            "csrss", "svchost", "RuntimeBroker", "dllhost",
            "backgroundTaskHost", "conhost", "consent", "OpenWith",
            "PickerHost", "SystemSettingsBroker", "MusNotification",
            "SecurityHealthSystray", "ctfmon", "sihost", "taskhostw",
            "fontdrvhost", "WmiPrvSE", "spoolsv",
        };

    // Host processes that CAN represent a real app: the window's AUMID,
    // title, window icon, hosted child or parent process identifies the
    // actual app (Muse inside msedgewebview2, Store apps inside
    // ApplicationFrameHost). Unresolved hosts are excluded.
    private static readonly HashSet<string> HostProcesses =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "ApplicationFrameHost", "msedgewebview2",
        };

    // Titles that identify the host itself, not an app inside it.
    private static readonly HashSet<string> HostTitles =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft Edge WebView2", "WebView2", "Windows Input Experience",
            "Microsoft Text Input Application", "Shell Handwriting Canvas",
        };

    private static readonly HashSet<string> ExcludedClasses =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW",
            "Windows.UI.Core.CoreWindow", "NotifyIconOverflowWindow",
            "Shell_InputSwitchTopLevelWindow", "XamlExplorerHostIslandWindow",
            "TaskListThumbnailWnd", "MSTaskListWClass",
            "Windows.Internal.Shell.TabProxyWindow",
        };

    // ------------------------------------------------------------ launching

    public static void OpenOrFocus(PinnedApp app)
    {
        if (TryFocusExistingWindow(app.EffectiveProcessName))
            return;
        Launch(app.TargetPath, app.Arguments);
    }

    public static void Launch(string targetPath, string? arguments = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return;

        try
        {
            // UseShellExecute handles .exe, .lnk and URIs (ms-settings:)
            // uniformly through the Windows shell.
            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = true,
            });
        }
        catch
        {
            // Missing target / blocked launch: fail quietly, dock stays up.
        }
    }

    public static void FocusWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero || !NativeMethods.IsWindow(hWnd))
            return;
        if (NativeMethods.IsIconic(hWnd))
            NativeMethods.ShowWindow(hWnd, NativeMethods.SwRestore);
        NativeMethods.BringWindowToTop(hWnd);
        NativeMethods.SetForegroundWindow(hWnd);
    }

    public static void CloseWindow(IntPtr hWnd)
    {
        if (hWnd != IntPtr.Zero && NativeMethods.IsWindow(hWnd))
            NativeMethods.PostMessage(hWnd, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    public static bool TryFocusExistingWindow(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return false;

        foreach (var app in EnumerateRunningApps())
        {
            if (string.Equals(app.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
            {
                FocusWindow(app.Window);
                return true;
            }
        }

        return false;
    }

    // --------------------------------------------------------- running apps

    /// <summary>
    /// Top-level app windows grouped by taskbar identity (AUMID first,
    /// then executable), macOS-dock style. Filters tool/no-activate
    /// windows, cloaked (virtual-desktop) windows, owned dialogs, tiny
    /// windows and shell surfaces. Store apps hosted by
    /// ApplicationFrameHost and WebView2-hosted apps (e.g. Muse) are
    /// resolved to the real app via window AUMID, hosted child process,
    /// parent process and window title; unresolved hosts never appear
    /// as generic icons. Minimized windows still count as running.
    /// </summary>
    public static List<RunningApp> EnumerateRunningApps()
    {
        var ownPid = (uint)Environment.ProcessId;
        var byKey = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
        var processInfo = new Dictionary<uint, (string Name, string? ExePath)>();
        var parentMap = NativeMethods.GetParentProcessMap();

        (string Name, string? ExePath) InfoFor(uint pid)
        {
            if (processInfo.TryGetValue(pid, out var cached))
                return cached;
            var exePath = NativeMethods.GetProcessImagePath(pid);
            var name = exePath is not null
                ? Path.GetFileNameWithoutExtension(exePath)
                : SafeProcessName(pid);
            var info = (name, exePath);
            processInfo[pid] = info;
            return info;
        }

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            try
            {
                if (!IsAppWindow(hWnd))
                    return true;

                NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
                if (pid == 0 || pid == ownPid)
                    return true;

                var (processName, exePath) = InfoFor(pid);
                if (ExcludedProcesses.Contains(processName))
                    return true;

                var title = GetTitle(hWnd).Trim();
                var aumid = NativeMethods.GetWindowAppUserModelId(hWnd);
                if (!IconService.IsPlausibleAumid(aumid))
                    aumid = null;

                if (HostProcesses.Contains(processName))
                {
                    // Resolve the real app inside the host. Order:
                    // hosted child process (ApplicationFrameHost),
                    // child-window AUMID, parent process (WebView2's
                    // parent is the app that embedded it, e.g. Muse).
                    var childPid = FindHostedAppPid(hWnd, pid);
                    if (childPid != 0)
                    {
                        var (childName, childExe) = InfoFor(childPid);
                        if (!ExcludedProcesses.Contains(childName) &&
                            !HostProcesses.Contains(childName))
                        {
                            processName = childName;
                            exePath = childExe;
                        }
                    }

                    aumid ??= FindChildAumid(hWnd);

                    if (HostProcesses.Contains(processName) &&
                        parentMap.TryGetValue(pid, out var parentPid) &&
                        parentPid != 0 && parentPid != ownPid)
                    {
                        var (parentName, parentExe) = InfoFor(parentPid);
                        if (!ExcludedProcesses.Contains(parentName) &&
                            !HostProcesses.Contains(parentName) &&
                            !parentName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
                        {
                            processName = parentName;
                            exePath = parentExe;
                        }
                    }

                    if (HostProcesses.Contains(processName))
                    {
                        // Still just a host. Keep it only when the
                        // window itself identifies an app (AUMID or a
                        // meaningful title, e.g. "Muse"); otherwise it
                        // would be a nameless generic icon — drop it.
                        var titleIdentifiesApp =
                            title.Length > 0 && !HostTitles.Contains(title) &&
                            !title.Equals(processName, StringComparison.OrdinalIgnoreCase);
                        if (aumid is null && !titleIdentifiesApp)
                            return true;
                        // Identity comes from AUMID/title/window icon,
                        // not the host exe (generic icon, wrong name).
                        exePath = null;
                    }
                }

                if (title.Length == 0 && aumid is null &&
                    HostProcesses.Contains(processName))
                    return true;

                var name = DisplayName(aumid, exePath, processName, title);
                var key = aumid is not null
                    ? "aumid:" + aumid
                    : exePath ?? (processName + "|" + name);
                var minimized = NativeMethods.IsIconic(hWnd);

                if (byKey.TryGetValue(key, out var existing))
                {
                    // Prefer a non-minimized window as the focus target.
                    if (existing.IsMinimized && !minimized)
                        byKey[key] = existing with { Window = hWnd, IsMinimized = false };
                    return true;
                }

                byKey[key] = new RunningApp(
                    key, name, exePath, processName, hWnd, minimized, aumid, title);
            }
            catch
            {
                // Window vanished mid-enumeration; skip it.
            }

            return true;
        }, IntPtr.Zero);

        return byKey.Values
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsAppWindow(IntPtr hWnd)
    {
        if (!NativeMethods.IsWindowVisible(hWnd) && !NativeMethods.IsIconic(hWnd))
            return false;
        if (NativeMethods.GetWindow(hWnd, NativeMethods.GwOwner) != IntPtr.Zero)
            return false; // owned dialog/popup, not a top-level app window

        var exStyle = NativeMethods.GetExStyle(hWnd);
        var isAppWindow = (exStyle & NativeMethods.WsExAppWindowStyle) != 0;
        if ((exStyle & NativeMethods.WsExToolWindowStyle) != 0 && !isAppWindow)
            return false;
        if ((exStyle & NativeMethods.WsExNoActivateStyle) != 0 && !isAppWindow)
            return false; // overlays / input surfaces, not apps

        if (NativeMethods.IsCloaked(hWnd))
            return false; // on another virtual desktop / suspended UWP

        var className = GetClassName(hWnd);
        if (ExcludedClasses.Contains(className))
            return false;

        // Tiny windows are helpers/placeholders, not app windows.
        // (Minimized windows report a tiny rect too, so exempt them.)
        if (!NativeMethods.IsIconic(hWnd) &&
            NativeMethods.TryGetFrameRect(hWnd, out var rect) &&
            (rect.Width < 80 || rect.Height < 40))
            return false;

        return true;
    }

    private static uint FindHostedAppPid(IntPtr frameWindow, uint framePid)
    {
        var found = 0u;
        NativeMethods.EnumChildWindows(frameWindow, (child, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(child, out var childPid);
            if (childPid != 0 && childPid != framePid)
            {
                found = childPid;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string? FindChildAumid(IntPtr frameWindow)
    {
        string? found = null;
        NativeMethods.EnumChildWindows(frameWindow, (child, _) =>
        {
            var aumid = NativeMethods.GetWindowAppUserModelId(child);
            if (IconService.IsPlausibleAumid(aumid))
            {
                found = aumid;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// Real app name, in order: AppsFolder display name for the AUMID,
    /// executable FileDescription/ProductName, cleaned window title
    /// (the identity for host-process apps), process name.
    /// </summary>
    private static string DisplayName(
        string? aumid, string? exePath, string processName, string title)
    {
        if (aumid is not null)
        {
            var appName = IconService.GetAppDisplayName(aumid);
            if (!string.IsNullOrWhiteSpace(appName))
                return appName;
        }

        if (exePath is not null)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                foreach (var candidate in new[] { info.FileDescription, info.ProductName })
                {
                    var description = candidate?.Trim();
                    if (!string.IsNullOrWhiteSpace(description) &&
                        !description.Equals(processName, StringComparison.OrdinalIgnoreCase) &&
                        !HostTitles.Contains(description))
                        return description;
                }
            }
            catch
            {
                // Fall through to title / process name.
            }
        }

        var cleanedTitle = CleanTitle(title);
        if (cleanedTitle.Length > 0 && !HostTitles.Contains(cleanedTitle))
            return cleanedTitle;

        return string.IsNullOrWhiteSpace(processName) ? "App" : processName;
    }

    /// <summary>
    /// "Document - App Name" → "App Name" only when the tail looks like
    /// an app name (short, no path separators); otherwise the title as-is,
    /// capped for tooltip sanity.
    /// </summary>
    private static string CleanTitle(string title)
    {
        var cleaned = title.Trim();
        var separator = cleaned.LastIndexOf(" - ", StringComparison.Ordinal);
        if (separator > 0)
        {
            var tail = cleaned[(separator + 3)..].Trim();
            if (tail.Length is > 0 and <= 40 &&
                !tail.Contains('\\') && !tail.Contains('/'))
                cleaned = tail;
        }

        return cleaned.Length <= 60 ? cleaned : cleaned[..60].TrimEnd() + "…";
    }

    private static string SafeProcessName(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string GetTitle(IntPtr hWnd)
    {
        var length = NativeMethods.GetWindowTextLength(hWnd);
        if (length <= 0)
            return string.Empty;
        var builder = new StringBuilder(length + 1);
        NativeMethods.GetWindowText(hWnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string GetClassName(IntPtr hWnd)
    {
        var builder = new StringBuilder(256);
        NativeMethods.GetClassName(hWnd, builder, builder.Capacity);
        return builder.ToString();
    }

    // ------------------------------------------------------ foreground state

    /// <summary>
    /// Classifies the foreground window for dock visibility:
    /// fullscreen (shell notification state OR window covering the whole
    /// monitor), maximized, Start/Search open, our own window, desktop.
    /// </summary>
    public static ForegroundState GetForegroundState()
    {
        var ownPid = (uint)Environment.ProcessId;

        // Shell-level signal: D3D fullscreen game, presentation mode, or
        // "busy" (fullscreen app suppressing notifications).
        var shellFullscreen = false;
        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
            {
                shellFullscreen = state is NativeMethods.QunsRunningD3dFullScreen
                    or NativeMethods.QunsPresentationMode
                    or NativeMethods.QunsBusy;
            }
        }
        catch
        {
            // Geometry check below still applies.
        }

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return new ForegroundState(shellFullscreen, false, false, false, true);

        NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        if (pid == ownPid)
            return new ForegroundState(false, false, false, true, false);

        var className = GetClassName(foreground);
        var exePath = NativeMethods.GetProcessImagePath(pid);
        var processName = exePath is not null
            ? Path.GetFileNameWithoutExtension(exePath)
            : SafeProcessName(pid);

        var isDesktop = className is "Progman" or "WorkerW" ||
                        (processName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                         className is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
        if (isDesktop)
            return new ForegroundState(shellFullscreen, false, false, false, true);

        var isStartOrSearch =
            processName is "StartMenuExperienceHost" or "SearchHost" ||
            (processName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) &&
             className.Equals("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase));
        if (isStartOrSearch)
            return new ForegroundState(shellFullscreen, false, true, false, false);

        var maximized = NativeMethods.IsZoomed(foreground);
        var coversMonitor = false;
        var coversWorkArea = false;
        var taskbarExists = false;
        if (NativeMethods.TryGetFrameRect(foreground, out var rect) &&
            NativeMethods.TryGetMonitorRects(foreground, out var monitor, out var work))
        {
            // 2px tolerance for borders/DPI rounding.
            coversMonitor =
                rect.Left <= monitor.Left + 2 && rect.Top <= monitor.Top + 2 &&
                rect.Right >= monitor.Right - 2 && rect.Bottom >= monitor.Bottom - 2;
            coversWorkArea =
                rect.Left <= work.Left + 2 && rect.Top <= work.Top + 2 &&
                rect.Right >= work.Right - 2 && rect.Bottom >= work.Bottom - 2;
            // Work area smaller than monitor means a taskbar exists; a
            // window covering the full monitor therefore covers it too.
            taskbarExists = work.Height < monitor.Height || work.Width < monitor.Width;
        }

        // A maximized window covers the work area but leaves the taskbar;
        // a fullscreen window covers the monitor itself. Borderless
        // fullscreen games may not report IsZoomed — geometry decides.
        var fullscreen = shellFullscreen || (coversMonitor && !maximized) ||
                         (coversMonitor && coversWorkArea && taskbarExists);
        return new ForegroundState(
            fullscreen,
            maximized || coversWorkArea,
            false,
            false,
            false);
    }
}

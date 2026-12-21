using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace LiquidDock.Services;

/// <summary>
/// "Start with Windows", only when the user turns it on.
/// Packaged (MSIX / Microsoft Store): the declared desktop:StartupTask
/// extension (TaskId "LiquidDockStartup" in Package.appxmanifest) via the
/// Windows.ApplicationModel.StartupTask API — the HKCU Run key is not
/// reliable inside the MSIX container. Unpackaged (zip/GitHub build):
/// the per-user HKCU Run key. No HKLM, no services, no scheduled tasks.
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LiquidDock";

    /// <summary>Must match desktop:StartupTask TaskId in Package.appxmanifest.</summary>
    public const string StartupTaskId = "LiquidDockStartup";

    private static bool? _isPackaged;

    /// <summary>True when running inside an MSIX package (Store install).</summary>
    public static bool IsPackaged => _isPackaged ??= DetectPackaged();

    private static bool DetectPackaged()
    {
        try
        {
            int length = 0;
            // APPMODEL_ERROR_NO_PACKAGE (15700) = unpackaged process.
            return GetCurrentPackageFullName(ref length, null) != 15700;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);

    public static bool IsEnabled()
    {
        if (IsPackaged)
        {
            try
            {
                var task = StartupTask.GetAsync(StartupTaskId).AsTask().GetAwaiter().GetResult();
                return task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) is string;
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        if (IsPackaged)
        {
            try
            {
                var task = StartupTask.GetAsync(StartupTaskId).AsTask().GetAwaiter().GetResult();
                if (enabled)
                {
                    // May return DisabledByUser if the user turned it off in
                    // Task Manager/Settings; Windows then requires the user
                    // to re-enable it there. Settings UI re-reads IsEnabled().
                    task.RequestEnableAsync().AsTask().GetAwaiter().GetResult();
                }
                else
                {
                    task.Disable();
                }
            }
            catch
            {
                // Best-effort; settings UI reflects reality by re-reading.
            }
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is null)
                return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(ValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Registry access is best-effort; settings UI reflects reality
            // by re-reading IsEnabled().
        }
    }
}

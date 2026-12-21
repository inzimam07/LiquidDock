using System.Windows;
using LiquidDock.Services;
using LiquidDock.Views;

namespace LiquidDock;

/// <summary>
/// Entry point: single-instance guard, settings load, dock + tray startup,
/// first-run welcome.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string MutexName = "LiquidDock.SingleInstance";
    private const string ShowEventName = "LiquidDock.ShowDock";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private DockWindow? _dock;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // Second launch: ask the running instance to show itself, then exit.
            try
            {
                using var signal = EventWaitHandle.OpenExisting(ShowEventName);
                signal.Set();
            }
            catch
            {
                // First instance is mid-startup; nothing else to do.
            }

            Shutdown();
            return;
        }

        var settingsService = new SettingsService();
        var settings = settingsService.Load();

        // Keep the HKCU Run entry in sync with the saved preference.
        if (settings.StartWithWindows != StartupService.IsEnabled())
            StartupService.SetEnabled(settings.StartWithWindows);

        _dock = new DockWindow(settingsService, settings);
        _dock.Show();

        // Listen for "show yourself" signals from later launches.
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _dock?.ShowDock()),
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);

        if (!settings.HasSeenWelcome)
        {
            var welcome = new WelcomeWindow(settings.Theme);
            welcome.ShowDialog();
            // Reading the welcome may have used up the launch grace;
            // restart it so the dock is still there to be seen (and
            // hovered) once the dialog closes.
            _dock.GrantShowGrace(12);
            settings.HasSeenWelcome = true;
            settingsService.Save(settings);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}

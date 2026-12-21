using System.Text.Json;
using System.Text.Json.Serialization;
using LiquidDock.Models;

namespace LiquidDock.Services;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON under
/// %AppData%\LiquidDock\settings.json — the only place LiquidDock writes
/// user data, so uninstalling is a clean delete.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string SettingsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LiquidDock");

    public string SettingsFilePath => Path.Combine(SettingsDirectory, "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings is not null)
                {
                    settings.Pins ??= new List<PinnedApp>();
                    if (Migrate(settings))
                        Save(settings);
                    return settings;
                }
            }
        }
        catch
        {
            // Corrupt or unreadable settings fall back to defaults rather
            // than crashing the dock.
        }

        // Fresh install: stamp the current style version so the one-time
        // migration does not fire on the next launch and overwrite choices
        // made during the first session. (AppSettings.StyleVersion itself
        // defaults to 0 so pre-v0.3 files without the field migrate.)
        var defaults = new AppSettings
        {
            StyleVersion = AppSettings.CurrentStyleVersion,
            Pins = DefaultPins.Detect(),
        };
        Save(defaults);
        return defaults;
    }

    /// <summary>One-time migrations; returns true when anything changed.</summary>
    private static bool Migrate(AppSettings settings)
    {
        var changed = false;

        if (settings.StyleVersion < AppSettings.CurrentStyleVersion)
        {
            // One-time reset to the v0.3 defaults (and, at StyleVersion
            // 5, the v0.4.1 clear-glass theme), replacing the
            // v0.1/v0.2 look that read as a dark slab over dark apps and
            // covered maximized windows: adaptive Auto theme, 40px icons,
            // hide over fullscreen / maximized apps, show running apps.
            // This covers three cases:
            //   StyleVersion 0 — file predates the field (v0.1/v0.2), or
            //     the field is absent; deserialization yields 0.
            //   StyleVersion 1–2 — early style generations.
            //   StyleVersion 3 — a v0.3.0 file. v0.3.0 shipped with the
            //     property defaulting to 3, so its migration never fired
            //     for upgraded installs and a re-saved file can still
            //     carry the old theme/icon size/legacy AutoHide under a
            //     "3" stamp; it must migrate once here too.
            // Pins, welcome state and startup preference are untouched.
            // Choices the user makes after this migration stick.
            if (settings.StyleVersion < 5)
                settings.Theme = DockTheme.Auto;
            // StyleVersion 6 (v0.5): real backdrop blur + refraction
            // defaults ON for existing installs too — it is the
            // material the user asked for; the Settings toggle turns
            // it off (e.g. to screenshot the dock, which is excluded
            // from capture while the backdrop is enabled).
            settings.BackdropBlurEnabled = true;
            if (settings.StyleVersion < 4)
            {
                // Pre-v0.3.1 files also get the behaviour defaults.
                // StyleVersion 4 (v0.3.1-v0.4.0) keeps the user's icon
                // size, pop and behaviour choices — v0.4.1 only resets
                // the theme to the new Auto-CLEAR glass, because the
                // old Auto light-mode body read as white plastic next
                // to a clear Windhawk liquid-glass taskbar.
                settings.IconSize = 40;
                settings.AutoHide = false; // legacy always-auto-hide: off
                settings.HideInFullscreen = true;
                settings.AutoHideOverMaximized = true;
                settings.ShowRunningApps = true;
            }
            settings.StyleVersion = AppSettings.CurrentStyleVersion;
            changed = true;
        }

        // De-duplicate pins by resolved executable (or target), so the
        // same app never appears twice with two generic icons.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deduped = new List<PinnedApp>();
        foreach (var pin in settings.Pins)
        {
            if (string.IsNullOrWhiteSpace(pin.TargetPath))
            {
                changed = true;
                continue;
            }

            var key = IconService.ResolveExecutable(pin.TargetPath) ?? pin.TargetPath;
            if (seen.Add(key))
                deduped.Add(pin);
            else
                changed = true;
        }

        if (deduped.Count != settings.Pins.Count)
            settings.Pins = deduped;

        return changed;
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            // Write-then-replace so a crash mid-write cannot corrupt the file.
            var tempPath = SettingsFilePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, SettingsFilePath, overwrite: true);
        }
        catch
        {
            // Persistence is best-effort; the dock keeps running in-memory.
        }
    }
}

/// <summary>Sensible first-run pins, detected from what exists on this PC.</summary>
public static class DefaultPins
{
    public static List<PinnedApp> Detect()
    {
        var pins = new List<PinnedApp>();
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        void AddIfExists(string name, string path, string? processName = null)
        {
            if (File.Exists(path))
                pins.Add(new PinnedApp { Name = name, TargetPath = path, ProcessName = processName });
        }

        string? FirstExisting(params string[] paths) => paths.FirstOrDefault(File.Exists);

        AddIfExists("File Explorer", Path.Combine(windows, "explorer.exe"), "explorer");

        var edge = FirstExisting(
            Path.Combine(programFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe"));
        if (edge is not null)
            pins.Add(new PinnedApp { Name = "Microsoft Edge", TargetPath = edge, ProcessName = "msedge" });

        var vsCode = FirstExisting(
            Path.Combine(localAppData, "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(programFiles, "Microsoft VS Code", "Code.exe"),
            Path.Combine(programFilesX86, "Microsoft VS Code", "Code.exe"));
        if (vsCode is not null)
            pins.Add(new PinnedApp { Name = "Visual Studio Code", TargetPath = vsCode, ProcessName = "Code" });

        // Windows Terminal / Notepad are Store apps: the WindowsApps stubs
        // launch fine and IconService resolves their real icons through
        // shell:AppsFolder, so no generic-icon duplicates.
        var terminal = Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe");
        if (File.Exists(terminal))
            pins.Add(new PinnedApp { Name = "Windows Terminal", TargetPath = terminal, ProcessName = "WindowsTerminal" });
        else
            AddIfExists("PowerShell",
                Path.Combine(windows, "System32", "WindowsPowerShell", "v1.0", "powershell.exe"),
                "powershell");

        var notepad = FirstExisting(
            Path.Combine(localAppData, "Microsoft", "WindowsApps", "notepad.exe"),
            Path.Combine(windows, "System32", "notepad.exe"),
            Path.Combine(windows, "notepad.exe"));
        if (notepad is not null)
            pins.Add(new PinnedApp { Name = "Notepad", TargetPath = notepad, ProcessName = "notepad" });

        // Settings is a URI target; IconService gives it the real gear
        // icon via shell:AppsFolder.
        pins.Add(new PinnedApp
        {
            Name = "Settings",
            TargetPath = "ms-settings:",
            ProcessName = "SystemSettings",
        });

        return pins;
    }
}

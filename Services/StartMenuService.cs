using System.Windows.Media;

namespace LiquidDock.Services;

/// <summary>One installed app discovered in the Start Menu Programs folders.</summary>
public sealed record InstalledApp(string Name, string ShortcutPath, ImageSource? Icon);

/// <summary>
/// Enumerates installed apps from the user + common Start Menu Programs
/// folders (.lnk files), de-duplicated and alphabetical. Read-only.
/// </summary>
public static class StartMenuService
{
    // Shortcuts that are not really apps.
    private static readonly string[] ExcludedNameFragments =
    {
        "uninstall", "readme", "help", "documentation", "website",
    };

    public static List<InstalledApp> Enumerate()
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in GetProgramsFolders())
        {
            if (!Directory.Exists(root))
                continue;

            IEnumerable<string> shortcuts;
            try
            {
                shortcuts = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }

            foreach (var shortcut in shortcuts)
            {
                var name = Path.GetFileNameWithoutExtension(shortcut);
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                if (ExcludedNameFragments.Any(f =>
                        name.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    continue;

                byName.TryAdd(name, shortcut);
            }
        }

        return byName
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new InstalledApp(pair.Key, pair.Value, IconService.GetIcon(pair.Value)))
            .ToList();
    }

    public static IEnumerable<string> GetProgramsFolders()
    {
        // Per-user: %AppData%\Microsoft\Windows\Start Menu\Programs
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Start Menu", "Programs");

        // All users: %ProgramData%\Microsoft\Windows\Start Menu\Programs
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Microsoft", "Windows", "Start Menu", "Programs");
    }
}

using Microsoft.Win32;

namespace ClippyRekorder;

/// <summary>Browser auf diesem PC. Überall reicht der Name der exe, z. B. „zen.exe“.</summary>
internal static class Apps
{
    /// <summary>Zählen nie als Spiel, auch wenn sie sich nicht bei Windows angemeldet haben (z. B. ohne Installation benutzt).</summary>
    private static readonly string[] KnownBrowsers =
    [
        "chrome.exe", "firefox.exe", "zen.exe", "brave.exe", "opera.exe", "msedge.exe", "vivaldi.exe",
        "librewolf.exe", "waterfox.exe", "floorp.exe", "arc.exe", "chromium.exe", "thorium.exe",
    ];

    private static readonly List<string> InstalledBrowsers = FindBrowsers();

    /// <summary>Der Standardbrowser von Windows, null = nicht gefunden.</summary>
    public static string? DefaultBrowser { get; } = FindDefaultBrowser();

    public static bool IsBrowser(string exe) =>
        KnownBrowsers.Concat(InstalledBrowsers).Contains(exe, StringComparer.OrdinalIgnoreCase);

    private static string? FindDefaultBrowser()
    {
        try
        {
            using var choice = Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            using var command = choice?.GetValue("ProgId") is string id ? Registry.ClassesRoot.OpenSubKey($@"{id}\shell\open\command") : null;
            return command?.GetValue(null) is string line ? ExecutableIn(line) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write($"Standardbrowser nicht gelesen: {ex.Message}");
            return null;
        }
    }

    /// <summary>Alle, die unter Windows als Standardbrowser wählbar sind.</summary>
    private static List<string> FindBrowsers()
    {
        var found = new List<string>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var clients = root.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
                foreach (var name in clients?.GetSubKeyNames() ?? [])
                {
                    using var command = clients!.OpenSubKey($@"{name}\shell\open\command");
                    if (command?.GetValue(null) is string line && ExecutableIn(line) is { } exe
                        && !exe.Equals("iexplore.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(exe);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Log.Write($"Browser nicht gelesen: {ex.Message}");
            }
        }

        return found;
    }

    /// <summary>„"C:\Programme\Zen\zen.exe" -url“ wird zu „zen.exe“.</summary>
    private static string? ExecutableIn(string command)
    {
        var end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? null : Path.GetFileName(command[..(end + 4)].TrimStart('"'));
    }
}

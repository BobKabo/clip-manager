using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace ClippyRekorder;

/// <summary>Programme, die man für eine eigene Tonspur auswählen kann. Überall reicht der Name der exe, z. B. „zen.exe“.</summary>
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

    /// <summary>Zur Auswahl: installierte Browser und alles, was gerade ein Fenster offen hat.</summary>
    public static IReadOnlyList<string> Choices()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + '\\';
        var found = new List<string>(InstalledBrowsers);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id != Environment.ProcessId && process.MainWindowHandle != 0 && process.MainModule?.FileName is { } path
                        && !path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(Path.GetFileName(path));
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Gerade beendet oder geschützt
                }
            }
        }

        return [.. found.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Label, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>„zen.exe“ wird zu „Zen“.</summary>
    public static string Label(string exe)
    {
        var name = Path.GetFileNameWithoutExtension(exe);
        return name.Equals("msedge", StringComparison.OrdinalIgnoreCase) ? "Edge"
            : name.Length == 0 ? exe : char.ToUpper(name[0]) + name[1..];
    }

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

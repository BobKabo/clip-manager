using Microsoft.Win32;

namespace ClippyRekorder;

/// <summary>Welche Browser es auf diesem PC gibt. Ihr Ton kommt auf die Spur „Spotify &amp; Browser“, als Spiel zählen sie nie.</summary>
internal static class Browsers
{
    /// <summary>Immer dabei, auch wenn sie sich nicht bei Windows angemeldet haben (z. B. ohne Installation benutzt).</summary>
    private static readonly string[] WellKnown =
    [
        "chrome.exe", "firefox.exe", "zen.exe", "brave.exe", "opera.exe", "msedge.exe", "vivaldi.exe",
        "librewolf.exe", "waterfox.exe", "floorp.exe", "arc.exe", "chromium.exe", "thorium.exe",
    ];

    public static IReadOnlyList<string> Executables { get; } =
        [.. WellKnown.Concat(Registered()).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Alle, die unter Windows als Standardbrowser wählbar sind.</summary>
    private static List<string> Registered()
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

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using ClipManager.Core.Recording;
using Microsoft.Win32;

namespace ClipManager;

/// <summary>Programme zur Auswahl für eine eigene Tonspur: installierte Browser und alles, was gerade ein Fenster offen hat.</summary>
internal static class InstalledApps
{
    /// <summary>Dauert mit vielen offenen Programmen einen Moment, deshalb im Hintergrund.</summary>
    public static Task<IReadOnlyList<string>> FindAsync() => Task.Run(() => RecorderApps.Sorted(Browsers().Concat(OpenPrograms())));

    private static IEnumerable<string> Browsers()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            var found = new List<string>();
            try
            {
                using var list = root.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
                foreach (var browser in list?.GetSubKeyNames() ?? [])
                {
                    using var open = list!.OpenSubKey(browser + @"\shell\open\command");
                    if (RecorderApps.ExeOfCommand(open?.GetValue(null) as string) is { } exe
                        && !exe.Equals("iexplore.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(exe);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Core.Log.Error("Browser aus der Registry lesen", ex);
            }

            foreach (var exe in found)
            {
                yield return exe;
            }
        }
    }

    private static List<string> OpenPrograms()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
        var own = App.AppDirectory + Path.DirectorySeparatorChar;
        var found = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using var _ = process;
            try
            {
                if (process.MainWindowHandle != IntPtr.Zero && process.MainModule?.FileName is { } file
                    && !file.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && !file.StartsWith(own, StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(Path.GetFileName(file));
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                // Inzwischen zu, oder es läuft als Administrator
            }
        }

        return found;
    }
}

using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using ClipManager.Core;
using ClipManager.Core.Obs;
using NAudio.CoreAudioApi;

namespace ClipManager.ObsSetup;

/// <summary>Ein Monitor zur Auswahl (Id = Geräte-ID wie OBS sie für die Bildschirmaufnahme speichert).</summary>
internal sealed record MonitorChoice(string Id, string Name, int Width, int Height, bool Primary)
{
    public override string ToString() => Name;
}

/// <summary>Ein Mikrofon zur Auswahl (Id = WASAPI-Geräte-ID wie OBS sie speichert).</summary>
internal sealed record MicrophoneChoice(string? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Was es auf dem Rechner gibt: Monitore, Mikros, Browser, Discord, und ob OBS gerade läuft.</summary>
internal static class ObsInstall
{
    public static bool IsRunning()
    {
        var processes = Process.GetProcessesByName("obs64");
        foreach (var p in processes)
        {
            p.Dispose();
        }

        return processes.Length > 0;
    }

    // ---------- Was ist noch installiert ----------

    public static bool HasDiscord()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new[] { "Discord", "DiscordPTB", "DiscordCanary" }.Any(d => Directory.Exists(Path.Combine(local, d)));
    }

    public static bool HasSpotify()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return File.Exists(Path.Combine(roaming, "Spotify", "Spotify.exe"))
            || File.Exists(Path.Combine(local, "Microsoft", "WindowsApps", "Spotify.exe"));
    }

    /// <summary>
    /// Installierte Browser aus der Windows-Liste „StartMenuInternet“ (dort trägt sich jeder Browser ein,
    /// der Standardbrowser werden kann), für Rechner und Nutzer. Ergebnis ohne doppelte exe.
    /// </summary>
    public static IReadOnlyList<ObsApp> InstalledBrowsers()
    {
        var result = new List<ObsApp>();
        var roots = new List<RegistryKey>();
        try
        {
            roots.Add(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64));
            roots.Add(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32));
            roots.Add(RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default));
            foreach (var root in roots)
            {
                using var list = root.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
                if (list is null)
                {
                    continue;
                }

                foreach (var name in list.GetSubKeyNames())
                {
                    using var command = list.OpenSubKey(name + @"\shell\open\command");
                    if (command?.GetValue(null) is not string line || line.Length == 0)
                    {
                        continue;
                    }

                    // „"C:\…\chrome.exe" --irgendwas“ → Pfad bis zur exe
                    var path = line.StartsWith('"') ? line[1..Math.Max(1, line.IndexOf('"', 1))] : line.Split(' ')[0];
                    var app = ObsSetupPlan.BrowserFor(path);
                    if (!app.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        || ObsSetupPlan.IsIgnoredBrowser(app)
                        || result.Any(r => string.Equals(r.Exe, app.Exe, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    result.Add(app);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Browser suchen", ex);
        }
        finally
        {
            foreach (var root in roots)
            {
                root.Dispose();
            }
        }

        return result;
    }

    // ---------- Monitore ----------

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct DevMode
    {
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public short LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice dd, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode dm);

    /// <summary>
    /// Alle Monitore mit echter Auflösung. Die ID ist dieselbe, die OBS bei der Bildschirmaufnahme speichert
    /// (EnumDisplayDevices mit EDD_GET_DEVICE_INTERFACE_NAME).
    /// </summary>
    public static IReadOnlyList<MonitorChoice> Monitors()
    {
        var list = new List<MonitorChoice>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
            {
                var info = new MonitorInfoEx { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfoEx>() };
                if (!GetMonitorInfo(handle, ref info))
                {
                    return true;
                }

                var mode = new DevMode { Size = (short)System.Runtime.InteropServices.Marshal.SizeOf<DevMode>() };
                int width = info.Monitor.Right - info.Monitor.Left, height = info.Monitor.Bottom - info.Monitor.Top;
                if (EnumDisplaySettings(info.Device, -1, ref mode) && mode.PelsWidth > 0)
                {
                    (width, height) = (mode.PelsWidth, mode.PelsHeight);
                }

                var device = new DisplayDevice { Size = System.Runtime.InteropServices.Marshal.SizeOf<DisplayDevice>() };
                var id = EnumDisplayDevices(info.Device, 0, ref device, 1) ? device.DeviceID : info.Device;
                var primary = (info.Flags & 1) != 0;
                // Nummer wie in Windows (\\.\DISPLAY2 → 2)
                var digits = new string(info.Device.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
                var number = digits.Length > 0 ? digits : (list.Count + 1).ToString();
                var name = $"Monitor {number}: {width}×{height}" + (primary ? L.T(" (Hauptmonitor)") : "");
                list.Add(new MonitorChoice(id, name, width, height, primary));
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            Log.Error("Monitore auflisten", ex);
        }

        return list.OrderByDescending(m => m.Primary).ToList();
    }

    /// <summary>Mikrofone (aktive Aufnahmegeräte) für die Auswahl; vorne „kein Mikro“ und „Standard“.</summary>
    public static IReadOnlyList<MicrophoneChoice> Microphones()
    {
        var list = new List<MicrophoneChoice>
        {
            new(null, L.T("Kein Mikrofon")),
            new("default", L.T("Windows-Standard-Mikrofon")),
        };

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (device)
                {
                    list.Add(new MicrophoneChoice(device.ID, device.FriendlyName));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Mikrofone auflisten", ex);
        }

        return list;
    }
}

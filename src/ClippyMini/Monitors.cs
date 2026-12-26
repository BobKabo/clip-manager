using System.Runtime.InteropServices;
using ClipManager.Core.Toast;
using static ClippyMini.Win32;

namespace ClippyMini;

internal static unsafe class Monitors
{
    private static readonly List<IntPtr> Found = [];

    /// <summary>Monitor(e), auf denen die Einblendung erscheint.</summary>
    public static List<ToastRect> Pick(string choice, string gameTitle)
    {
        Found.Clear();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, IntPtr.Zero);
        if (choice == ToastConfig.MonitorAll && Found.Count > 0)
        {
            return Found.Select(m => Info(m).Rect).ToList();
        }

        if (choice == ToastConfig.MonitorPrimary)
        {
            return [Info(MonitorFromPoint(default, 1)).Rect];
        }

        if (choice != ToastConfig.MonitorGame)
        {
            foreach (var m in Found)
            {
                var info = Info(m);
                if (info.Device.Equals(choice, StringComparison.OrdinalIgnoreCase))
                {
                    return [info.Rect];
                }
            }

            // Monitor gerade nicht angeschlossen: wie „da, wo das Spiel läuft“
        }

        return [Info(MonitorFromWindow(GameWindow(gameTitle), 1)).Rect];
    }

    /// <summary>Fenster des Spiels, das aufgenommen wird; sonst das, was gerade vorne ist.</summary>
    private static IntPtr GameWindow(string title)
    {
        if (title.Length > 0)
        {
            var game = FindWindowW(null, title);
            if (game != IntPtr.Zero && IsWindowVisible(game) != 0 && IsIconic(game) == 0)
            {
                return game;
            }
        }

        return GetForegroundWindow();
    }

    private static (ToastRect Rect, string Device) Info(IntPtr monitor)
    {
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        if (GetMonitorInfoW(monitor, &info) == 0)
        {
            return (new ToastRect(0, 0, GetSystemMetrics(0), GetSystemMetrics(1)), "");
        }

        var r = info.Monitor;
        return (new ToastRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), new string(info.Device));
    }

    [UnmanagedCallersOnly]
    private static int OnMonitor(IntPtr monitor, IntPtr dc, Rect* rect, IntPtr data)
    {
        Found.Add(monitor);
        return 1;
    }
}

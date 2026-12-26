using System.Runtime.InteropServices;
using ClipManager.Core.Feedback;
using Microsoft.Win32;

namespace ClipManager;

/// <summary>Kurze Angaben zum PC fürs Feedback (nichts Persönliches): Version, Windows, Prozessor, RAM, Grafikkarte.</summary>
internal static class PcInfo
{
    public static string Text
    {
        get
        {
            var version = Environment.OSVersion.Version;
            // Windows 11 meldet sich weiter als 10.0, erkennbar nur an der Build-Nummer
            var windows = $"Windows {(version.Build >= 22000 ? "11" : version.Major.ToString())} ({version.Build})";
            // Grafikkarten zuletzt: Die Zwischenstelle kürzt nach 200 Zeichen
            var parts = new[] { $"Clippy {AppUpdater.CurrentVersionText}", windows, Cpu(), Memory() }.Concat(GraphicsCards());
            return string.Join(" · ", parts.Where(p => p != null));
        }
    }

    private static string? Cpu()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return PcHardware.CpuName(key?.GetValue("ProcessorNameString") as string);
    }

    private static string? Memory()
    {
        var size = GetSystemFirmwareTable(SmbiosTable, 0, null, 0);
        var table = new byte[size];
        var read = size == 0 ? 0 : Math.Min(size, GetSystemFirmwareTable(SmbiosTable, 0, table, size));
        var installed = GetPhysicallyInstalledSystemMemory(out var kilobytes) ? kilobytes / 1024 : 0;
        return PcHardware.MemoryText(PcHardware.ReadModules(table.AsSpan(0, (int)read)), installed);
    }

    /// <summary>Grafikkarten, an denen gerade ein Bildschirm hängt.</summary>
    private static IEnumerable<string> GraphicsCards()
    {
        var names = new List<string>();
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            if ((device.StateFlags & AttachedToDesktop) != 0 && !string.IsNullOrWhiteSpace(device.Description))
            {
                names.Add(device.Description.Trim());
            }

            device.Size = Marshal.SizeOf<DisplayDevice>();
        }

        return names.Distinct();
    }

    private const uint AttachedToDesktop = 1;

    /// <summary>„RSMB“: Angaben vom BIOS zur Hardware.</summary>
    private const uint SmbiosTable = 0x52534D42;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Key;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("kernel32.dll")]
    private static extern uint GetSystemFirmwareTable(uint provider, uint table, byte[]? buffer, uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out long kilobytes);
}

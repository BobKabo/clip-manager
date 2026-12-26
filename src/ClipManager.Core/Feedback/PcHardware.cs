using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace ClipManager.Core.Feedback;

/// <param name="Type">z.B. „DDR5“, null = unbekannt.</param>
/// <param name="Mhz">Takt, mit dem der RAM gerade läuft (so wie auf der Packung, also z.B. 6000), null = unbekannt.</param>
public sealed record MemoryModules(long Megabytes, string? Type, int? Mhz);

/// <summary>Prozessor und Arbeitsspeicher kurz und lesbar fürs Feedback.</summary>
public static partial class PcHardware
{
    private const byte MemoryDevice = 17;
    private const byte EndOfTable = 127;

    /// <summary>„AMD Ryzen 7 7800X3D 8-Core Processor“ → „AMD Ryzen 7 7800X3D“; null, wenn nichts übrig bleibt.</summary>
    public static string? CpuName(string? name)
    {
        var text = Spaces().Replace(CpuNoise().Replace(name ?? string.Empty, " "), " ").Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>„32 GB RAM (DDR5, 6000 MHz)“; ohne Angaben vom BIOS nur die Größe.</summary>
    /// <param name="installedMegabytes">Größe laut Windows, falls das BIOS keine Riegel nennt.</param>
    public static string? MemoryText(MemoryModules? modules, long installedMegabytes)
    {
        var megabytes = modules?.Megabytes > 0 ? modules.Megabytes : installedMegabytes;
        if (megabytes <= 0)
        {
            return null;
        }

        var details = string.Join(", ", new[] { modules?.Type, modules?.Mhz is { } mhz ? $"{mhz} MHz" : null }.Where(d => d != null));
        var size = $"{Math.Max(1, Math.Round(megabytes / 1024.0))} GB RAM";
        return details.Length == 0 ? size : $"{size} ({details})";
    }

    /// <summary>
    /// Liest die RAM-Riegel aus der BIOS-Tabelle, wie Windows sie liefert (<c>RawSMBIOSData</c>: 8 Byte Kopf, dann Einträge).
    /// null, wenn keine drinstehen (z.B. in einer virtuellen Maschine).
    /// </summary>
    public static MemoryModules? ReadModules(ReadOnlySpan<byte> raw)
    {
        long megabytes = 0;
        string? type = null;
        int? mhz = null;
        var found = false;
        var rest = raw.Length > 8 ? raw[8..] : [];
        while (rest.Length >= 4 && rest[1] >= 4 && rest[1] <= rest.Length && rest[0] != EndOfTable)
        {
            var entry = rest[..rest[1]];
            if (entry[0] == MemoryDevice && ModuleSize(entry) is > 0 and var size)
            {
                found = true;
                megabytes += size;
                type ??= TypeName(entry);
                // Unterschiedliche Riegel laufen alle so schnell wie der langsamste
                if (Speed(entry) is { } speed && (mhz == null || speed < mhz))
                {
                    mhz = speed;
                }
            }

            // Hinter jedem Eintrag stehen seine Texte, zwei Nullen beenden sie
            var end = rest[entry.Length..].IndexOf("\0\0"u8);
            if (end < 0)
            {
                break;
            }

            rest = rest[(entry.Length + end + 2)..];
        }

        return found ? new MemoryModules(megabytes, type, mhz) : null;
    }

    private static long ModuleSize(ReadOnlySpan<byte> entry) => Word(entry, 0x0C) switch
    {
        null or 0 or 0xFFFF => 0,
        0x7FFF => entry.Length >= 0x20 ? BinaryPrimitives.ReadUInt32LittleEndian(entry[0x1C..]) & 0x7FFFFFFF : 0,
        { } size when (size & 0x8000) != 0 => (size & 0x7FFF) / 1024,
        { } size => size,
    };

    /// <summary>Eingestellter Takt, sonst der, den der Riegel höchstens kann.</summary>
    private static int? Speed(ReadOnlySpan<byte> entry) =>
        Word(entry, 0x20) is { } now and not 0 and not 0xFFFF ? now
        : Word(entry, 0x15) is { } max and not 0 and not 0xFFFF ? max
        : null;

    private static string? TypeName(ReadOnlySpan<byte> entry) => entry.Length <= 0x12 ? null : entry[0x12] switch
    {
        0x18 => "DDR3",
        0x1A => "DDR4",
        0x1D => "LPDDR3",
        0x1E => "LPDDR4",
        0x22 => "DDR5",
        0x23 => "LPDDR5",
        _ => null,
    };

    private static int? Word(ReadOnlySpan<byte> entry, int offset) =>
        entry.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(entry[offset..]) : null;

    [GeneratedRegex(@"\((?:R|TM|C)\)|\bCPU\b|\b(?:\w+-Core )?Processor\b|\bw(?:ith|/) Radeon.*$|@.*$", RegexOptions.IgnoreCase)]
    private static partial Regex CpuNoise();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

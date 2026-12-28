using System.Security.Cryptography;

namespace ClipManager.Core.Settings;

/// <summary>
/// Eigene Bilder für Logo und Icons. Sie liegen als Kopie in einem Ordner von Clippy, benannt nach ihrem Inhalt:
/// das Original darf verschwinden, und dasselbe Bild liegt nie doppelt da.
/// </summary>
public sealed class DesignImages(string folder)
{
    /// <summary>Größer braucht kein Icon; hält auch fremde Design-Dateien klein.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>So viele Pixel darf ein Bild höchstens haben, sonst friert Clippy beim Entpacken ein.</summary>
    public const long MaxPixels = 40_000_000;

    private const int HashLength = 32;

    public static readonly IReadOnlyList<string> Extensions = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".ico" };

    public string Folder { get; } = folder;

    /// <summary>Ist das ein Dateiname, wie ihn <see cref="Add(byte[])"/> vergibt? Alles andere (Pfade!) wird nie geöffnet.</summary>
    public static bool IsName(string? name) =>
        name != null && Extensions.Contains(Path.GetExtension(name)) && name.IndexOf('.') == HashLength
        && name.Take(HashLength).All(char.IsAsciiHexDigitLower);

    /// <summary>Pfad zu einem Bild, null wenn der Name ungültig ist oder die Datei fehlt.</summary>
    public string? Find(string? name) =>
        IsName(name) && Path.Combine(Folder, name!) is var path && File.Exists(path) ? path : null;

    /// <summary>Bild von der Platte übernehmen. Null = kein passendes Bild oder zu groß.</summary>
    public string? AddFile(string path) =>
        new FileInfo(path) is { Exists: true, Length: <= MaxBytes } ? Add(File.ReadAllBytes(path)) : null;

    /// <summary>Bild ablegen und seinen Namen zurückgeben. Die Endung kommt aus dem Inhalt, nicht aus dem alten Namen.</summary>
    public string? Add(byte[] content)
    {
        if (content.Length > MaxBytes || ExtensionOf(content) is not { } extension)
        {
            return null;
        }

        var name = NameOf(content, extension);
        var path = Path.Combine(Folder, name);
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Folder);
            // Erst daneben schreiben: bricht es ab, gilt sonst ein halbes Bild für immer als vorhanden
            var part = path + ".part";
            File.WriteAllBytes(part, content);
            File.Move(part, path, overwrite: true);
        }

        return name;
    }

    /// <summary>Löscht Bilder, die kein Design mehr benutzt. Fremde Dateien im Ordner bleiben liegen.</summary>
    public void RemoveUnused(IEnumerable<string> used)
    {
        string[] files;
        try
        {
            files = Directory.Exists(Folder) ? Directory.GetFiles(Folder) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nur Aufräumen: daran darf der Start nicht scheitern
            Log.Error($"Ordner der Design-Bilder ist nicht lesbar: {Folder}", ex);
            return;
        }

        var keep = used.ToHashSet();
        foreach (var path in files.Where(p => IsName(Path.GetFileName(p)) && !keep.Contains(Path.GetFileName(p))))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Altes Design-Bild konnte nicht gelöscht werden: {path}", ex);
            }
        }
    }

    /// <summary>
    /// Ist das Bild (Pixel als Blau, Grün, Rot, Deckkraft) einfarbig auf durchsichtigem Grund? Solche Icons darf man in
    /// der Schriftfarbe zeichnen, alle anderen behalten ihre Farben.
    /// </summary>
    public static bool IsOneColor(ReadOnlySpan<byte> pixels)
    {
        const int Tolerance = 24;
        int first = -1, clear = 0;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128)
            {
                clear++;
                continue;
            }

            if (first < 0)
            {
                first = i;
            }

            for (var channel = 0; channel < 3; channel++)
            {
                if (Math.Abs(pixels[i + channel] - pixels[first + channel]) > Tolerance)
                {
                    return false;
                }
            }
        }

        return first >= 0 && clear > 0;
    }

    internal static string NameOf(byte[] content, string extension) =>
        Convert.ToHexString(SHA256.HashData(content))[..HashLength].ToLowerInvariant() + extension;

    /// <summary>Art des Bilds an den ersten Bytes erkennen, null = kein Bild, das Clippy kennt.</summary>
    public static string? ExtensionOf(ReadOnlySpan<byte> content) =>
        content.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? ".png"
        : content.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }) ? ".jpg"
        : content.StartsWith("BM"u8) ? ".bmp"
        : content.StartsWith(new byte[] { 0, 0, 1, 0 }) ? ".ico"
        : null;
}

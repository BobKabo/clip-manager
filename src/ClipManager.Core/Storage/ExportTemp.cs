namespace ClipManager.Core.Storage;

/// <summary>
/// Zwischenablage für Exporte (%TEMP%\ClipManager\Export): Videos, GIFs und Standbilder liegen dort, bis man sie
/// speichert oder reinzieht. Alles, was älter ist, kommt beim Start weg, auch liegen gebliebene Arbeitsordner
/// (Objekt-Bilder, GIF-Zwischenvideos nach einem Absturz).
/// </summary>
public static class ExportTemp
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(2);

    /// <summary>Löscht Dateien und Unterordner, die seit <paramref name="maxAge"/> nicht geändert wurden. Gibt die Anzahl zurück.</summary>
    public static int Cleanup(string folder, TimeSpan maxAge, DateTime? nowUtc = null)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var now = nowUtc ?? DateTime.UtcNow;
        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            try
            {
                if (now - File.GetLastWriteTimeUtc(file) > maxAge)
                {
                    File.Delete(file);
                    removed++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Gerade in Benutzung (z.B. in Discord reingezogen): beim nächsten Start nochmal.
            }
        }

        foreach (var dir in Directory.EnumerateDirectories(folder))
        {
            try
            {
                // Ein Ordner zählt als alt, wenn auch nichts darin neuer ist.
                var newest = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                    .Select(File.GetLastWriteTimeUtc)
                    .Append(Directory.GetLastWriteTimeUtc(dir))
                    .Max();
                if (now - newest > maxAge)
                {
                    Directory.Delete(dir, recursive: true);
                    removed++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return removed;
    }
}

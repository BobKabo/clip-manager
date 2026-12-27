namespace ClippyRekorder;

/// <summary>Benennt fertige Clips nach dem Spiel.</summary>
internal static class Clips
{
    /// <summary>
    /// „Replay 2026-12-27 20-15-03.mp4“ wird zu „Valorant 2026-12-27 20-15-03.mp4“. Datum und Uhrzeit bleiben: Clippy liest daraus,
    /// wann der Clip gespeichert wurde. null = Datei ist noch gesperrt, später nochmal.
    /// </summary>
    public static string? NameAfter(string path, string game)
    {
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        if (!name.StartsWith(Buffer.Prefix + " ", StringComparison.Ordinal))
        {
            return path;
        }

        var stem = game + name[Buffer.Prefix.Length..];
        var target = Path.Combine(folder, stem + Path.GetExtension(path));
        for (var i = 2; File.Exists(target) && i < 100; i++)
        {
            target = Path.Combine(folder, $"{stem} ({i}){Path.GetExtension(path)}");
        }

        try
        {
            File.Move(path, target);
            return target;
        }
        catch (FileNotFoundException)
        {
            return path; // Schon weg oder umbenannt
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Kaputte Datei bleibt liegen: {ex.Message}");
        }
    }
}

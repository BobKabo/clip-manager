using System.Globalization;

namespace ClipManager.Core.Media;

/// <summary>
/// Einzelbilder eines fertigen GIFs (als JPG im Speicher), damit die Oberfläche es in Schleife zeigen kann:
/// Windows zeigt in Programmen sonst nur das erste Bild eines GIFs.
/// </summary>
public sealed record GifPreview(IReadOnlyList<byte[]> Frames, double Fps)
{
    /// <summary>Welches Bild <paramref name="seconds"/> Sekunden nach dem Start zu sehen ist (läuft in Schleife).</summary>
    public int IndexAt(double seconds)
    {
        if (Frames.Count <= 1 || seconds <= 0 || Fps <= 0)
        {
            return 0;
        }

        return (int)((long)Math.Floor(seconds * Fps + 1e-6) % Frames.Count);
    }

    /// <summary>
    /// Zerlegt das GIF, höchstens <paramref name="maxWidth"/> Pixel breit. Null, wenn es nicht klappt
    /// (dann gibt es eben keine Vorschau, das GIF selbst ist trotzdem fertig).
    /// </summary>
    public static async Task<GifPreview?> LoadAsync(IProcessRunner runner, string ffmpeg, string gif, double fps, int maxWidth, CancellationToken ct = default)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(gif))!, "vorschau-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(folder);
            var width = maxWidth.ToString(CultureInfo.InvariantCulture);
            var result = await runner.RunAsync(
                ffmpeg,
                new[]
                {
                    "-hide_banner", "-nostdin", "-loglevel", "error", "-i", gif,
                    "-vf", $"scale='min({width},iw)':-2:out_color_matrix=bt601:out_range=pc,format=yuvj420p",
                    "-fps_mode", "passthrough", "-c:v", "mjpeg", "-q:v", "3", "-start_number", "1", Path.Combine(folder, "%05d.jpg"),
                },
                TimeSpan.FromMinutes(1),
                ct).ConfigureAwait(false);
            var files = Directory.GetFiles(folder, "*.jpg");
            if (result.ExitCode != 0 || files.Length == 0)
            {
                Log.Error($"GIF-Vorschau fehlgeschlagen (Exit {result.ExitCode}): {result.StdErr.Trim()}");
                return null;
            }

            Array.Sort(files, StringComparer.Ordinal);
            var frames = new List<byte[]>(files.Length);
            foreach (var file in files)
            {
                frames.Add(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false));
            }

            return new GifPreview(frames, fps);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log.Error("GIF-Vorschau fehlgeschlagen", ex);
            return null;
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Räumt der nächste Start weg (ExportTemp).
            }
        }
    }
}

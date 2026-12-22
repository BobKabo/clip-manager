using System.Diagnostics;
using System.Globalization;

namespace ClippyMini;

/// <summary>
/// Holt für das Design „Vorschaubild“ ein Bild kurz vor dem Ende des neuen Clips. Das macht FFmpeg (liegt neben Clippy)
/// als eigener kurzer Vorgang, danach ist dessen Speicher wieder frei.
/// </summary>
internal sealed class ClipPicture
{
    private const int TimeoutMs = 6000;

    public required int Width { get; init; }

    public required int Height { get; init; }

    public byte[]? Pixels { get; private set; }

    /// <summary>„0:30“ oder leer.</summary>
    public string Length { get; private set; } = "";

    /// <summary>Im Hintergrund laden, danach <paramref name="done"/> (auf dem Hintergrund-Thread).</summary>
    public static ClipPicture Start(string ffmpeg, string clip, int width, int height, Action done)
    {
        var picture = new ClipPicture { Width = width, Height = height };
        var thread = new Thread(() =>
        {
            try
            {
                picture.Read(ffmpeg, clip);
            }
            catch (Exception ex)
            {
                Log.Write("Vorschaubild: " + ex.Message);
            }

            done();
        }, 256 * 1024) { IsBackground = true };
        thread.Start();
        return picture;
    }

    private void Read(string ffmpeg, string clip)
    {
        var size = string.Create(CultureInfo.InvariantCulture, $"{Width}:{Height}");
        var start = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // Nur das letzte volle Bild (Keyframe) nehmen: geht schnell und stört das Spiel nicht
        foreach (var a in new[]
                 {
                     "-hide_banner", "-nostdin", "-threads", "1", "-skip_frame", "nokey", "-noaccurate_seek", "-sseof", "-1.5", "-i", clip,
                     "-an", "-sn", "-frames:v", "1", "-vf", $"scale={size}:force_original_aspect_ratio=increase,crop={size}",
                     "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1",
                 })
        {
            start.ArgumentList.Add(a);
        }

        using var process = Process.Start(start)!;
        using var limit = new Timer(_ =>
        {
            try
            {
                process.Kill();
            }
            catch (Exception)
            {
                // schon fertig
            }
        }, null, TimeoutMs, Timeout.Infinite);
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception)
        {
            // schon fertig
        }

        var log = new Thread(() =>
        {
            while (process.StandardError.ReadLine() is { } line)
            {
                ReadLength(line);
            }
        }, 256 * 1024) { IsBackground = true };
        log.Start();

        var pixels = new byte[Width * Height * 4];
        var got = process.StandardOutput.BaseStream.ReadAtLeast(pixels, pixels.Length, throwOnEndOfStream: false);
        log.Join(TimeoutMs);
        if (got == pixels.Length)
        {
            Pixels = pixels;
        }
    }

    /// <summary>„  Duration: 00:00:30.02, start: …“ → „0:30“.</summary>
    private void ReadLength(string line)
    {
        const string mark = "Duration: ";
        var at = line.IndexOf(mark, StringComparison.Ordinal);
        if (at < 0 || Length.Length > 0)
        {
            return;
        }

        var end = line.IndexOf(',', at);
        if (end > 0 && TimeSpan.TryParse(line.AsSpan(at + mark.Length, end - at - mark.Length), CultureInfo.InvariantCulture, out var time))
        {
            var s = (int)Math.Round(time.TotalSeconds);
            Length = string.Create(CultureInfo.InvariantCulture, $"{s / 60}:{s % 60:00}");
        }
    }
}

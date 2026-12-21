using System.Text;
using ClipManager.Core.Editing;
using ClipManager.Core.Media;

namespace ClipManager.Core.Export;

/// <summary>
/// Wie das Bild aus dem Clip geholt wird. Der erste Weg trifft genau das Bild, das der Editor anzeigt,
/// die anderen sind Auswege, falls FFmpeg dabei nichts liefert.
/// </summary>
public enum StillMethod
{
    /// <summary>Letztes Bild, das bei der Stelle schon angefangen hat (genau das angezeigte, kurzes Stück davor lesen).</summary>
    LastFrame,

    /// <summary>Wie <see cref="LastFrame"/>, aber eine halbe Sekunde davor lesen (falls die Zeitstempel krumm sind).</summary>
    WideWindow,

    /// <summary>Erstes Bild ab der Stelle (kann das nächste Bild sein).</summary>
    FirstAfter,
}

/// <summary>
/// Ein Standbild aus dem Clip: das Bild bei <paramref name="Position"/> (Original-Zeit) in Originalgröße,
/// mit Objekten und Zoom wie in der Vorschau. Output endet auf .png oder .jpg.
/// </summary>
public sealed record StillRequest(
    string FfmpegPath,
    string Input,
    string Output,
    TimeSpan Position,
    double SourceFps,
    int SourceWidth,
    int SourceHeight,
    IReadOnlyList<OverlayLayer>? Overlays = null,
    IReadOnlyList<ZoomKey>? Zooms = null);

public sealed record StillResult(bool Success, string? OutputPath, string? Error, StillMethod Method);

/// <summary>Baut die FFmpeg-Befehlszeile für ein Standbild.</summary>
public static class StillCommand
{
    /// <summary>
    /// Ein Bild zählt noch als "schon angefangen", wenn es höchstens so viel nach der Stelle beginnt
    /// (Rundung der Zeitstempel im Video).
    /// </summary>
    public const double Tolerance = 0.0002;

    /// <summary>
    /// So viel vor der Stelle wird gelesen. Ein paar Bilder reichen; "-ss" genau auf die Stelle nähme das nächste Bild,
    /// weil der Editor beim Bild-für-Bild-Springen etwas hinter dem Bildanfang landet (<see cref="FrameStep"/>).
    /// </summary>
    public static double WindowSeconds(double fps, StillMethod method) => method switch
    {
        StillMethod.WideWindow => 0.5,
        StillMethod.FirstAfter => 0,
        _ => Math.Max(3 / (fps > 1 ? fps : 30), 0.05),
    };

    /// <summary>Objekte, die bei der Stelle zu sehen sind.</summary>
    public static List<OverlayLayer> VisibleAt(IReadOnlyList<OverlayLayer>? overlays, double seconds) =>
        (overlays ?? Array.Empty<OverlayLayer>())
            .Where(o => o.Start <= seconds && o.End > seconds && o.Area.Width >= 2 && o.Area.Height >= 2)
            .ToList();

    public static IReadOnlyList<string> Build(StillRequest request, StillMethod method, string output)
    {
        var fps = request.SourceFps > 1 ? request.SourceFps : 60;
        var position = Math.Max(0, request.Position.TotalSeconds);
        var start = Math.Max(0, position - WindowSeconds(fps, method));
        var rel = position - start;
        var offset = TimeSpan.FromSeconds(start);
        var read = rel + Math.Max(0.25, 2 / fps);
        var layers = VisibleAt(request.Overlays, position);

        var args = new List<string>
        {
            "-hide_banner", "-nostdin", "-loglevel", "error", "-nostats",
            "-ss", ExportCommand.F6(start), "-t", ExportCommand.F6(read), "-i", request.Input,
        };
        args.AddRange(ExportCommand.OverlayInputArgs(layers, offset, read, fps));

        // Bild wählen und auf seine Stelle setzen (Zeit ab dem Sprungpunkt), damit Objekte und Zoom wie in der
        // Vorschau ausgewertet werden: vom Stück vor der Stelle nur das letzte Bild behalten.
        var sb = new StringBuilder();
        sb.Append(method == StillMethod.FirstAfter
            ? "[0:v]trim=end_frame=1,setpts=0[f];"
            : $"[0:v]trim=end={ExportCommand.F6(rel + Tolerance)},reverse,trim=end_frame=1,setpts={ExportCommand.F6(rel)}/TB[f];");
        var label = layers.Count > 0 ? ExportCommand.AppendOverlays(sb, layers, offset, "[f]") : "[f]";

        var width = request.SourceWidth > 0 ? request.SourceWidth : (int)Math.Round(request.SourceHeight * 16 / 9.0);
        if (ZoomPath.Filter(request.Zooms, start, width, request.SourceHeight, fps) is { } zoom)
        {
            sb.Append($"{label}{zoom}[z];");
            label = "[z]";
        }

        // RGB: die Umrechnung aus dem Video (Farbraum laut Datei) passiert hier, nicht erst im Bildprogramm.
        sb.Append($"{label}format=rgb24[still]");
        args.AddRange(new[] { "-filter_complex", sb.ToString(), "-map", "[still]", "-frames:v", "1", "-update", "1" });
        args.AddRange(IsJpg(output) ? new[] { "-c:v", "mjpeg", "-q:v", "2" } : new[] { "-c:v", "png" });
        args.AddRange(new[] { "-map_metadata", "-1", "-f", "image2", "-y", output });
        return args;
    }

    public static bool IsJpg(string path) =>
        path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Holt ein Standbild per FFmpeg: erst genau, sonst über die Auswege (siehe <see cref="StillMethod"/>).</summary>
public sealed class StillExporter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly IProcessRunner _runner;

    public StillExporter(IProcessRunner runner)
    {
        _runner = runner;
    }

    public async Task<StillResult> RunAsync(StillRequest request, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(request.Output);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        // Erst fertig, dann umbenennen: ein halbes Bild soll nie in der Zwischenablage landen.
        var partial = Path.Combine(folder ?? "", Path.GetFileNameWithoutExtension(request.Output) + ".part" + Path.GetExtension(request.Output));
        string? lastError = null;
        foreach (var method in Enum.GetValues<StillMethod>())
        {
            Exporter.TryDelete(partial);
            var result = await _runner.RunAsync(request.FfmpegPath, StillCommand.Build(request, method, partial), Timeout, ct).ConfigureAwait(false);
            if (result.ExitCode == 0 && File.Exists(partial) && new FileInfo(partial).Length > 0)
            {
                File.Move(partial, request.Output, overwrite: true);
                if (method != StillMethod.LastFrame)
                {
                    Log.Info($"Standbild über Ausweg {method} geholt ({request.Position.TotalSeconds:0.###} s)");
                }

                return new StillResult(true, request.Output, null, method);
            }

            lastError = string.IsNullOrWhiteSpace(result.StdErr) ? $"FFmpeg-Fehler {result.ExitCode}" : result.StdErr.Trim();
            Log.Error($"Standbild ({method}) fehlgeschlagen bei {request.Position.TotalSeconds:0.###} s: {lastError}");
        }

        Exporter.TryDelete(partial);
        return new StillResult(false, null, lastError, StillMethod.FirstAfter);
    }
}

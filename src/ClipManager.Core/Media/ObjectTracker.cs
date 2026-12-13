using System.Diagnostics;
using ClipManager.Core.Editing;

namespace ClipManager.Core.Media;

/// <summary>Ein Graustufen-Bild (1 Byte pro Pixel), Zeit in Sekunden im Original.</summary>
public sealed record GrayFrame(double Time, int Width, int Height, byte[] Pixels);

/// <summary>Ergebnis eines Bildes: Mitte (Anteile 0..1) und wie sicher (0..1).</summary>
public readonly record struct TrackSample(double Time, double X, double Y, double Score);

/// <summary>
/// Verfolgt ein Objekt, um das der Nutzer einen Rahmen gezogen hat (erweiterter Zoom, „Verfolgen“).
/// Einfache, schnelle Bild-Suche: der Ausschnitt aus dem ersten Bild wird in jedem weiteren Bild in der Nähe der
/// letzten Stelle gesucht (normierte Kreuzkorrelation, erst grob, dann fein), die Vorlage passt sich langsam an.
/// Gut für größere, klar abgesetzte Sachen; kleine, schnelle, verschwommene Objekte können verloren gehen –
/// dann stoppt die Verfolgung bzw. markiert die Stelle als unsicher.
/// </summary>
public sealed class ObjectTracker
{
    /// <summary>Darunter gilt ein Treffer als unsicher.</summary>
    public const double UnsureScore = 0.6;

    /// <summary>So viele Bilder hintereinander unter <see cref="LostScore"/> = verloren, Verfolgung endet.</summary>
    public const int LostFrames = 6;

    public const double LostScore = 0.35;

    private const int MaxTemplate = 40;

    private readonly int _tw;
    private readonly int _th;
    private readonly int _step;
    private float[] _template;
    private double _cx;
    private double _cy;
    private double _vx;
    private double _vy;
    private int _bad;

    /// <param name="first">Erstes Bild.</param>
    /// <param name="box">Rahmen im ersten Bild in Pixeln (links, oben, Breite, Höhe).</param>
    public ObjectTracker(GrayFrame first, (int X, int Y, int W, int H) box)
    {
        var bw = Math.Clamp(box.W, 6, first.Width);
        var bh = Math.Clamp(box.H, 6, first.Height);
        _step = Math.Max(1, (int)Math.Ceiling(Math.Max(bw, bh) / (double)MaxTemplate));
        _tw = Math.Max(3, bw / _step);
        _th = Math.Max(3, bh / _step);
        _cx = Math.Clamp(box.X + bw / 2.0, 0, first.Width - 1);
        _cy = Math.Clamp(box.Y + bh / 2.0, 0, first.Height - 1);
        _template = Patch(first, (int)Math.Round(_cx), (int)Math.Round(_cy));
    }

    public bool Lost => _bad >= LostFrames;

    /// <summary>Nächstes Bild: neue Mitte suchen.</summary>
    public TrackSample Next(GrayFrame frame)
    {
        var size = Math.Max(_tw, _th) * _step;
        var speed = Math.Sqrt(_vx * _vx + _vy * _vy);
        // Suchradius: mind. 2× Objektgröße bzw. 3 % der Bildbreite (kleine, schnelle Objekte springen weit), plus Tempo
        var radius = (int)Math.Ceiling(Math.Max(Math.Max(12, size * 2), frame.Width * 0.03) + speed * 1.5);
        var px = _cx + _vx;
        var py = _cy + _vy;

        // grob: jede 2. Stelle (bzw. Schrittweite), dann fein um den besten Treffer
        var coarse = Math.Max(2, _step);
        var (bx, by, best) = Search(frame, px, py, radius, coarse);
        (bx, by, best) = Search(frame, bx, by, coarse, 1);
        if (best < UnsureScore)
        {
            // Nicht sicher: im weiteren Umkreis noch einmal suchen (z. B. Richtungswechsel, Aufprall)
            var wide = Math.Max(radius * 3, (int)(frame.Width * 0.08));
            var (wx, wy, wb) = Search(frame, _cx, _cy, wide, Math.Max(3, coarse * 2));
            (wx, wy, wb) = Search(frame, wx, wy, Math.Max(3, coarse * 2), 1);
            if (wb > best + 0.1)
            {
                (bx, by, best) = (wx, wy, wb);
            }
        }

        if (best >= LostScore)
        {
            _vx = 0.6 * _vx + 0.4 * (bx - _cx);
            _vy = 0.6 * _vy + 0.4 * (by - _cy);
            _cx = bx;
            _cy = by;
            _bad = 0;
            if (best >= 0.7)
            {
                // Vorlage langsam anpassen (Drehung, Licht), aber nicht wegdriften
                var now = Patch(frame, (int)Math.Round(_cx), (int)Math.Round(_cy));
                for (var i = 0; i < _template.Length; i++)
                {
                    _template[i] = 0.85f * _template[i] + 0.15f * now[i];
                }
            }
        }
        else
        {
            // nicht gefunden: weiter in Flugrichtung raten
            _cx = Math.Clamp(px, 0, frame.Width - 1);
            _cy = Math.Clamp(py, 0, frame.Height - 1);
            _vx *= 0.8;
            _vy *= 0.8;
            _bad++;
        }

        return new TrackSample(frame.Time, _cx / frame.Width, _cy / frame.Height, Math.Max(0, best));
    }

    private (double X, double Y, double Score) Search(GrayFrame f, double cx, double cy, int radius, int stride)
    {
        var best = double.NegativeInfinity;
        double bx = cx, by = cy;
        var x0 = (int)Math.Round(cx);
        var y0 = (int)Math.Round(cy);
        for (var dy = -radius; dy <= radius; dy += stride)
        {
            for (var dx = -radius; dx <= radius; dx += stride)
            {
                var score = Ncc(f, x0 + dx, y0 + dy);
                if (score > best)
                {
                    best = score;
                    bx = x0 + dx;
                    by = y0 + dy;
                }
            }
        }

        return (bx, by, best);
    }

    /// <summary>Normierte Kreuzkorrelation der Vorlage mit dem Bild an der Mitte (cx, cy), -1..1.</summary>
    private double Ncc(GrayFrame f, int cx, int cy)
    {
        var left = cx - _tw * _step / 2;
        var top = cy - _th * _step / 2;
        if (left < 0 || top < 0 || left + (_tw - 1) * _step >= f.Width || top + (_th - 1) * _step >= f.Height)
        {
            return -1;
        }

        double si = 0, sii = 0, sit = 0, st = 0, stt = 0;
        var n = _tw * _th;
        var k = 0;
        for (var y = 0; y < _th; y++)
        {
            var row = (top + y * _step) * f.Width + left;
            for (var x = 0; x < _tw; x++, k++)
            {
                double i = f.Pixels[row + x * _step];
                double t = _template[k];
                si += i;
                sii += i * i;
                st += t;
                stt += t * t;
                sit += i * t;
            }
        }

        var cov = sit - si * st / n;
        var vi = sii - si * si / n;
        var vt = stt - st * st / n;
        if (vi < 1e-6 || vt < 1e-6)
        {
            return 0;
        }

        return cov / Math.Sqrt(vi * vt);
    }

    private float[] Patch(GrayFrame f, int cx, int cy)
    {
        var result = new float[_tw * _th];
        var left = cx - _tw * _step / 2;
        var top = cy - _th * _step / 2;
        var k = 0;
        for (var y = 0; y < _th; y++)
        {
            var yy = Math.Clamp(top + y * _step, 0, f.Height - 1);
            for (var x = 0; x < _tw; x++, k++)
            {
                var xx = Math.Clamp(left + x * _step, 0, f.Width - 1);
                result[k] = f.Pixels[yy * f.Width + xx];
            }
        }

        return result;
    }

    /// <summary>
    /// Aus vielen Treffern (jedes Bild) wenige Punkte für den Zoom machen: alle ~0,2 s einen, dann die weglassen,
    /// die auf der Linie ihrer Nachbarn liegen. Unsichere Treffer bleiben drin und sind markiert.
    /// </summary>
    public static List<ZoomPoint> ToPoints(IReadOnlyList<TrackSample> samples, double zoom, double every = 0.2, double tolerance = 0.006)
    {
        var picked = new List<TrackSample>();
        foreach (var s in samples)
        {
            if (picked.Count == 0 || s.Time - picked[^1].Time >= every - 1e-6)
            {
                picked.Add(s);
            }
        }

        if (samples.Count > 0 && picked[^1].Time < samples[^1].Time)
        {
            picked.Add(samples[^1]);
        }

        // Linie vereinfachen (Douglas-Peucker in x/y über die Zeit), unsichere und Endpunkte immer behalten
        var keep = new bool[picked.Count];
        if (picked.Count > 0)
        {
            keep[0] = keep[^1] = true;
        }

        Simplify(picked, 0, picked.Count - 1, tolerance, keep);
        var result = new List<ZoomPoint>();
        for (var i = 0; i < picked.Count; i++)
        {
            var unsure = picked[i].Score < UnsureScore;
            if (keep[i] || unsure)
            {
                result.Add(new ZoomPoint(Math.Round(picked[i].Time, 3), picked[i].X, picked[i].Y, zoom, unsure));
            }
        }

        return result;
    }

    private static void Simplify(List<TrackSample> s, int a, int b, double tol, bool[] keep)
    {
        if (b - a < 2)
        {
            return;
        }

        var worst = -1;
        var worstDist = tol;
        for (var i = a + 1; i < b; i++)
        {
            var u = (s[i].Time - s[a].Time) / Math.Max(1e-9, s[b].Time - s[a].Time);
            var x = s[a].X + (s[b].X - s[a].X) * u;
            var y = s[a].Y + (s[b].Y - s[a].Y) * u;
            var d = Math.Max(Math.Abs(s[i].X - x), Math.Abs(s[i].Y - y));
            if (d > worstDist)
            {
                worstDist = d;
                worst = i;
            }
        }

        if (worst < 0)
        {
            return;
        }

        keep[worst] = true;
        Simplify(s, a, worst, tol, keep);
        Simplify(s, worst, b, tol, keep);
    }
}

/// <summary>Liest Bilder eines Clips als kleine Graustufen-Bilder per FFmpeg (für die Verfolgung).</summary>
public static class GrayFrameReader
{
    /// <summary>Normale Breite der Bilder fürs Verfolgen.</summary>
    public const int Width = 480;

    /// <summary>Höchstens so breit, auch bei kleinen Objekten (Tempo).</summary>
    public const int MaxWidth = 1600;

    /// <summary>So groß soll das Objekt im Verfolgen-Bild mindestens sein (Pixel, kürzere Seite).</summary>
    public const double MinObjectPixels = 28;

    /// <summary>
    /// Breite der Bilder fürs Verfolgen: 480, bei kleinen Objekten so viel mehr, dass der Rahmen mind. ~28 px hat
    /// (Kev 12.12.2026: kleine Objekte gingen schlecht), höchstens 1600 bzw. Originalbreite. Immer gerade.
    /// </summary>
    public static int WidthFor(int sourceWidth, int sourceHeight, double boxW, double boxH)
    {
        var aspect = sourceWidth > 0 && sourceHeight > 0 ? (double)sourceHeight / sourceWidth : 9.0 / 16;
        var shortSide = Math.Min(boxW, boxH * aspect); // als Anteil der Breite
        var wanted = shortSide > 0 ? MinObjectPixels / shortSide : Width;
        var max = sourceWidth > 0 ? Math.Min(MaxWidth, sourceWidth) : MaxWidth;
        var w = Math.Clamp(wanted, Width, Math.Max(Width, max));
        return (int)Math.Round(w / 2) * 2;
    }
    public const double Fps = 30;

    /// <summary>Bilder ab start (Sekunden) für höchstens duration Sekunden. Höhe passend zum Seitenverhältnis (gerade).</summary>
    public static async IAsyncEnumerable<GrayFrame> ReadAsync(
        string ffmpeg,
        string file,
        double start,
        double duration,
        int sourceWidth,
        int sourceHeight,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default,
        int width = Width)
    {
        var height = sourceWidth > 0 && sourceHeight > 0
            ? Math.Max(2, (int)Math.Round(width * (double)sourceHeight / sourceWidth / 2) * 2)
            : Math.Max(2, (int)Math.Round(width * 9.0 / 16 / 2) * 2);
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[]
        {
            "-hide_banner", "-loglevel", "error",
            "-ss", start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            "-i", file,
            "-t", duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            "-an", "-vf", $"fps={Fps.ToString(System.Globalization.CultureInfo.InvariantCulture)},scale={width}:{height}:flags=area,format=gray",
            "-f", "rawvideo", "pipe:1",
        })
        {
            info.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = info };
        process.Start();
        _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var size = width * height;
        var stream = process.StandardOutput.BaseStream;
        var index = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var buffer = new byte[size];
                var read = 0;
                while (read < size)
                {
                    var n = await stream.ReadAsync(buffer.AsMemory(read, size - read), cancellationToken).ConfigureAwait(false);
                    if (n == 0)
                    {
                        yield break;
                    }

                    read += n;
                }

                yield return new GrayFrame(start + index / Fps, width, height, buffer);
                index++;
            }
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    /// <summary>
    /// Ganzer Ablauf: Bilder lesen, verfolgen, bis verloren, maxSeconds oder Abbruch. progress = verfolgte Sekunden.
    /// box = Rahmen als Anteile des Bildes (links, oben, Breite, Höhe).
    /// </summary>
    public static async Task<List<TrackSample>> TrackAsync(
        string ffmpeg,
        string file,
        double start,
        double maxSeconds,
        int sourceWidth,
        int sourceHeight,
        (double X, double Y, double W, double H) box,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var samples = new List<TrackSample>();
        ObjectTracker? tracker = null;
        try
        {
        var width = WidthFor(sourceWidth, sourceHeight, box.W, box.H);
        await foreach (var frame in ReadAsync(ffmpeg, file, start, maxSeconds, sourceWidth, sourceHeight, cancellationToken, width).ConfigureAwait(false))
        {
            if (tracker == null)
            {
                tracker = new ObjectTracker(frame, (
                    (int)Math.Round(box.X * frame.Width),
                    (int)Math.Round(box.Y * frame.Height),
                    (int)Math.Round(box.W * frame.Width),
                    (int)Math.Round(box.H * frame.Height)));
                samples.Add(new TrackSample(frame.Time, box.X + box.W / 2, box.Y + box.H / 2, 1));
                continue;
            }

            var sample = await Task.Run(() => tracker.Next(frame), CancellationToken.None).ConfigureAwait(false);
            if (tracker.Lost)
            {
                break;
            }

            samples.Add(sample);
            progress?.Report(frame.Time - start);
        }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Abgebrochen: was bis hier verfolgt wurde, bleibt.
        }

        // Am Ende hängende unsichere Treffer (kurz bevor verloren) weglassen
        while (samples.Count > 1 && samples[^1].Score < ObjectTracker.LostScore)
        {
            samples.RemoveAt(samples.Count - 1);
        }

        return samples;
    }
}

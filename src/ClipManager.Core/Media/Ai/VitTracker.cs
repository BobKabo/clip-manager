using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ClipManager.Core.Media.Ai;

/// <summary>Ein Farbbild (RGB, 3 Bytes pro Pixel, Zeile für Zeile).</summary>
public sealed record RgbFrame(double Time, int Width, int Height, byte[] Pixels);

/// <summary>
/// Leichter KI-Tracker „VitTrack“ (OpenCV Zoo, Apache 2.0, ~0,7 MB): vergleicht eine Vorlage (Rahmen ×2, 128 px)
/// mit einem Suchbereich (Rahmen ×4, 256 px) und liefert Ort, Größe und Sicherheit. Nachbau von OpenCVs TrackerVit,
/// aber mit RGB-Bildern (so trifft das Modell deutlich besser).
/// </summary>
public sealed class VitTracker : IDisposable
{
    /// <summary>Darunter gilt ein Bild als „nicht gefunden“ (Rahmen bleibt stehen), wie bei OpenCV.</summary>
    public const float FoundScore = 0.2f;

    /// <summary>So viele Bilder hintereinander nicht gefunden = verloren.</summary>
    public const int LostFrames = 15;

    private const int TemplateSize = 128;
    private const int SearchSize = 256;
    private const int MapSize = 16;
    private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
    private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };
    private static readonly float[] Hann = HannWindow();

    private readonly InferenceSession _session;
    private readonly bool _ownsSession;
    private readonly DenseTensor<float> _template;
    private (int X, int Y, int W, int H) _box;
    private int _bad;

    /// <summary>box = Rahmen um das Objekt im ersten Bild (Pixel).</summary>
    public VitTracker(InferenceSession session, RgbFrame first, (int X, int Y, int W, int H) box, bool ownsSession = false)
    {
        _session = session;
        _ownsSession = ownsSession;
        _box = (box.X, box.Y, Math.Max(4, box.W), Math.Max(4, box.H));
        var (crop, size) = Crop(first, _box, 2);
        _template = Blob(crop, size, TemplateSize);
    }

    /// <summary>Wo der Rahmen gerade ist (Pixel).</summary>
    public (int X, int Y, int W, int H) Box => _box;

    public bool Lost => _bad >= LostFrames;

    /// <summary>Nächstes Bild: Mitte (Anteil 0..1) und Sicherheit 0..1 (unter ~0,6 unsicher).</summary>
    public TrackSample Next(RgbFrame frame)
    {
        var (crop, cropSize) = Crop(frame, _box, 4);
        var search = Blob(crop, cropSize, SearchSize);
        using var results = _session.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor("template", _template),
            NamedOnnxValue.CreateFromTensor("search", search),
        });
        float[] conf = null!, size = null!, offset = null!;
        foreach (var r in results)
        {
            var data = r.AsTensor<float>().ToArray();
            switch (r.Name)
            {
                case "output1": conf = data; break;
                case "output2": size = data; break;
                case "output3": offset = data; break;
            }
        }

        var best = -1f;
        var at = 0;
        for (var i = 0; i < MapSize * MapSize; i++)
        {
            var v = conf[i] * Hann[i];
            if (v > best)
            {
                best = v;
                at = i;
            }
        }

        if (best >= FoundScore)
        {
            _bad = 0;
            var mx = at % MapSize;
            var my = at / MapSize;
            const int plane = MapSize * MapSize;
            var cx = (mx + offset[at]) / MapSize;
            var cy = (my + offset[plane + at]) / MapSize;
            var w = size[at];
            var h = size[plane + at];
            var x0 = _box.X + (_box.W - cropSize) / 2;
            var y0 = _box.Y + (_box.H - cropSize) / 2;
            var box = (
                X: (int)Math.Floor((cx - w / 2) * cropSize + x0),
                Y: (int)Math.Floor((cy - h / 2) * cropSize + y0),
                W: (int)Math.Floor(w * cropSize),
                H: (int)Math.Floor(h * cropSize));
            _box = ClipBox(box, frame.Width, frame.Height, 10);
        }
        else
        {
            _bad++;
        }

        // Sicherheit: VitTrack liefert bei gutem Treffer ~0,25–0,45 → auf 0..1 strecken (unter ~0,22 unsicher)
        var score = Math.Clamp((best - 0.1) / 0.2, 0, 1);
        return new TrackSample(
            frame.Time,
            (_box.X + _box.W / 2.0) / frame.Width,
            (_box.Y + _box.H / 2.0) / frame.Height,
            score);
    }

    public void Dispose()
    {
        if (_ownsSession)
        {
            _session.Dispose();
        }
    }

    /// <summary>Quadrat der Seite ceil(sqrt(w·h)·factor) um die Rahmenmitte, außerhalb des Bildes schwarz.</summary>
    internal static (byte[] Pixels, int Size) Crop(RgbFrame frame, (int X, int Y, int W, int H) box, int factor)
    {
        var size = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((double)box.W * box.H) * factor));
        var x1 = box.X + (box.W - size) / 2;
        var y1 = box.Y + (box.H - size) / 2;
        var dst = new byte[size * size * 3];
        var sx0 = Math.Max(0, x1);
        var sx1 = Math.Min(frame.Width, x1 + size);
        if (sx1 <= sx0)
        {
            return (dst, size);
        }

        for (var y = Math.Max(0, y1); y < Math.Min(frame.Height, y1 + size); y++)
        {
            Buffer.BlockCopy(frame.Pixels, (y * frame.Width + sx0) * 3, dst, ((y - y1) * size + sx0 - x1) * 3, (sx1 - sx0) * 3);
        }

        return (dst, size);
    }

    /// <summary>Auf n×n verkleinern/vergrößern (bilinear wie OpenCV), normalisieren, als [1,3,n,n].</summary>
    internal static DenseTensor<float> Blob(byte[] src, int size, int n)
    {
        var t = new DenseTensor<float>(new[] { 1, 3, n, n });
        var buffer = t.Buffer.Span;
        var scale = (double)size / n;
        var i0 = new int[n];
        var i1 = new int[n];
        var f = new float[n];
        for (var i = 0; i < n; i++)
        {
            var s = (i + 0.5) * scale - 0.5;
            var a = (int)Math.Floor(s);
            f[i] = (float)Math.Clamp(s - a, 0, 1);
            if (a < 0)
            {
                a = 0;
                f[i] = 0;
            }

            i0[i] = Math.Min(a, size - 1);
            i1[i] = Math.Min(a + 1, size - 1);
        }

        var plane = n * n;
        for (var y = 0; y < n; y++)
        {
            var r0 = i0[y] * size;
            var r1 = i1[y] * size;
            var fy = f[y];
            for (var x = 0; x < n; x++)
            {
                var fx = f[x];
                for (var c = 0; c < 3; c++)
                {
                    float p00 = src[(r0 + i0[x]) * 3 + c], p01 = src[(r0 + i1[x]) * 3 + c];
                    float p10 = src[(r1 + i0[x]) * 3 + c], p11 = src[(r1 + i1[x]) * 3 + c];
                    var top = p00 + (p01 - p00) * fx;
                    var bottom = p10 + (p11 - p10) * fx;
                    var v = top + (bottom - top) * fy;
                    buffer[c * plane + y * n + x] = (v / 255f - Mean[c]) / Std[c];
                }
            }
        }

        return t;
    }

    private static (int X, int Y, int W, int H) ClipBox((int X, int Y, int W, int H) r, int width, int height, int margin)
    {
        var mx = Math.Min(margin, width);
        var my = Math.Min(margin, height);
        var x1 = Math.Min(Math.Max(0, r.X), width - mx);
        var y1 = Math.Min(Math.Max(0, r.Y), height - my);
        var x2 = Math.Min(Math.Max(mx, r.X + r.W), width);
        var y2 = Math.Min(Math.Max(my, r.Y + r.H), height);
        return (x1, y1, Math.Max(mx, x2 - x1), Math.Max(my, y2 - y1));
    }

    private static float[] HannWindow()
    {
        var h = new double[MapSize];
        for (var i = 0; i < MapSize; i++)
        {
            h[i] = 0.5 * (1 - Math.Cos(2 * Math.PI / (MapSize + 1) * (i + 1)));
        }

        var w = new float[MapSize * MapSize];
        for (var y = 0; y < MapSize; y++)
        {
            for (var x = 0; x < MapSize; x++)
            {
                w[y * MapSize + x] = (float)(h[y] * h[x]);
            }
        }

        return w;
    }
}

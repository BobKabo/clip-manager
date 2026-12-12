using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace ClipManager.Core.Editing;

/// <summary>Wie die Fahrt zu einem Zoom-Keyframe aussieht.</summary>
public enum ZoomMotion
{
    /// <summary>Langsam los, schnell, langsam an (Standard).</summary>
    Smooth,

    /// <summary>Gleichmäßiges Tempo.</summary>
    Linear,

    /// <summary>Kein Übergang, springt sofort.</summary>
    Cut,
}

/// <summary>
/// Ein Zoom-Keyframe („Raute“ in der Zoom-Spur): Ab <see cref="Time"/> fährt das Bild in <see cref="Transition"/> Sekunden
/// vom gerade gezeigten Ausschnitt zu diesem und bleibt dort bis zum nächsten Keyframe.
/// Zoom 1 = ganzes Bild. X/Y = Mitte des Ausschnitts als Anteil des Bildes (0..1). Zeiten in Sekunden im Original.
/// </summary>
public sealed class ZoomKey
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public double Time { get; set; }

    public double Zoom { get; set; } = 2;

    public double X { get; set; } = 0.5;

    public double Y { get; set; } = 0.5;

    public double Transition { get; set; } = ZoomPath.DefaultTransition;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ZoomMotion Motion { get; set; } = ZoomMotion.Smooth;

    public ZoomKey Clone() => (ZoomKey)MemberwiseClone();

    /// <summary>Werte in gültige Grenzen bringen.</summary>
    public void Normalize(double duration)
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            Id = Guid.NewGuid().ToString("N");
        }

        Time = Fix(Time, 0, Math.Max(0, duration), 0);
        Zoom = Fix(Zoom, 1, ZoomPath.MaxZoom, 1);
        X = Fix(X, 0, 1, 0.5);
        Y = Fix(Y, 0, 1, 0.5);
        Transition = Fix(Transition, 0, ZoomPath.MaxTransition, ZoomPath.DefaultTransition);
        if (!Enum.IsDefined(Motion))
        {
            Motion = ZoomMotion.Smooth;
        }
    }

    private static double Fix(double v, double min, double max, double fallback) =>
        double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
}

/// <summary>Ein Ausschnitt: Zoom-Stärke und Mitte (Anteile 0..1).</summary>
public readonly record struct ZoomView(double Zoom, double X, double Y)
{
    public static readonly ZoomView Full = new(1, 0.5, 0.5);

    /// <summary>Breite/Höhe des Ausschnitts als Anteil des Bildes.</summary>
    public double Size => 1 / Zoom;

    /// <summary>Mitte so verschoben, dass der Ausschnitt ganz im Bild liegt.</summary>
    public ZoomView Clamped()
    {
        var z = Math.Clamp(Zoom, 1, ZoomPath.MaxZoom);
        var h = 0.5 / z;
        return new ZoomView(z, Math.Clamp(X, h, 1 - h), Math.Clamp(Y, h, 1 - h));
    }

    /// <summary>Linke obere Ecke des (begrenzten) Ausschnitts als Anteil.</summary>
    public (double Left, double Top) Corner
    {
        get
        {
            var c = Clamped();
            return (c.X - 0.5 / c.Zoom, c.Y - 0.5 / c.Zoom);
        }
    }

    public bool IsFull => Zoom <= 1.0001;
}

/// <summary>
/// Rechnet aus den Zoom-Keyframes den Ausschnitt zu jeder Zeit (Vorschau) und den FFmpeg-Filter (Export).
/// Beide nutzen dieselbe Kurve: Zoom ändert sich gleichmäßig im Logarithmus (fühlt sich gleich schnell an),
/// die Mitte linear, beides nach der Bewegungsart geglättet.
/// </summary>
public static class ZoomPath
{
    public const double MaxZoom = 4;
    public const double MaxTransition = 3;
    public const double DefaultTransition = 0.6;

    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Geglätteter Fortschritt (p von 0 bis 1).</summary>
    public static double Ease(ZoomMotion motion, double p)
    {
        p = Math.Clamp(p, 0, 1);
        return motion switch
        {
            ZoomMotion.Cut => 1,
            ZoomMotion.Linear => p,
            _ => p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2,
        };
    }

    /// <summary>Keyframes nach Zeit, jeweils mit dem Ausschnitt, von dem aus die Fahrt startet.</summary>
    public static IReadOnlyList<(ZoomKey Key, ZoomView From)> Segments(IEnumerable<ZoomKey> keys)
    {
        var sorted = keys.OrderBy(k => k.Time).ToList();
        var result = new List<(ZoomKey, ZoomView)>(sorted.Count);
        var from = ZoomView.Full;
        for (var i = 0; i < sorted.Count; i++)
        {
            result.Add((sorted[i], from));
            if (i + 1 < sorted.Count)
            {
                from = Blend(from, sorted[i], sorted[i + 1].Time);
            }
        }

        return result;
    }

    /// <summary>Ausschnitt bei t (Sekunden im Original), schon so begrenzt, dass er im Bild liegt.</summary>
    public static ZoomView At(IEnumerable<ZoomKey> keys, double t)
    {
        var view = ZoomView.Full;
        foreach (var (key, from) in Segments(keys))
        {
            if (t < key.Time)
            {
                break;
            }

            view = Blend(from, key, t);
        }

        return view.Clamped();
    }

    /// <summary>Zeit, zu der die Fahrt zu diesem Keyframe fertig ist.</summary>
    public static double ArrivalTime(ZoomKey key) => key.Time + (key.Motion == ZoomMotion.Cut ? 0 : key.Transition);

    private static ZoomView Blend(ZoomView from, ZoomKey key, double t)
    {
        var p = key.Motion == ZoomMotion.Cut || key.Transition <= 0 ? 1 : (t - key.Time) / key.Transition;
        var e = Ease(key.Motion, p);
        var z = Math.Exp(Math.Log(from.Zoom) + (Math.Log(key.Zoom) - Math.Log(from.Zoom)) * e);
        return new ZoomView(z, from.X + (key.X - from.X) * e, from.Y + (key.Y - from.Y) * e);
    }

    /// <summary>
    /// FFmpeg-Filter „zoompan“ für den Export, oder null ohne Zoom. offset = Sprungpunkt des Exports
    /// (Zeiten im Filter zählen ab dort). width/height = Bildgröße, fps = Bildrate des Originals.
    /// </summary>
    public static string? Filter(IReadOnlyList<ZoomKey>? keys, double offset, int width, int height, double fps)
    {
        if (keys is not { Count: > 0 } || keys.All(k => k.Zoom <= 1.0001) && Segments(keys).All(s => s.From.IsFull))
        {
            return null;
        }

        var segments = Segments(keys);
        var z = Piecewise(segments, offset, (from, key, e) =>
            Math.Abs(from.Zoom - key.Zoom) < 1e-6
                ? F(key.Zoom)
                : $"exp({F(Math.Log(from.Zoom))}+{F(Math.Log(key.Zoom) - Math.Log(from.Zoom))}*{e})", "1");
        var cx = Piecewise(segments, offset, (from, key, e) => Lerp(from.X, key.X, e), "0.5");
        var cy = Piecewise(segments, offset, (from, key, e) => Lerp(from.Y, key.Y, e), "0.5");

        // zoompan: x/y = linke obere Ecke in Pixeln des Eingangs, "zoom" = gerade berechneter Zoom.
        var x = $"clip(({cx})*iw-iw/zoom/2,0,iw-iw/zoom)";
        var y = $"clip(({cy})*ih-ih/zoom/2,0,ih-ih/zoom)";
        var w = width > 0 ? width - width % 2 : 1920;
        var h = height > 0 ? height - height % 2 : 1080;
        return $"zoompan=z='{z}':x='{x}':y='{y}':d=1:s={w}x{h}:fps={F(fps > 1 ? fps : 60)}";
    }

    private static string Lerp(double a, double b, string e) =>
        Math.Abs(a - b) < 1e-9 ? F(b) : $"{F(a)}+{F(b - a)}*{e}";

    /// <summary>if(lt(it,t0),vorher,if(lt(it,t1),Teil0,…Teil n)) – it = Zeit des Eingangsbildes.</summary>
    private static string Piecewise(
        IReadOnlyList<(ZoomKey Key, ZoomView From)> segments,
        double offset,
        Func<ZoomView, ZoomKey, string, string> part,
        string before)
    {
        var sb = new StringBuilder();
        var closing = 0;
        sb.Append($"if(lt(it,{F(segments[0].Key.Time - offset)}),{before},");
        closing++;
        for (var i = 0; i < segments.Count; i++)
        {
            var (key, from) = segments[i];
            var expr = part(from, key, EaseExpr(key, offset));
            if (i + 1 < segments.Count)
            {
                sb.Append($"if(lt(it,{F(segments[i + 1].Key.Time - offset)}),{expr},");
                closing++;
            }
            else
            {
                sb.Append(expr);
            }
        }

        sb.Append(')', closing);
        return sb.ToString();
    }

    private static string EaseExpr(ZoomKey key, double offset)
    {
        if (key.Motion == ZoomMotion.Cut || key.Transition <= 0)
        {
            return "1";
        }

        var p = $"clip((it-{F(key.Time - offset)})/{F(key.Transition)},0,1)";
        return key.Motion == ZoomMotion.Linear
            ? p
            : $"if(lt({p},0.5),4*pow({p},3),1-pow(2-2*{p},3)/2)";
    }
}

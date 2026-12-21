namespace ClipManager.Core.Editing;

/// <summary>
/// Kurze Stelle für ein GIF: welcher Teil des Clips genommen wird. Rausgeschnittene Stellen fehlen auch im GIF,
/// Zeitlupe/Zeitraffer zählt mit (die Längen hier sind Längen im fertigen GIF).
/// </summary>
public static class ClipSelection
{
    /// <summary>Ohne Auswahl: so viele Sekunden vor dem Abspielkopf …</summary>
    public const double DefaultBefore = 1;

    /// <summary>… und so viele danach.</summary>
    public const double DefaultAfter = 2;

    /// <summary>Ab dieser Länge (fertiges GIF) gibt es einen Hinweis, dass es groß wird.</summary>
    public const double WarnSeconds = 10;

    /// <summary>Länger geht nicht: GIFs werden sonst riesig und das Rechnen dauert ewig.</summary>
    public const double MaxSeconds = 30;

    /// <summary>Die behaltenen Teile von <paramref name="kept"/> zwischen <paramref name="from"/> und <paramref name="to"/>.</summary>
    public static List<TimeRange> KeptWithin(IReadOnlyList<TimeRange> kept, TimeSpan from, TimeSpan to)
    {
        if (to < from)
        {
            (from, to) = (to, from);
        }

        var result = new List<TimeRange>();
        foreach (var range in kept)
        {
            var start = range.Start > from ? range.Start : from;
            var end = range.End < to ? range.End : to;
            if (end - start >= TimeSpan.FromMilliseconds(1))
            {
                result.Add(new TimeRange(start, end));
            }
        }

        return result;
    }

    /// <summary>Länge im fertigen GIF (mit Zeitlupe/Zeitraffer).</summary>
    public static TimeSpan OutputLength(IReadOnlyList<TimeRange> ranges, IReadOnlyList<SpeedRange>? speeds) =>
        SpeedMap.OutputDuration(Pieces(ranges, speeds));

    /// <summary>
    /// Bereich ohne Auswahl: <paramref name="before"/> Sekunden vor bis <paramref name="after"/> Sekunden nach dem
    /// Abspielkopf (gemessen im fertigen Clip, rausgeschnittene Stellen zählen nicht). Am Anfang oder Ende wird er
    /// verschoben statt gekürzt. Ist alles Behaltene kürzer, ist es der ganze behaltene Teil.
    /// </summary>
    public static TimeRange DefaultRange(
        TimeSpan position,
        IReadOnlyList<TimeRange> kept,
        IReadOnlyList<SpeedRange>? speeds = null,
        double before = DefaultBefore,
        double after = DefaultAfter)
    {
        if (kept.Count == 0)
        {
            return new TimeRange(position, position);
        }

        var pieces = Pieces(kept, speeds);
        var total = SpeedMap.OutputDuration(pieces).TotalSeconds;
        var length = before + after;
        if (total <= length)
        {
            return new TimeRange(kept[0].Start, kept[^1].End);
        }

        var at = SpeedMap.ToOutput(pieces, position).TotalSeconds;
        var from = at - before;
        var to = at + after;
        if (from < 0)
        {
            (from, to) = (0, length);
        }
        else if (to > total)
        {
            (from, to) = (total - length, total);
        }

        return new TimeRange(FromOutput(pieces, from, false), FromOutput(pieces, to, true));
    }

    /// <summary>
    /// Wo im Original die Stelle <paramref name="seconds"/> des fertigen Clips liegt. Genau auf einer Grenze zwischen
    /// zwei behaltenen Teilen: Ende des vorderen (<paramref name="preferEnd"/>) oder Anfang des hinteren.
    /// </summary>
    public static TimeSpan FromOutput(IReadOnlyList<SpeedPiece> pieces, double seconds, bool preferEnd)
    {
        if (pieces.Count == 0)
        {
            return TimeSpan.Zero;
        }

        var rest = Math.Max(0, seconds);
        foreach (var piece in pieces)
        {
            var length = piece.Range.Duration.TotalSeconds / piece.Speed;
            if (rest < length - 1e-9 || (preferEnd && rest <= length + 1e-9))
            {
                return piece.Range.Start + TimeSpan.FromSeconds(Math.Min(rest, length) * piece.Speed);
            }

            rest -= length;
        }

        return pieces[^1].Range.End;
    }

    private static IReadOnlyList<SpeedPiece> Pieces(IReadOnlyList<TimeRange> ranges, IReadOnlyList<SpeedRange>? speeds) =>
        speeds is { Count: > 0 }
            ? SpeedMap.Pieces(ranges, speeds)
            : ranges.Select(r => new SpeedPiece(r, 1, false)).ToList();
}

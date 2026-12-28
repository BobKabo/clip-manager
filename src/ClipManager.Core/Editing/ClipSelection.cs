namespace ClipManager.Core.Editing;

/// <summary>
/// Kurze Stelle für ein GIF: welcher Teil des Clips genommen wird. Rausgeschnittene Stellen fehlen auch im GIF,
/// Zeitlupe/Zeitraffer zählt mit (die Längen hier sind Längen im fertigen GIF).
/// </summary>
public static class ClipSelection
{
    /// <summary>Ohne Auswahl: so viele Sekunden vor dem Abspielkopf …</summary>
    public const double DefaultBefore = 0.5;

    /// <summary>… und so viele danach.</summary>
    public const double DefaultAfter = 3.5;

    /// <summary>Ab dieser Länge (fertiges GIF) gibt es einen Hinweis, dass es groß wird.</summary>
    public const double WarnSeconds = 8;

    /// <summary>Länger geht nicht (fertiges GIF): GIFs werden sonst riesig und das Rechnen dauert ewig.</summary>
    public const double MaxSeconds = 30;

    /// <summary>Kürzer lässt sich die Stelle nicht ziehen (im Original gemessen).</summary>
    public const double MinSeconds = 0.5;

    private static readonly TimeSpan Min = TimeSpan.FromSeconds(MinSeconds);

    private static readonly TimeSpan Max = TimeSpan.FromSeconds(MaxSeconds);

    private static readonly TimeSpan Tenth = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Anfang der Stelle verschieben, das Ende bleibt: nicht vor <paramref name="first"/> (Anfang des Clips),
    /// mindestens <see cref="MinSeconds"/> und höchstens <see cref="MaxSeconds"/> lang. Für die Höchstlänge zählt das
    /// fertige GIF: ohne Rausgeschnittenes (<paramref name="kept"/>) und mit Zeitlupe/Zeitraffer.
    /// </summary>
    public static TimeRange MoveStart(
        TimeRange range, TimeSpan start, TimeSpan first, IReadOnlyList<TimeRange>? kept = null, IReadOnlyList<SpeedRange>? speeds = null) =>
        new(Limit(Neat(start, first, first), Later(first, EarliestStart(range.End, kept, speeds)), Later(first, range.End - Min)), range.End);

    /// <summary>Ende der Stelle verschieben, der Anfang bleibt (nicht hinter <paramref name="last"/>, das Ende des Clips).</summary>
    public static TimeRange MoveEnd(
        TimeRange range, TimeSpan end, TimeSpan last, IReadOnlyList<TimeRange>? kept = null, IReadOnlyList<SpeedRange>? speeds = null) =>
        new(range.Start, Limit(Neat(end, last, last), Earlier(last, range.Start + Min), Earlier(last, LatestEnd(range.Start, kept, speeds))));

    /// <summary>Ganze Stelle verschieben, die Länge bleibt.</summary>
    public static TimeRange Shift(TimeRange range, TimeSpan start, TimeSpan first, TimeSpan last)
    {
        var length = Earlier(range.Duration, last - first);
        var from = Limit(Neat(start, first, last - length), first, last - length);
        return new TimeRange(from, from + length);
    }

    /// <summary>
    /// Stelle nach einer Änderung am Clip (neuer Anfang oder neues Ende) wieder zwischen <paramref name="first"/> und
    /// <paramref name="last"/> bringen: was raussteht, fällt weg; bleibt zu wenig übrig, rückt sie hinein. Wird das GIF
    /// länger als <see cref="MaxSeconds"/>, fällt hinten etwas weg.
    /// </summary>
    public static TimeRange Fit(
        TimeRange range, TimeSpan first, TimeSpan last, IReadOnlyList<TimeRange>? kept = null, IReadOnlyList<SpeedRange>? speeds = null)
    {
        var neat = new TimeRange(Neat(range.Start, first, last), Neat(range.End, first, last));
        if (neat.Duration < Tenth)
        {
            neat = new TimeRange(neat.Start, neat.Start + Min); // nur einen Hauch aufgezogen
        }

        var cut = new TimeRange(Limit(neat.Start, first, last), Limit(neat.End, first, last));
        if (LatestEnd(cut.Start, kept, speeds) is var latest && cut.End > latest)
        {
            cut = new TimeRange(cut.Start, latest);
        }

        var least = Earlier(Earlier(Min, neat.Duration), last - first);
        return cut.Duration >= least ? cut : Shift(new TimeRange(cut.Start, cut.Start + Later(least, Earlier(Min, last - first))), cut.Start, first, last);
    }

    /// <summary>Weiter vorne darf eine Stelle bis <paramref name="end"/> nicht anfangen, sonst wird das GIF zu lang.</summary>
    private static TimeSpan EarliestStart(TimeSpan end, IReadOnlyList<TimeRange>? kept, IReadOnlyList<SpeedRange>? speeds)
    {
        if (kept is not { Count: > 0 })
        {
            return end - Max;
        }

        var pieces = Pieces(kept, speeds);
        var from = SpeedMap.ToOutput(pieces, end).TotalSeconds - MaxSeconds;
        return from <= 0 ? TimeSpan.Zero : FromOutput(pieces, from, false);
    }

    /// <summary>Weiter hinten darf eine Stelle ab <paramref name="start"/> nicht aufhören, sonst wird das GIF zu lang.</summary>
    private static TimeSpan LatestEnd(TimeSpan start, IReadOnlyList<TimeRange>? kept, IReadOnlyList<SpeedRange>? speeds)
    {
        if (kept is not { Count: > 0 })
        {
            return start + Max;
        }

        var pieces = Pieces(kept, speeds);
        var to = SpeedMap.ToOutput(pieces, start).TotalSeconds + MaxSeconds;
        return to >= SpeedMap.OutputDuration(pieces).TotalSeconds ? TimeSpan.MaxValue : FromOutput(pieces, to, true);
    }

    /// <summary>
    /// Auf Zehntelsekunden runden, damit Zeiten und Länge auf der Karte genau zusammenpassen. Dicht am Anfang oder Ende
    /// des Clips rastet es dort ein.
    /// </summary>
    private static TimeSpan Neat(TimeSpan t, TimeSpan first, TimeSpan last) =>
        (t - first).Duration() < Tenth / 2 ? first
        : (t - last).Duration() < Tenth / 2 ? last
        : TimeSpan.FromMilliseconds(Math.Round(t.TotalMilliseconds / 100) * 100);

    private static TimeSpan Limit(TimeSpan value, TimeSpan lowest, TimeSpan highest) =>
        highest <= lowest ? lowest : value < lowest ? lowest : value > highest ? highest : value;

    private static TimeSpan Earlier(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static TimeSpan Later(TimeSpan a, TimeSpan b) => a > b ? a : b;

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

    /// <summary>
    /// Hinten kürzen, bis im Ergebnis höchstens <paramref name="seconds"/> übrig sind (ohne Rausgeschnittenes, mit
    /// Zeitlupe/Zeitraffer). Ist die Stelle schon kurz genug, bleibt sie, wie sie ist.
    /// </summary>
    public static TimeRange Shorten(TimeRange range, IReadOnlyList<TimeRange> kept, IReadOnlyList<SpeedRange>? speeds, double seconds)
    {
        var pieces = Pieces(KeptWithin(kept, range.Start, range.End), speeds);
        return SpeedMap.OutputDuration(pieces).TotalSeconds <= seconds ? range : new TimeRange(range.Start, FromOutput(pieces, seconds, true));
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

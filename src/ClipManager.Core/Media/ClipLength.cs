using System.Text.Json;
using ClipManager.Core.Editing;

namespace ClipManager.Core.Media;

/// <summary>
/// Wie lang ein Clip wirklich ist. Der Windows-Player meldet bei normalen MP4 und MKV nur ganze Sekunden und rundet
/// dabei ab (6,5 s → 6 s, unter Windows gemessen am 27.12.2026), dadurch fehlte im Editor bis zu eine Sekunde am Ende.
/// </summary>
public static class ClipLength
{
    private const double Tolerance = 0.001;

    /// <summary>Genaue Länge aus ffprobe, nur ohne sie die des Windows-Players. Null = unbekannt.</summary>
    public static TimeSpan? Best(TimeSpan? probed, TimeSpan? player) =>
        probed > TimeSpan.Zero ? probed : player > TimeSpan.Zero ? player : null;

    /// <summary>
    /// Wohin der Windows-Player für die Stelle <paramref name="t"/> springen soll. Hört das Bild vor dem Ton auf, springt er
    /// dahinter auf den Anfang des Clips (gemessen), deshalb höchstens bis zum letzten Bild.
    /// </summary>
    public static TimeSpan PlayerPosition(TimeSpan t, TimeSpan? videoEnd, double fps)
    {
        if (videoEnd is not { } end || end <= TimeSpan.Zero)
        {
            return t;
        }

        var last = end - TimeSpan.FromSeconds(0.5 / (fps > 1 ? fps : 60));
        return t <= last ? t : last > TimeSpan.Zero ? last : TimeSpan.Zero;
    }

    /// <summary>
    /// Schnitte, die noch mit der abgerundeten Länge gespeichert wurden: Was dort bis zum Clip-Ende ging (Ende, Unschärfe,
    /// stumme Stellen …), geht jetzt bis zum echten Ende. Was früher aufhört, bleibt. Ändert <paramref name="state"/> nicht.
    /// </summary>
    public static ClipEditState ExtendToEnd(ClipEditState state, TimeSpan duration)
    {
        var end = duration.TotalSeconds;
        var old = state.Length ?? Math.Floor(end);
        if (old <= 0 || end - old <= Tolerance || end - old >= 1 || state.Out > old + Tolerance)
        {
            return state;
        }

        double Fix(double t) => Math.Abs(t - old) <= Tolerance ? end : t;
        void FixRange(double[]? range)
        {
            if (range is { Length: >= 2 })
            {
                range[1] = Fix(range[1]);
            }
        }

        var copy = JsonSerializer.Deserialize<ClipEditState>(JsonSerializer.Serialize(state))!;
        copy.Out = Fix(copy.Out);
        copy.Length = end;
        copy.Overlays?.ForEach(o => { if (o != null) { o.End = Fix(o.End); } });
        copy.EffectRanges?.ForEach(r => { if (r != null) { r.End = Fix(r.End); } });
        copy.Speeds?.ForEach(FixRange);
        foreach (var track in copy.Tracks ?? new())
        {
            track?.Muted?.ForEach(FixRange);
            track?.Ducked?.ForEach(FixRange);
        }

        return copy;
    }
}

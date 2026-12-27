namespace ClippyRekorder;

/// <summary>
/// Merkt, wenn vom Mikro gar nichts mehr ankommt (abgesteckt, stumm, falsches Gerät). Meldet sich alle 10 s, solange das so ist.
/// Ab wann wirklich gewarnt wird, entscheidet das Tray-Programm.
/// </summary>
internal sealed class MicWatch
{
    private const int ReportSeconds = 10;

    private long _since;
    private int _reported;

    /// <summary>Wie beim OBS-Skript: idle, ok, silent oder none (kein Mikro eingestellt).</summary>
    public string State { get; private set; } = "idle";

    public (string Event, int Seconds)? Check(IEnumerable<Strip> microphones, long now)
    {
        var all = microphones.ToList();
        if (all.Count == 0)
        {
            var over = Stop();
            State = "none";
            return over;
        }

        if (_since == 0)
        {
            _since = now;
        }

        // Bei mehreren Mikros reicht eins, das zu hören ist. Stummgeschaltet kommt nichts in den Clip, das zählt als still
        var heard = all.Where(s => !s.Wanted.Muted).Max(s => s.Meter?.Heard);
        if (heard is { } last && now - last < ReportSeconds * 1000)
        {
            _since = now;
            State = "ok";
            return Over("micok");
        }

        var quiet = (int)((now - Math.Max(_since, heard ?? 0)) / 1000);
        if (quiet < _reported + ReportSeconds)
        {
            return null;
        }

        State = "silent";
        _reported = quiet;
        return ("mic", quiet);
    }

    /// <summary>Aufnahme zu Ende: nichts mehr zu warnen.</summary>
    public (string Event, int Seconds)? Stop()
    {
        _since = 0;
        State = "idle";
        return Over("micoff");
    }

    private (string Event, int Seconds)? Over(string name)
    {
        var warned = _reported > 0;
        _reported = 0;
        return warned ? (name, 0) : null;
    }
}

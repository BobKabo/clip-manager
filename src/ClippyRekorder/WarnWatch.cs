namespace ClippyRekorder;

/// <summary>Warum gerade nichts aufgenommen wird.</summary>
internal enum Standstill
{
    None,

    /// <summary>Pause oder OBS läuft. Vielleicht vergessen.</summary>
    OnHold,

    /// <summary>Das Spiel läuft, aber sein Bild kommt nicht an.</summary>
    NoPicture,

    /// <summary>Die Aufnahme kommt nicht in Gang.</summary>
    Failed,
}

/// <summary>
/// Jemand spielt, und es wird nichts aufgenommen: Wann ist eine Warnung dran? Höchstens eine pro Spielstart, und nur, wenn man das Spiel
/// wirklich vor sich hat. Beim Laden und beim Raus- und Reintabben fehlt das Bild oft kurz, das ist noch kein Fehler.
/// </summary>
internal sealed class WarnWatch
{
    /// <summary>So lange muss man schon spielen und so lange muss es schon klemmen.</summary>
    private const long After = 10000;

    /// <summary>Bis zum ersten Bild dürfen Spiele länger brauchen.</summary>
    private const long AfterPicture = 20000;

    private readonly HashSet<(string Path, uint Process)> _warned = [];
    private readonly HashSet<(string Path, uint Process)> _recorded = [];
    private (string Path, uint Process)? _front;
    private Standstill _why;
    private long _frontSince, _whySince;

    /// <summary>Etwa jede Sekunde.</summary>
    /// <param name="front">Das Spiel, das gerade vorne ist, null = keins.</param>
    /// <param name="why">Was klemmt, <see cref="Standstill.None"/> = es wird aufgenommen oder gerade erst angefangen.</param>
    /// <param name="recording">Ein Clip käme jetzt.</param>
    public bool IsDue(Game? front, Standstill why, bool recording, long now)
    {
        if (why != _why)
        {
            (_why, _whySince) = (why, now);
        }

        // Nur wegen Vollbild erkannt, kann auch ein Programm sein: dafür keinen Alarm
        if (front is not { Certain: true })
        {
            _front = null;
            return false;
        }

        var key = (front.Path, front.Process);
        if (key != _front)
        {
            (_front, _frontSince) = (key, now);
        }

        if (recording)
        {
            _recorded.Add(key);
        }

        // Wer mitten im Spiel auf Pause drückt oder OBS öffnet, weiß das
        if (recording || why == Standstill.None || why == Standstill.OnHold && _recorded.Contains(key))
        {
            return false;
        }

        return now - _frontSince >= (why == Standstill.NoPicture ? AfterPicture : After) && now - _whySince >= (why == Standstill.NoPicture ? 0 : After)
            && _warned.Add(key);
    }
}

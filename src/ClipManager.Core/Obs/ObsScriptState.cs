namespace ClipManager.Core.Obs;

/// <summary>Stand eines Clippy-Skripts in einer OBS-Szenensammlung.</summary>
public enum ObsScriptState
{
    /// <summary>OBS oder die Szenensammlung wurde nicht gefunden.</summary>
    NoCollection,

    /// <summary>Nicht eingetragen.</summary>
    Missing,

    /// <summary>Eine andere Kopie ist eingetragen (die Clippy nicht aktuell halten kann).</summary>
    OtherCopy,

    /// <summary>Clippys eigene Fassung ist eingetragen.</summary>
    Ready,
}

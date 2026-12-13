namespace ClipManager.Core.Editing;

/// <summary>
/// Ein VST3-Plugin auf einer Tonspur (oder auf allen Spuren zusammen = <see cref="AllTracks"/>).
/// Mehrere Plugins einer Spur laufen in der Reihenfolge der Liste (<see cref="EditTimeline.Effects"/>) von oben nach unten,
/// vor Lautstärke und stummen Stellen (wie ein Insert im DAW).
/// </summary>
public sealed class AudioEffect
{
    /// <summary>Spur-Nummer für „Alle Spuren“: wirkt auf den fertigen Mix.</summary>
    public const int AllTracks = -1;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Spur (0 = erste) oder <see cref="AllTracks"/>.</summary>
    public int Track { get; set; }

    /// <summary>Pfad der .vst3-Datei bzw. des .vst3-Ordners.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Klassen-ID des Plugins in der .vst3 (eine Datei kann mehrere Plugins enthalten).</summary>
    public string ClassId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Vendor { get; set; } = string.Empty;

    /// <summary>Aus = umgangen (Ton läuft unverändert durch).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gespeicherte Einstellungen des Plugins (Base64), null = Standard.</summary>
    public string? State { get; set; }

    public AudioEffect Clone() => (AudioEffect)MemberwiseClone();

    /// <summary>Inhaltlich gleich (für „ist etwas geändert“).</summary>
    public bool SameAs(AudioEffect other) =>
        Id == other.Id && Track == other.Track && Path == other.Path && ClassId == other.ClassId
        && Enabled == other.Enabled && State == other.State;
}

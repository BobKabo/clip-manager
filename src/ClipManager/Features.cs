namespace ClipManager;

/// <summary>
/// Schalter für Funktionen, die vorübergehend ausgeblendet sind. Der Code bleibt drin,
/// zum Wiedereinschalten nur den Wert ändern.
/// </summary>
public static class Features
{
    /// <summary>
    /// Zeichen-Werkzeuge (Objekte im Video: Box, Kreis, Unschärfe, Text, Bild, Objekt-Spur).
    /// Aus = Stift-Knopf, Umschalter Ton/Objekte und „… hier einfügen“ im Menü weg, vorhandene Objekte
    /// werden weder angezeigt noch exportiert, bleiben aber gespeichert.
    /// </summary>
    public static bool Overlays { get; } = true;

    /// <summary>
    /// Freihand-Stift („malen“) in den Zeichen-Werkzeugen. Aus seit 12.12.2026 (Kev: „noch broken“).
    /// Aus = kein Stift-Eintrag mehr im Werkzeug-Menü; schon gemalte Striche bleiben normale Objekte
    /// (sichtbar, verschieb-/löschbar, werden exportiert).
    /// </summary>
    public static bool PenTool { get; } = false;
}

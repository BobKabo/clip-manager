namespace ClipManager;

/// <summary>
/// Schalter für Funktionen, die vorübergehend ausgeblendet sind. Der Code bleibt drin,
/// zum Wiedereinschalten nur den Wert ändern.
/// </summary>
public static class Features
{
    /// <summary>
    /// Zeichen-Werkzeuge (Objekte im Video: Box, Kreis, Unschärfe, Text, Stift, Bild).
    /// Aus seit 12.12.2026 (Kev: „noch broken“). Aus = Stift-Knopf, Umschalter Ton/Objekte und
    /// „… hier einfügen“ im Menü weg, vorhandene Objekte werden weder angezeigt noch exportiert,
    /// bleiben aber gespeichert (kommen beim Wiedereinschalten zurück).
    /// </summary>
    public static bool Overlays { get; } = false;
}

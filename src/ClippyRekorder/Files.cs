namespace ClippyRekorder;

/// <summary>Wo alles liegt. Clippy, das Tray-Programm und die Aufnahme sind eigene Programme und treffen sich nur an diesen Dateien.</summary>
internal static class Files
{
    /// <summary>Nur zum Testen: anderer Ordner statt %AppData%\Clippy-eyt.</summary>
    private static readonly string? Test = Environment.GetEnvironmentVariable("CLIPPY_REKORDER_DATEN");

    private static readonly string Shared = Test ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clippy-eyt");

    private static readonly string Own = Test ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clippy-eyt", "aufnahme");

    /// <summary>Schreibt Clippy, die Aufnahme liest nur.</summary>
    public static string Settings { get; } = Path.Combine(Shared, "aufnahme.json");

    /// <summary>„de“ oder „en“, schreibt Clippy.</summary>
    public static string Language { get; } = Path.Combine(Shared, "sprache.txt");

    /// <summary>Schreibt die Aufnahme, Clippy und das Tray-Programm lesen nur.</summary>
    public static string Status { get; } = Path.Combine(Shared, "aufnahme-stand.txt");

    public static string LogFolder => Own;

    public static string Program { get; } = AppContext.BaseDirectory;

    /// <summary>
    /// Absichtlich ein Pfad, den es nie geben kann, denn der „Ordner“ davor ist eine Datei. OBS-Module bekommen ihn als Platz für eigene
    /// Dateien. Das Modul für die Spielaufnahme fragt sonst bei jedem Start bei obsproject.com nach einer neuen Liste mit Spiele-Problemen.
    /// Ohne Platz dafür fängt es gar nicht erst an. Die Liste, die OBS mitbringt, benutzt es trotzdem.
    /// </summary>
    public static string NoModuleFolder => (Environment.ProcessPath ?? Path.Combine(Program, "obs.dll")) + "/kein-ordner";
}

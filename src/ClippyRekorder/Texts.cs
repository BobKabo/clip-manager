using System.Globalization;

namespace ClippyRekorder;

/// <summary>
/// Sprache der Meldungen. Der deutsche Text im Code ist zugleich der Schlüssel. Clippy schreibt seine Sprache in
/// <c>sprache.txt</c>, ohne Clippy gilt die von Windows. Das Protokoll und die Zustände für Clippy bleiben, wie sie sind.
/// </summary>
internal static class Texts
{
    public static bool English { get; } = ReadLanguage() == "en";

    public static string T(string german) => English && Table.TryGetValue(german, out var english) ? english : german;

    /// <summary>Mit eingesetzten Werten, der Schlüssel hat dafür {0}, {1} …</summary>
    public static string F(FormattableString text) => string.Format(CultureInfo.CurrentCulture, T(text.Format), text.GetArguments());

    private static string ReadLanguage()
    {
        try
        {
            return File.ReadAllText(Files.Language).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en";
        }
    }

    private static readonly Dictionary<string, string> Table = new()
    {
        ["Die Aufnahme wurde unterbrochen, sie startet gleich neu."] = "The recording was interrupted and will restart in a moment.",
        ["Es ist kein Clip-Ordner eingestellt."] = "No clip folder is set.",
        ["Die Aufnahme ist pausiert."] = "The recording is paused.",
        ["OBS läuft gerade, solange ruht die Aufnahme hier."] = "OBS is running, so recording here is on hold.",
        ["Aufnahme ist pausiert"] = "Recording is paused",
        ["OBS läuft, Clippy ruht"] = "OBS is running, Clippy is on hold",
        ["Kein Bild von {0}"] = "No picture from {0}",
        ["Es läuft gerade kein Spiel."] = "No game is running right now.",
        ["Die Datei ließ sich nicht schreiben. Ist der Datenträger voll oder der Ordner gesperrt?"] = "The file could not be written. Is the disk full or the folder locked?",
        ["Das Speichern hat zu lange gedauert. Die Aufnahme startet neu."] = "Saving took too long. The recording is restarting.",
        ["Der Clip-Ordner ist gerade nicht erreichbar oder gesperrt."] = "The clip folder can't be reached or is locked.",
        ["Da ist etwas schiefgegangen. Genaueres steht im Protokoll."] = "Something went wrong. Details are in the log.",
        ["Der Aufnahme-Kern fehlt. Installier Clippy bitte neu."] = "The recording core is missing. Please reinstall Clippy.",
        ["Der Aufnahme-Kern startet nicht."] = "The recording core doesn't start.",
        ["Der Aufnahme-Kern ist unvollständig. Installier Clippy bitte neu."] = "The recording core is incomplete. Please reinstall Clippy.",
        ["Die Grafikkarte kann das nicht aufnehmen. Ist der Grafiktreiber aktuell?"] = "The graphics card can't record this. Is the graphics driver up to date?",
        ["Das Bild ließ sich nicht einrichten (OBS-Fehler {0})."] = "The picture could not be set up (OBS error {0}).",
        ["Der Ton ließ sich nicht einrichten."] = "The sound could not be set up.",
        ["Weder die Grafikkarte noch der Prozessor kann gerade aufnehmen. Schließ andere Aufnahme-Programme und versuch es nochmal."] = "Neither the graphics card nor the processor can record right now. Close other recording programs and try again.",
        ["Das VST-Plugin „{0}“ hat die Aufnahme abstürzen lassen und bleibt deshalb aus. Der Rest läuft weiter."] = "The VST plugin “{0}” crashed the recording and stays off for that reason. Everything else keeps running.",
    };
}

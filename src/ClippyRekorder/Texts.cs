using System.Globalization;

namespace ClippyRekorder;

/// <summary>
/// Sprache der Oberfläche. Der deutsche Text im Code ist zugleich der Schlüssel. Clippy schreibt seine Sprache in
/// <c>sprache.txt</c>, ohne Clippy gilt die von Windows.
/// Spurnamen im Clip und die Zustände für Clippy bleiben immer Deutsch, übersetzt wird nur die Anzeige.
/// </summary>
internal static class Texts
{
    private static readonly bool English = ReadLanguage() == "en";

    public static string T(string german) => English && Table.TryGetValue(german, out var english) ? english : german;

    /// <summary>Mit eingesetzten Werten, der Schlüssel hat dafür {0}, {1} …</summary>
    public static string F(FormattableString text) => string.Format(CultureInfo.CurrentCulture, T(text.Format), text.GetArguments());

    private static string ReadLanguage()
    {
        try
        {
            return File.ReadAllText(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clippy-eyt", "sprache.txt")).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en";
        }
    }

    private static readonly Dictionary<string, string> Table = new()
    {
        ["Clippy Aufnahme"] = "Clippy Recording",
        ["Der Clip-Ordner ist gerade nicht erreichbar oder gesperrt. Wähle einen anderen."] = "The clip folder can't be reached or is locked. Choose another one.",
        ["Da ist etwas schiefgegangen. Genaueres steht im Protokoll."] = "Something went wrong. Details are in the log.",
        ["Startet …"] = "Starting …",
        ["Nimmt nicht auf"] = "Not recording",
        ["Die Aufnahme wurde unterbrochen. Mehr steht im Protokoll."] = "The recording was interrupted. More in the log.",
        ["Nimmt Bildschirm auf"] = "Recording screen",
        ["Wartet auf Spiel"] = "Waiting for a game",
        ["Clip speichern"] = "Save clip",
        ["Die Aufnahme ist abgestürzt. Was passiert ist, steht hier:\n{0}"] = "The recording crashed. What happened is written here:\n{0}",
        ["Die Datei ließ sich nicht schreiben. Ist der Datenträger voll oder der Ordner gesperrt?"] = "The file could not be written. Is the disk full or the folder locked?",
        ["Der letzte Clip wird noch gespeichert."] = "The last clip is still being saved.",
        ["Der Rekorder läuft nicht."] = "The recorder isn't running.",
        ["Das Speichern hat zu lange gedauert. Der Puffer startet neu."] = "Saving took too long. The buffer is restarting.",
        ["Die Datei ist unvollständig. Ist der Datenträger voll?"] = "The file is incomplete. Is the disk full?",
        ["Weder die Grafikkarte noch der Prozessor kann gerade aufnehmen. Schließ andere Aufnahme-Programme und versuch es nochmal."] = "Neither the graphics card nor the processor can record right now. Close other recording programs and try again.",
        ["Aufnahme öffnen"] = "Open recording",
        ["Clippy öffnen"] = "Open Clippy",
        ["Aufnahme beenden"] = "Quit recording",
        ["Nimmt auf: {0}"] = "Recording: {0}",
        ["Erkannt: {0}"] = "Detected: {0}",
        ["Clip nicht gespeichert. {0}"] = "Clip not saved. {0}",
        ["Der Aufnahme-Kern fehlt. Installier Clippy bitte neu."] = "The recording core is missing. Please reinstall Clippy.",
    };
}

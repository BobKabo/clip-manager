using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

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

    /// <summary>Übersetzt alles, was fest im XAML steht.</summary>
    public static void Translate(DependencyObject element)
    {
        if (!English)
        {
            return;
        }

        if (AutomationProperties.GetName(element) is { Length: > 0 } name)
        {
            AutomationProperties.SetName(element, T(name));
        }

        switch (element)
        {
            case Window window:
                window.Title = T(window.Title);
                break;
            case ContentControl { Content: string text } control:
                control.Content = T(text);
                break;
            case Run run:
                run.Text = T(run.Text);
                break;
            case TextBlock { Text.Length: > 0, Inlines.Count: <= 1 } block:
                block.Text = T(block.Text);
                return;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().ToList())
        {
            Translate(child);
        }
    }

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
        ["/aufnahme"] = "/recording",
        ["Das ist kein Spiel"] = "This isn't a game",
        ["geht auch im Spiel"] = "also works in-game",
        ["Noch kein Clip"] = "No clip yet",
        ["Dein letzter Clip erscheint hier."] = "Your latest clip shows up here.",
        ["Kein Spiel erfasst, das Bild ist vermutlich schwarz."] = "No game captured, the picture is probably black.",
        ["Tonspuren im Clip"] = "Audio tracks in the clip",
        ["Clip-Ordner"] = "Clip folder",
        ["Öffnen"] = "Open",
        ["Ändern"] = "Change",
        ["Clip-Ordner öffnen"] = "Open clip folder",
        ["Clip-Ordner ändern"] = "Change clip folder",
        ["Protokoll öffnen"] = "Open log",
        ["EINSTELLUNGEN"] = "SETTINGS",
        ["Gelten sofort. Bei jeder Änderung fängt der Puffer von vorne an."] = "Apply right away. Every change starts the buffer over.",
        ["Bild"] = "Picture",
        ["Clip-Taste"] = "Clip key",
        ["Aus Liste"] = "From list",
        ["Clip-Länge"] = "Clip length",
        ["Qualität"] = "Quality",
        ["Auf eigener Tonspur"] = "On its own audio track",
        ["Liste leeren"] = "Clear list",
        ["Alles"] = "Everything",
        ["Spiel"] = "Game",
        ["Mikro"] = "Mic",
        ["Musik"] = "Music",
        ["PC-Ton"] = "PC audio",
        ["Nur das Spiel"] = "Only the game",
        ["Ganzer Bildschirm"] = "Whole screen",
        ["Spart Platz"] = "Saves space",
        ["Mittel"] = "Medium",
        ["Hoch"] = "High",
        ["Nimmt im Hintergrund weiter auf. Beenden kannst du es über das Symbol neben der Uhr."] = "Keeps recording in the background. You can quit it with the icon next to the clock.",
        ["Der alte Testrekorder läuft auch noch. Mach ihn zu, sonst speichern beide denselben Clip."] = "The old test recorder is still running too. Close it, otherwise both save the same clip.",
        ["OBS läuft auch gerade. Mach es zu, sonst bekommt Clippy vielleicht kein Spielbild."] = "OBS is running too. Close it, otherwise Clippy might not get a picture of the game.",
        ["Clip nicht gespeichert"] = "Clip not saved",
        ["{0:0.0} MB · {1} Tonspuren · Klick zeigt die Datei"] = "{0:0.0} MB · {1} audio tracks · click shows the file",
        ["Der Clip-Ordner ist gerade nicht erreichbar oder gesperrt. Wähle einen anderen."] = "The clip folder can't be reached or is locked. Choose another one.",
        ["Da ist etwas schiefgegangen. Genaueres steht im Protokoll."] = "Something went wrong. Details are in the log.",
        ["Startet neu …"] = "Restarting …",
        ["Startet …"] = "Starting …",
        ["Gleich geht es los."] = "Just a moment.",
        ["Nimmt nicht auf"] = "Not recording",
        ["Die Aufnahme wurde unterbrochen. Mehr steht im Protokoll."] = "The recording was interrupted. More in the log.",
        ["Nimmt Bildschirm auf"] = "Recording screen",
        ["Alles auf dem Hauptmonitor landet im Clip."] = "Everything on your main monitor ends up in the clip.",
        ["Nimmt auf:"] = "Recording:",
        ["Erkannt:"] = "Detected:",
        ["Das Bild kommt gleich."] = "The picture is on its way.",
        ["Vom Spiel kommt kein Bild. Stell rechts auf „Ganzer Bildschirm“. Läuft es als Administrator, starte auch Clippy so."] = "No picture from the game. Choose “Whole screen” in the settings. If the game runs as administrator, start Clippy that way too.",
        ["Wartet auf Spiel"] = "Waiting for a game",
        ["Bereit. Starte dein Spiel, der Rest geht von selbst."] = "Ready. Start your game, the rest happens by itself.",
        ["{0} von {1} s bereit"] = "{0} of {1} s ready",
        ["Speichert …"] = "Saving …",
        ["Gespeichert"] = "Saved",
        ["Clip speichern"] = "Save clip",
        ["Nochmal versuchen"] = "Try again",
        ["Ein voller Clip hat ungefähr {0:0} MB. So viel Arbeitsspeicher braucht der Rekorder auch."] = "A full clip is about {0:0} MB. The recorder needs that much memory too.",
        ["Zählt nicht als Spiel: {0}"] = "Doesn't count as a game: {0}",
        ["Programm für {0}"] = "Program for {0}",
        ["Aus"] = "Off",
        ["Anderes Programm …"] = "Other program …",
        ["Programme|*.exe"] = "Programs|*.exe",
        ["Drück eine Taste …"] = "Press a key …",
        ["{0} · Ändern"] = "{0} · Change",
        ["Auch Maus 4 und 5 (Daumentasten), dafür die Maus über dem Fenster lassen. Esc bricht ab."] = "Mouse 4 and 5 (thumb buttons) work too, keep the mouse over the window for that. Esc cancels.",
        ["Achtung: Diese Taste speichert auch beim Schreiben jedes Mal einen Clip."] = "Careful: this key also saves a clip every time you type it.",
        ["Die Taste geht nicht. Nimm eine F-Taste, einen Buchstaben, eine Ziffer oder Maus 4/5."] = "This key doesn't work. Use an F key, a letter, a digit or mouse 4/5.",
        ["Wohin sollen die Clips?"] = "Where should the clips go?",
        ["Die Datei liegt nicht mehr im Clip-Ordner."] = "The file is no longer in the clip folder.",
        ["Das lässt sich gerade nicht öffnen."] = "This can't be opened right now.",
        ["Die Aufnahme ist abgestürzt. Was passiert ist, steht hier:\n{0}"] = "The recording crashed. What happened is written here:\n{0}",
        ["Der OBS-Kern fehlt. Bitte das ZIP ganz entpacken und das Programm aus diesem Ordner starten."] = "The OBS core is missing. Please extract the whole ZIP and start the program from that folder.",
        ["Die Datei ließ sich nicht schreiben. Ist der Datenträger voll oder der Ordner gesperrt?"] = "The file could not be written. Is the disk full or the folder locked?",
        ["Der letzte Clip wird noch gespeichert."] = "The last clip is still being saved.",
        ["Der Rekorder läuft nicht."] = "The recorder isn't running.",
        ["Das Speichern hat zu lange gedauert. Der Puffer startet neu."] = "Saving took too long. The buffer is restarting.",
        ["Die Datei ist unvollständig. Ist der Datenträger voll?"] = "The file is incomplete. Is the disk full?",
        ["Weder die Grafikkarte noch der Prozessor kann gerade aufnehmen. Schließ andere Aufnahme-Programme und versuch es nochmal."] = "Neither the graphics card nor the processor can record right now. Close other recording programs and try again.",
        ["Aufnahme öffnen"] = "Open recording",
        ["Clippy öffnen"] = "Open Clippy",
        ["Aufnahme beenden"] = "Quit recording",
        ["Maus 4"] = "Mouse 4",
        ["Maus 5"] = "Mouse 5",
        ["Einfg"] = "Ins",
        ["Pos1"] = "Home",
        ["Ende"] = "End",
        ["Bild auf"] = "Page up",
        ["Bild ab"] = "Page down",
        ["Rollen"] = "Scroll lock",
    };
}

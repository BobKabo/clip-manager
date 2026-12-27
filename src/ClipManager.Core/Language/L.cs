using System.Globalization;
using System.Text;

namespace ClipManager.Core.Language;

/// <summary>
/// Sprache der Oberfläche. Der deutsche Text im Code ist zugleich der Schlüssel, die englischen Texte stehen in
/// <c>en.txt</c>. Fehlt dort einer, erscheint er auf Deutsch.
/// Liegt auch im Mini-Programm, benutzt deshalb nichts anderes aus Core.
/// </summary>
public static class L
{
    public const string German = "de";
    public const string English = "en";

    /// <summary>In dieser Datei (neben den Einstellungen) steht die Sprache für das Mini-Programm und die Aufnahme.</summary>
    public const string FileName = "sprache.txt";

    private static Dictionary<string, string>? _table;

    public static bool IsEnglish => _table != null;

    /// <summary>Schreibweise von Zahlen und Tagen.</summary>
    public static CultureInfo Culture { get; private set; } = CultureFor(German, CultureInfo.InvariantCulture);

    /// <summary>
    /// Sprache festlegen. Muss passieren, bevor der erste Text gebraucht wird: Listen mit Texten entstehen nur einmal.
    /// </summary>
    public static void Set(string language, CultureInfo? windows = null)
    {
        _table = language == English ? LoadEnglish() : null;
        Culture = CultureFor(language, windows ?? CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Welche Sprache gilt? <paramref name="setting"/> ist „de“, „en“ oder leer (dann wie Windows: Deutsch oder sonst Englisch).
    /// </summary>
    public static string Resolve(string? setting, CultureInfo windows) => setting is German or English
        ? setting
        : windows.TwoLetterISOLanguageName == German ? German : English;

    /// <summary>Text in der eingestellten Sprache.</summary>
    public static string T(string german) =>
        _table != null && _table.TryGetValue(german, out var english) ? english : german;

    /// <summary>Text mit eingesetzten Werten. Der Schlüssel ist der Text mit {0}, {1} … statt der Werte.</summary>
    public static string F(FormattableString text) => F(CultureInfo.CurrentCulture, text);

    public static string F(IFormatProvider culture, FormattableString text) =>
        string.Format(culture, T(text.Format), text.GetArguments());

    /// <summary>Alle englischen Texte, Schlüssel ist der deutsche.</summary>
    public static Dictionary<string, string> LoadEnglish()
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream("en.txt")
            ?? throw new InvalidOperationException("en.txt fehlt im Programm.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>
    /// Liest die Textliste: eine Zeile Deutsch, darunter eine Zeile mit „= “ und Englisch. Zeilen mit # davor zählen nicht.
    /// \n = neue Zeile, \s = Leerzeichen am Rand, \\ = ein \.
    /// </summary>
    public static Dictionary<string, string> Parse(string text)
    {
        var table = new Dictionary<string, string>();
        string? german = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (german == null)
            {
                german = line;
            }
            else if (line.StartsWith("= ", StringComparison.Ordinal))
            {
                table.Add(Unescape(german), Unescape(line[2..]));
                german = null;
            }
            else
            {
                throw new FormatException($"Für „{german}“ fehlt die Übersetzung.");
            }
        }

        return german == null ? table : throw new FormatException($"Für „{german}“ fehlt die Übersetzung.");
    }

    private static string Unescape(string text)
    {
        if (!text.Contains('\\'))
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 == text.Length)
            {
                result.Append(text[i]);
                continue;
            }

            i++;
            result.Append(text[i] switch { 'n' => '\n', 's' => ' ', var other => other });
        }

        return result.ToString();
    }

    private static CultureInfo CultureFor(string language, CultureInfo windows)
    {
        if (windows.TwoLetterISOLanguageName == language)
        {
            return windows;
        }

        try
        {
            return CultureInfo.GetCultureInfo(language == English ? "en-US" : "de-DE");
        }
        catch (CultureNotFoundException)
        {
            // Das Mini-Programm kommt ohne Länder-Daten
            return CultureInfo.InvariantCulture;
        }
    }
}

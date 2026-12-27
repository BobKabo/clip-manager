using ClipManager.Core.Language;

namespace ClipManager.Core.Recording;

/// <summary>Clip-Taste: übersetzt die Tasten-Namen von WPF in die, die in den Einstellungen der Aufnahme stehen, und in lesbaren Text.</summary>
public static class RecorderKeys
{
    /// <summary>Name in den Einstellungen und Text für Tasten, die nicht einfach so heißen, wie sie aussehen.</summary>
    private static readonly (string Wpf, string Name, string Label)[] Special =
    [
        ("Insert", "Insert", "Einfg"),
        ("Home", "Home", "Pos1"),
        ("End", "End", "Ende"),
        // Diese beiden haben in WPF zwei Namen, welcher kommt, ist nicht festgelegt
        ("PageUp", "Pageup", "Bild auf"),
        ("Prior", "Pageup", "Bild auf"),
        ("PageDown", "Pagedown", "Bild ab"),
        ("Next", "Pagedown", "Bild ab"),
        ("Pause", "Pause", "Pause"),
        ("Scroll", "Scrolllock", "Rollen"),
        ("XButton1", "Mouse4", "Maus 4"),
        ("XButton2", "Mouse5", "Maus 5"),
    ];

    /// <summary>Zum Aussuchen, falls die Tastatur F-Tasten nicht direkt durchlässt.</summary>
    public static IReadOnlyList<string> Suggestions { get; } = [.. Enumerable.Range(1, 12).Select(n => $"F{n}"), "Mouse4", "Mouse5"];

    /// <param name="wpfName"><c>Key.ToString()</c> oder <c>MouseButton.ToString()</c>.</param>
    /// <returns>null = geht nicht als Clip-Taste.</returns>
    public static string? FromWpf(string wpfName)
    {
        if (Special.FirstOrDefault(key => key.Wpf == wpfName).Name is { } name)
        {
            return name;
        }

        if (wpfName.StartsWith("NumPad", StringComparison.Ordinal) && wpfName.Length == 7 && char.IsAsciiDigit(wpfName[6]))
        {
            return $"Num{wpfName[6]}";
        }

        var isLetter = wpfName.Length == 1 && char.IsAsciiLetterUpper(wpfName[0]);
        return isLetter || IsDigitKey(wpfName) || IsFunctionKey(wpfName) ? wpfName : null;
    }

    public static string Label(string name)
    {
        if (Special.FirstOrDefault(key => key.Name == name).Label is { } label)
        {
            return L.T(label);
        }

        return IsDigitKey(name) ? name[1..] : IsNumPadKey(name) ? $"Num {name[3]}" : name;
    }

    /// <summary>Buchstaben und Ziffern: Beim Schreiben im Chat würde jedes Mal ein Clip gespeichert.</summary>
    public static bool IsUsedForWriting(string name) => name.Length == 1 || IsDigitKey(name) || IsNumPadKey(name);

    private static bool IsDigitKey(string name) => name.Length == 2 && name[0] == 'D' && char.IsAsciiDigit(name[1]);

    private static bool IsNumPadKey(string name) => name.Length == 4 && name.StartsWith("Num", StringComparison.Ordinal) && char.IsAsciiDigit(name[3]);

    private static bool IsFunctionKey(string name) => name.Length is 2 or 3 && name[0] == 'F' && int.TryParse(name[1..], out var n) && n is >= 1 and <= 24;
}

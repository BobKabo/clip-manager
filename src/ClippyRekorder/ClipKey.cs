using System.Windows.Input;

namespace ClippyRekorder;

/// <summary>Übersetzt zwischen Windows-Tasten, den Namen aus <c>ObsKey</c> (so stehen sie in den Einstellungen) und lesbarem Text.</summary>
internal static class ClipKey
{
    /// <summary>Zur Auswahl aus der Liste, für Tastaturen, die F-Tasten nicht direkt durchlassen.</summary>
    public static readonly string[] Common = [.. Enumerable.Range(1, 12).Select(i => $"F{i}"), "Mouse4", "Mouse5"];

    /// <summary>null = als Clip-Taste nicht brauchbar.</summary>
    public static string? From(Key key) => key switch
    {
        >= Key.F1 and <= Key.F24 => $"F{key - Key.F1 + 1}",
        >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 => key.ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => $"Num{key - Key.NumPad0}",
        Key.Insert => "Insert",
        Key.Home => "Home",
        Key.End => "End",
        Key.PageUp => "Pageup",
        Key.PageDown => "Pagedown",
        Key.Pause => "Pause",
        Key.Scroll => "Scrolllock",
        _ => null,
    };

    public static string? From(MouseButton button) => button switch
    {
        MouseButton.XButton1 => "Mouse4",
        MouseButton.XButton2 => "Mouse5",
        _ => null,
    };

    public static string Label(string name) => name switch
    {
        "Mouse4" => Texts.T("Maus 4"),
        "Mouse5" => Texts.T("Maus 5"),
        "Insert" => Texts.T("Einfg"),
        "Home" => Texts.T("Pos1"),
        "End" => Texts.T("Ende"),
        "Pageup" => Texts.T("Bild auf"),
        "Pagedown" => Texts.T("Bild ab"),
        "Scrolllock" => Texts.T("Rollen"),
        ['D', var digit] => digit.ToString(),
        ['N', 'u', 'm', var digit] => $"Num {digit}",
        _ => name,
    };

    /// <summary>Buchstaben und Ziffern: Beim Schreiben im Chat würde jedes Mal ein Clip gespeichert.</summary>
    public static bool IsWritingKey(string name) => name is [_] or ['D', _] or ['N', 'u', 'm', _];
}

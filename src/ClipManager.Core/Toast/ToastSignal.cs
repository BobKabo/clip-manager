using System.Text;

namespace ClipManager.Core.Toast;

/// <summary>
/// Nachricht an das Mini-Programm (WM_COPYDATA, UTF-8, Zeilen <c>schluessel=wert</c>). Kommt vom OBS-Skript
/// <c>spiel-erfassung.lua</c> (<c>event=clip</c>) oder von Clippy (<c>event=test</c>).
/// </summary>
public sealed record ToastSignal(string Event, string Game = "", string Title = "", string Path = "")
{
    public const string Clip = "clip";
    public const string Test = "test";

    /// <summary>Fensterklasse des Mini-Programms, darüber finden es OBS-Skript, Clippy und der Installer.</summary>
    public const string WindowClass = "ClippyMini";

    /// <summary>Kennzahl in COPYDATASTRUCT.dwData („CLIP“), damit fremde Nachrichten nicht stören.</summary>
    public const int CopyDataId = 0x434C4950;

    /// <summary>Größer ist keine echte Nachricht.</summary>
    public const int MaxBytes = 16 * 1024;

    public static ToastSignal? Parse(string? content)
    {
        var v = ReadPairs(content);
        if (!v.TryGetValue("event", out var name) || name is not (Clip or Test))
        {
            return null;
        }

        string Get(string key) => v.TryGetValue(key, out var s) ? s : "";
        return new ToastSignal(name, Get("game"), Get("title"), Get("path"));
    }

    public byte[] ToBytes() => Encoding.UTF8.GetBytes(
        $"event={Event}\ngame={Flat(Game)}\ntitle={Flat(Title)}\npath={Flat(Path)}\n");

    internal static Dictionary<string, string> ReadPairs(string? content)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (content ?? "").Split('\n'))
        {
            var line = raw.TrimEnd('\r', '\0');
            var eq = line.IndexOf('=');
            if (eq > 0)
            {
                // Werte nicht kürzen: Manche Spiele haben Leerzeichen am Ende des Fenstertitels („VALORANT  “),
                // und das Fenster findet man nur mit dem genauen Titel
                values[line[..eq].Trim()] = line[(eq + 1)..];
            }
        }

        return values;
    }

    private static string Flat(string s) => s.Replace('\r', ' ').Replace('\n', ' ');
}

using System.Globalization;
using System.Text;

namespace ClipManager.Core.Toast;

/// <summary>
/// Nachricht an das Mini-Programm (WM_COPYDATA, UTF-8, Zeilen <c>schluessel=wert</c>). Kommt von der Aufnahme
/// (<c>src/ClippyRekorder/Clippy.cs</c>: <c>event=clip</c>, <c>mic…</c>, <c>start</c>) oder von Clippy (<c>event=test</c>, <c>mictest</c>, <c>starttest</c>).
/// </summary>
public sealed record ToastSignal(string Event, string Game = "", string Title = "", string Path = "", int Seconds = 0)
{
    public const string Clip = "clip";
    public const string Test = "test";

    /// <summary>Vom Mikro kommt seit <see cref="Seconds"/> nichts in der Aufnahme an. Kommt alle 10 s wieder, solange das so ist.</summary>
    public const string MicSilent = "mic";

    /// <summary>Das Mikro ist wieder zu hören.</summary>
    public const string MicBack = "micok";

    /// <summary>Aufnahme zu Ende: nichts mehr zu warnen.</summary>
    public const string MicOff = "micoff";

    public const string MicTest = "mictest";

    /// <summary>Ein neu gestartetes Spiel wird aufgenommen („Recording: Valorant“). Kommt einmal pro Spielstart.</summary>
    public const string Start = "start";

    public const string StartTest = "starttest";

    /// <summary>Fensterklasse des Mini-Programms, darüber finden es Aufnahme, Clippy und der Installer.</summary>
    public const string WindowClass = AppIdentity.MiniWindowClass;

    /// <summary>Kennzahl in COPYDATASTRUCT.dwData („CLIP“), damit fremde Nachrichten nicht stören.</summary>
    public const int CopyDataId = 0x434C4950;

    /// <summary>Größer ist keine echte Nachricht.</summary>
    public const int MaxBytes = 16 * 1024;

    public static ToastSignal? Parse(string? content)
    {
        var v = ReadPairs(content);
        if (!v.TryGetValue("event", out var name) || name is not (Clip or Test or MicSilent or MicBack or MicOff or MicTest or Start or StartTest))
        {
            return null;
        }

        string Get(string key) => v.TryGetValue(key, out var s) ? s : "";
        return new ToastSignal(name, Get("game"), Get("title"), Get("path"),
            int.TryParse(Get("seconds"), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ? seconds : 0);
    }

    public byte[] ToBytes() => Encoding.UTF8.GetBytes(
        $"event={Event}\ngame={Flat(Game)}\ntitle={Flat(Title)}\npath={Flat(Path)}\nseconds={Seconds}\n");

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

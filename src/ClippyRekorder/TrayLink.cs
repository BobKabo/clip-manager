using System.Text;
using ClippyRekorder.Native;

namespace ClippyRekorder;

/// <summary>
/// Sagt dem Tray-Programm Bescheid (kurze Textnachricht an sein unsichtbares Fenster, so wie es auch das OBS-Skript macht): „Clip gespeichert“,
/// „Spiel gestartet“, „Mikro ist still“. Einblendung und Ton macht es selbst. Läuft es nicht, geht die Aufnahme trotzdem weiter.
/// </summary>
internal static unsafe class TrayLink
{
    private const string WindowClass = "ClippyEytMini";

    /// <summary>„CLIP“, daran erkennt das Tray-Programm unsere Nachrichten.</summary>
    private const nint MessageId = 0x434C4950;

    public static bool IsRunning => Window != 0;

    /// <summary>Nach einem Neustart des Tray-Programms ein anderes, 0 = läuft nicht.</summary>
    public static nint Window => OperatingSystem.IsWindows() ? Win32.FindWindow(WindowClass, null) : 1;

    /// <param name="source"><c>source=clippy</c>: Hier gibt es kein OBS-Skript, das den Clip-Ton spielt, das macht dann das Tray-Programm.</param>
    /// <param name="noPicture">Dieses Spiel läuft, ist aber nicht im Bild. Eigene Zeile, ältere Tray-Programme überlesen sie.</param>
    public static void Send(string name, string? game = null, string? title = null, string? path = null, int seconds = 0, string? text = null, string? noPicture = null)
    {
        var message = $"event={name}\ngame={Flat(game)}\ntitle={Flat(title)}\npath={Flat(path)}\nseconds={seconds}\ntext={Flat(text)}\nnopicture={Flat(noPicture)}\nsource=clippy\n";
        if (name != "state")
        {
            Log.Write($"Meldung: {name} {game} {(seconds > 0 ? $"{seconds} s" : "")}".TrimEnd());
        }

        if (!OperatingSystem.IsWindows())
        {
            File.AppendAllText(Path.Combine(Files.LogFolder, "meldungen.txt"), message + "\n");
            return;
        }

        var window = Win32.FindWindow(WindowClass, null);
        if (window == 0)
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(message);
        fixed (byte* memory = bytes)
        {
            var data = new Win32.CopyData { Id = MessageId, Bytes = bytes.Length, Data = memory };
            Win32.SendMessageTimeout(window, 0x4A, 0, ref data, 2, 200, out _);
        }
    }

    private static string Flat(string? text) => text?.ReplaceLineEndings(" ") ?? "";
}

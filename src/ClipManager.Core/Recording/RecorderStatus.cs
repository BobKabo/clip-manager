using System.Globalization;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Recording;

public enum RecorderState
{
    /// <summary>Die eingebaute Aufnahme läuft nicht.</summary>
    Closed,
    /// <summary>Bereit, aber gerade kein Spiel.</summary>
    Waiting,
    Capturing,
    /// <summary>Läuft, kann aber nicht aufnehmen (Grund steht in ihrem Fenster).</summary>
    Failed,
}

/// <summary>Kommt vom Mikro Ton in der Aufnahme an?</summary>
public enum MicState
{
    /// <summary>In der Aufnahme ist kein Mikro eingestellt.</summary>
    Off,
    Ok,
    /// <summary>Seit mindestens 10 Sekunden kommt gar nichts an.</summary>
    Silent,
}

/// <summary>
/// Stand der eingebauten Aufnahme. <c>ClippyRekorder.exe</c> ist ein eigenes Programm (GPL, siehe src/ClippyRekorder) und schreibt
/// ihn in eine kleine Textdatei mit Zeilen <c>schluessel=wert</c>: <c>state</c>, <c>game</c>, <c>folder</c>, <c>mic</c>, <c>time</c> (alle 5 s).
/// </summary>
public sealed record RecorderStatus(RecorderState State, string Game = "", string Folder = "")
{
    /// <summary>So lange ohne Lebenszeichen gilt die Aufnahme als abgestürzt.</summary>
    public const int StaleSeconds = 20;

    public MicState Mic { get; init; }

    public static RecorderStatus Closed { get; } = new(RecorderState.Closed);

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppIdentity.DataFolder, "rekorder.txt");

    public static RecorderStatus Parse(string? text, DateTimeOffset now)
    {
        var values = ToastSignal.ReadPairs(text);
        var state = values.GetValueOrDefault("state") switch
        {
            "waiting" => RecorderState.Waiting,
            "capturing" => RecorderState.Capturing,
            "failed" => RecorderState.Failed,
            _ => RecorderState.Closed,
        };
        if (state == RecorderState.Closed
            || !long.TryParse(values.GetValueOrDefault("time"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var time)
            || now.ToUnixTimeSeconds() - time > StaleSeconds)
        {
            return Closed;
        }

        return new RecorderStatus(state, values.GetValueOrDefault("game") ?? "", values.GetValueOrDefault("folder") ?? "")
        {
            Mic = values.GetValueOrDefault("mic") switch { "ok" => MicState.Ok, "silent" => MicState.Silent, _ => MicState.Off },
        };
    }

    /// <summary>Datei lesen, fehlt sie oder ist sie gesperrt: <see cref="Closed"/>. Wirft nie.</summary>
    public static RecorderStatus Read(string path, DateTimeOffset now)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd(), now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Closed;
        }
    }

    /// <summary>Text für die Anzeige unten in der Bibliothek.</summary>
    public string Text => State switch
    {
        RecorderState.Capturing when Game.Length > 0 => L.F($"Nimmt auf: {Game}"),
        RecorderState.Capturing => L.T("Nimmt Bildschirm auf"),
        RecorderState.Waiting when Game.Length > 0 => L.F($"{Game} erkannt"),
        RecorderState.Waiting => L.T("Wartet auf Spiel"),
        RecorderState.Failed => L.T("Aufnahme geht nicht"),
        _ => L.T("Aufnahme aus"),
    };
}

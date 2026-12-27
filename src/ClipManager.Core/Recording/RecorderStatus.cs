using System.Globalization;
using ClipManager.Core.Language;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Recording;

public enum RecorderState
{
    /// <summary>Die eingebaute Aufnahme läuft nicht.</summary>
    Closed,
    /// <summary>Bereit, aber gerade kein Spiel.</summary>
    Waiting,
    Capturing,
    /// <summary>Läuft, kann aber nicht aufnehmen (Grund steht in <see cref="RecorderStatus.Error"/>).</summary>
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

/// <summary>Der letzte Clip der Aufnahme, oder warum er nicht gespeichert wurde.</summary>
/// <param name="Black">Beim Speichern war kein Spiel zu sehen, das Bild ist vermutlich schwarz.</param>
public sealed record RecorderClip(DateTimeOffset At, string Path, long Bytes, int Tracks, bool Black, string Error);

/// <summary>
/// Stand der eingebauten Aufnahme. <c>ClippyRekorder.exe</c> ist ein eigenes Programm (GPL, siehe src/ClippyRekorder) und schreibt
/// ihn in eine kleine Textdatei mit Zeilen <c>schluessel=wert</c>: <c>state</c>, <c>game</c>, <c>folder</c>, <c>mic</c>, <c>time</c> (alle 5 s) und
/// alles andere, was die Seite „Aufnahme“ zeigt. Geschrieben wird er dort in <c>Status.cs</c>. Fehlende Schlüssel sind erlaubt.
/// </summary>
public sealed record RecorderStatus(RecorderState State, string Game = "", string Folder = "")
{
    /// <summary>So lange ohne Lebenszeichen gilt die Aufnahme als abgestürzt.</summary>
    public const int StaleSeconds = 20;

    public MicState Mic { get; init; }

    /// <summary>Der Puffer startet gerade (neu).</summary>
    public bool Starting { get; init; }

    /// <summary>exe-Name des erkannten Spiels, leer = keins.</summary>
    public string Executable { get; init; } = "";

    /// <summary>Aufgenommen wird der ganze Bildschirm, nicht nur das Spiel.</summary>
    public bool WholeScreen { get; init; }

    /// <summary>Das Spiel ist erkannt, aber sein Bild kommt nicht an.</summary>
    public bool NoPicture { get; init; }

    public string Error { get; init; } = "";

    /// <summary>Nochmal versuchen reicht nicht, die Aufnahme muss ganz neu starten.</summary>
    public bool NeedsRestart { get; init; }

    /// <summary>Seit wann der Puffer läuft, null = läuft nicht.</summary>
    public DateTimeOffset? BufferedSince { get; init; }

    public int ClipSeconds { get; init; }

    /// <summary>Namen der Tonspuren, mit „|“ getrennt (als Text, damit sich zwei Stände vergleichen lassen).</summary>
    public string TrackNames { get; init; } = "";

    public IReadOnlyList<string> Tracks => TrackNames.Split('|', StringSplitOptions.RemoveEmptyEntries);

    public string Encoder { get; init; } = "";

    public bool Saving { get; init; }

    public RecorderClip? Clip { get; init; }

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

        string Get(string key) => values.GetValueOrDefault(key) ?? "";
        long Number(string key) => long.TryParse(Get(key), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
        DateTimeOffset? Time(string key) => Number(key) is > 0 and < 253402300800 and var seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

        return new RecorderStatus(state, Get("game"), Get("folder"))
        {
            Starting = Get("starting") == "1",
            Executable = Get("exe"),
            WholeScreen = Get("monitor") == "1",
            NoPicture = Get("nopicture") == "1",
            Error = Get("error"),
            NeedsRestart = Get("restart") == "1",
            BufferedSince = Time("since"),
            ClipSeconds = (int)Math.Min(Number("length"), 3600),
            TrackNames = Get("tracks"),
            Encoder = Get("encoder"),
            Saving = Get("saving") == "1",
            Clip = Time("cliptime") is not { } at ? null
                : new RecorderClip(at, Get("clip"), Number("clipbytes"), (int)Math.Min(Number("cliptracks"), 99), Get("clipblack") == "1", Get("cliperror")),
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

    /// <summary>So viele Sekunden liegen schon im Puffer, höchstens die eingestellte Clip-Länge.</summary>
    public int BufferedSeconds(DateTimeOffset now) =>
        BufferedSince is { } since ? (int)Math.Clamp((now - since).TotalSeconds, 0, ClipSeconds) : 0;

    /// <summary>Große Zeile auf der Seite „Aufnahme“. Endet sie mit einem Doppelpunkt, gehört der Name des Spiels darunter.</summary>
    public string Headline => State switch
    {
        RecorderState.Closed => L.T("Aufnahme läuft nicht"),
        RecorderState.Failed => L.T("Nimmt nicht auf"),
        _ when Starting => L.T("Startet …"),
        _ when WholeScreen => L.T("Nimmt Bildschirm auf"),
        RecorderState.Capturing => Game.Length > 0 ? L.T("Nimmt auf:") : L.T("Nimmt auf"),
        _ => Game.Length > 0 ? L.T("Erkannt:") : L.T("Wartet auf Spiel"),
    };

    /// <summary>Erklärung unter <see cref="Headline"/>, leer = nichts zu erklären.</summary>
    public string Detail => State switch
    {
        RecorderState.Closed => L.T("Ohne sie wird kein Clip gespeichert."),
        RecorderState.Failed => Error.Length > 0 ? Error : L.T("Genaueres steht im Protokoll."),
        _ when Starting => L.T("Gleich geht es los."),
        _ when WholeScreen => L.T("Alles auf dem Hauptmonitor landet im Clip."),
        RecorderState.Capturing => "",
        _ when NoPicture => L.T("Vom Spiel kommt kein Bild. Stell „Bild“ auf „Ganzer Bildschirm“. Läuft es als Administrator, starte auch Clippy so."),
        _ => Game.Length > 0 ? L.T("Das Bild kommt gleich.") : L.T("Bereit. Starte dein Spiel, der Rest geht von selbst."),
    };

    /// <summary>Text für die Anzeige unten in der Bibliothek.</summary>
    public string Text => State switch
    {
        RecorderState.Waiting when Starting => L.T("Aufnahme startet"),
        RecorderState.Capturing when Game.Length > 0 => L.F($"Nimmt auf: {Game}"),
        RecorderState.Capturing => L.T("Nimmt Bildschirm auf"),
        RecorderState.Waiting when Game.Length > 0 => L.F($"{Game} erkannt"),
        RecorderState.Waiting => L.T("Wartet auf Spiel"),
        RecorderState.Failed => L.T("Aufnahme geht nicht"),
        _ => L.T("Aufnahme aus"),
    };
}

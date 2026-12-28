using ClipManager.Core.Language;

namespace ClipManager.Core.Toast;

/// <summary>Was der Spieler wissen muss: Gibt es gerade einen Clip, wenn ich drücke?</summary>
public enum RecorderMood
{
    Starting,
    Recording,

    /// <summary>Alles gut, es fehlt nur ein Spiel.</summary>
    Ready,

    /// <summary>Jetzt käme kein Clip, egal ob gewollt (Pause) oder nicht.</summary>
    NotRecording,
}

/// <summary>
/// Der Stand der Aufnahme in Worten. Steht hier, damit Clippy und das Symbol neben der Uhr immer dasselbe sagen.
/// </summary>
public static class RecorderWords
{
    /// <param name="state">capturing, ending, idle, paused, obs, failed, closed, starting oder leer.</param>
    /// <param name="noPicture">Ein Spiel läuft, ist aber schon länger nicht im Bild.</param>
    public static RecorderMood MoodOf(string state, bool noPicture) => state switch
    {
        "capturing" => RecorderMood.Recording,
        "ending" or "idle" when noPicture => RecorderMood.NotRecording,
        "ending" => RecorderMood.Recording,
        "idle" => RecorderMood.Ready,
        "paused" or "obs" or "failed" or "closed" => RecorderMood.NotRecording,
        _ => RecorderMood.Starting,
    };

    /// <param name="game">Das Spiel im Bild, leer = der Desktop.</param>
    /// <param name="noPicture">Dieses Spiel läuft, ist aber schon länger nicht im Bild. Leer = alles gut.</param>
    public static string Headline(string state, string game, string noPicture) => state switch
    {
        "capturing" when noPicture.Length > 0 => L.F($"Nimmt den Desktop auf, kein Bild von {noPicture}"),
        "capturing" => L.F($"Nimmt auf: {(game.Length > 0 ? game : "Desktop")}"),
        "ending" or "idle" when noPicture.Length > 0 => L.F($"Nimmt NICHT auf: kein Bild von {noPicture}"),
        "ending" => L.T("Spiel ist zu, letzter Clip geht noch"),
        "idle" => L.T("Bereit, wartet auf ein Spiel"),
        "paused" => L.T("Nimmt NICHT auf: pausiert"),
        "obs" => L.T("Nimmt NICHT auf: OBS läuft"),
        "failed" or "closed" => L.T("Nimmt NICHT auf: Aufnahme läuft nicht"),
        _ => L.T("Aufnahme startet …"),
    };
}

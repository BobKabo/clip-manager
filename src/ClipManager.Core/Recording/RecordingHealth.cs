using ClipManager.Core.Language;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Recording;

/// <summary>
/// Der Stand der Aufnahme, ehrlich: Ist sie eingeschaltet, aber tot, heißt das nicht „aus“. Überall in Clippy dieselben Worte
/// (<see cref="RecorderWords"/>).
/// </summary>
/// <param name="Mood">null = ausgeschaltet.</param>
/// <param name="Headline">Kurz, für die Leiste.</param>
/// <param name="Reason">Ein Satz dazu, leer = nichts zu sagen.</param>
/// <param name="CanRetry">„Nochmal versuchen“ kann helfen.</param>
public sealed record RecordingHealth(RecorderMood? Mood, string Headline, string Reason = "", bool CanRetry = false)
{
    /// <summary>
    /// So lange darf sie nach dem Einschalten (oder nach dem Start von Clippy) brauchen, bis sie sich meldet. Zusammen mit dem Lebenszeichen
    /// (<see cref="Obs.GameAudioStatus.StaleSeconds"/>) ist eine tote Aufnahme nach spätestens 25 Sekunden rot.
    /// </summary>
    public static readonly TimeSpan StartTime = TimeSpan.FromSeconds(20);

    public bool IsBad => Mood == RecorderMood.NotRecording;

    /// <param name="on">Der Nutzer hat sie eingeschaltet.</param>
    /// <param name="available">Die Programme dafür sind da.</param>
    /// <param name="sinceStart">Seit dem Einschalten, dem Start von Clippy oder „Nochmal versuchen“.</param>
    public static RecordingHealth Of(bool on, bool available, RecordingStatus status, TimeSpan sinceStart)
    {
        if (!on)
        {
            return new RecordingHealth(null, L.T("Aufnahme ist aus"));
        }

        if (!available)
        {
            return new RecordingHealth(RecorderMood.NotRecording, RecorderWords.Headline("closed", "", ""),
                L.T("Das Aufnahme-Programm fehlt. Vielleicht hat ein Virenscanner es gelöscht. Installier Clippy bitte neu."));
        }

        if (!status.IsRunning)
        {
            return sinceStart < StartTime || status.JustClosed
                ? new RecordingHealth(RecorderMood.Starting, RecorderWords.Headline("starting", "", ""))
                : new RecordingHealth(RecorderMood.NotRecording, RecorderWords.Headline("closed", "", ""), L.T("Die Aufnahme antwortet nicht."), CanRetry: true);
        }

        return new RecordingHealth(status.Mood, status.Headline, status switch
        {
            { State: "failed" } => status.Error.Length > 0 ? status.Error : L.T("Die Aufnahme geht gerade nicht."),
            { State: "paused" } => L.T("Du hast die Aufnahme pausiert."),
            { State: "obs" } => L.T("Solange OBS läuft, überlässt Clippy ihm das Spiel."),
            { NoPicture: true } => L.F($"{status.Game} läuft, aber Clippy bekommt kein Bild davon."),
            _ => "",
        }, CanRetry: status.State == "failed");
    }
}

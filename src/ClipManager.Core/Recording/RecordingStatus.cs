using ClipManager.Core.Language;
using System.Globalization;
using ClipManager.Core.Obs;

namespace ClipManager.Core.Recording;

/// <summary>
/// Stand der eigenen Aufnahme aus <c>aufnahme-stand.txt</c>. Die ersten Zeilen sind dieselben wie beim OBS-Skript (<see cref="GameAudioStatus"/>).
/// </summary>
public sealed record RecordingStatus
{
    public const string FileName = "aufnahme-stand.txt";

    /// <summary>starting, idle, capturing, ending, paused, obs, failed oder closed.</summary>
    public string State { get; init; } = "closed";
    public string Game { get; init; } = "";

    /// <summary>Spiel da, aber OBS bekommt sein Bild nicht (Anti-Cheat, läuft als Administrator).</summary>
    public bool NoPicture { get; init; }

    /// <summary>Spiel erkannt, im Bild ist aber (noch) der Desktop. Gibt es nur bei „Spiel, sonst Desktop“.</summary>
    public bool ShowsDesktop { get; init; }
    public string Error { get; init; } = "";
    public string Encoder { get; init; } = "";

    /// <summary>Seit wann aufgenommen wird, null = gerade nicht.</summary>
    public DateTimeOffset? Since { get; init; }
    public int ClipSeconds { get; init; }
    public bool Saving { get; init; }
    public string LastClip { get; init; } = "";
    public string LastClipError { get; init; } = "";
    public DateTimeOffset? LastClipAt { get; init; }
    /// <summary>Läuft gerade mit Adminrechten.</summary>
    public bool IsAdmin { get; init; }
    public GameAudioStatus Audio { get; init; } = GameAudioStatus.Unknown;

    /// <summary>Gerade ordentlich beendet, zum Beispiel für neue Ton-Einstellungen. Meist ist sie gleich wieder da.</summary>
    public bool JustClosed { get; init; }

    public bool IsRunning => State != "closed";

    public bool CanSave => State is "capturing" or "ending" && !Saving;

    /// <summary>So voll ist der Puffer, 0 bis 1.</summary>
    public double Fill(DateTimeOffset now) => Since is { } since && ClipSeconds > 0 ? Math.Clamp((now - since).TotalSeconds / ClipSeconds, 0, 1) : 0;

    /// <summary>Was gerade im Bild ist: das Spiel oder der Desktop.</summary>
    public string What => Game.Length > 0 && !ShowsDesktop ? Game : "Desktop";

    public Toast.RecorderMood Mood => Toast.RecorderWords.MoodOf(State, NoPicture);

    public string Headline => State == "idle" && !NoPicture && Game.Length > 0 ? L.F($"{Game} startet gerade …")
        : Toast.RecorderWords.Headline(State, ShowsDesktop ? "" : Game, NoPicture ? Game : "");

    public static RecordingStatus Parse(string? text, DateTimeOffset now)
    {
        var values = Toast.ToastSignal.ReadPairs(text);
        string Get(string key) => values.GetValueOrDefault(key) ?? "";
        long Number(string key) => long.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        DateTimeOffset? Time(string key) => Number(key) is > 0 and < 100_000_000_000 and var t ? DateTimeOffset.FromUnixTimeSeconds(t) : null;

        // Abgestürzt oder hart beendet: Das Lebenszeichen ist zu alt
        if (Get("recorder").Length == 0 || now.ToUnixTimeSeconds() - Number("time") > GameAudioStatus.StaleSeconds)
        {
            return new RecordingStatus();
        }

        return new RecordingStatus
        {
            State = Get("recorder"), JustClosed = Get("recorder") == "closed", Game = Get("game"), NoPicture = Get("picture") == "0", ShowsDesktop = Get("recorder") == "capturing" && Get("state") == "idle", Error = Get("error"), Encoder = Get("encoder"),
            Since = Time("since"), ClipSeconds = (int)Number("length"), Saving = Get("saving") == "1",
            LastClip = Get("clip"), LastClipError = Get("cliperror"), LastClipAt = Time("cliptime"),
            IsAdmin = Get("admin") == "1",
            Audio = GameAudioStatus.Parse(text, now),
        };
    }

    public static RecordingStatus Read(string path, DateTimeOffset now)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new RecordingStatus();
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd(), now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RecordingStatus();
        }
    }
}

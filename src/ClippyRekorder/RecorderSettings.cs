using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClippyRekorder;

/// <summary>Was aufgenommen wird.</summary>
public enum PictureSource
{
    /// <summary>Das Spiel, das gerade im Vollbild läuft. Der Desktop kommt nie mit drauf.</summary>
    Game,

    /// <summary>Der ganze Hauptmonitor. Ausweg, wenn ein Spiel die Spielaufnahme nicht zulässt.</summary>
    Monitor,
}

/// <summary>Einstellungen der Aufnahme. Ändern tut sie Clippy (Einstellungen → Aufnahme), hier werden sie nur gelesen. Neue Felder müssen auch dort
/// in <c>RecorderConfig</c> stehen.</summary>
public sealed record RecorderSettings
{
    public PictureSource Picture { get; init; } = PictureSource.Game;
    public int ClipSeconds { get; init; } = 60;

    /// <summary>Video-Bitrate in kbit/s.</summary>
    public int Bitrate { get; init; } = 10000;

    /// <summary>Clip-Taste als Name aus <c>ObsKey</c>.</summary>
    public string Hotkey { get; init; } = "F9";
    public bool Microphone { get; init; } = true;

    /// <summary>Kennung des Mikros in Windows, null = das Standard-Mikro.</summary>
    public string? MicrophoneDevice { get; init; }

    /// <summary>So viel lauter oder leiser kommt das Mikro in den Clip (dB).</summary>
    public int MicrophoneDb { get; init; }

    /// <summary>Programme mit eigener Tonspur als exe-Name, null = aus.</summary>
    public string? MusicApp { get; init; } = "Spotify.exe";
    public string? BrowserApp { get; init; } = Apps.DefaultBrowser;
    public string? VoiceApp { get; init; } = "Discord.exe";

    /// <summary>exe-Namen, die der Nutzer mit „Das ist kein Spiel“ ausgeschlossen hat.</summary>
    public string[] NotGames { get; init; } = [];

    public string ClipFolder { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clippy");

    [JsonIgnore]
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clippy-eyt", "rekorder");

    /// <summary>Hier lagen die Einstellungen des Testrekorders. Wer ihn benutzt hat, behält sie.</summary>
    private static string TestFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clippy-Testrekorder", "einstellungen.json");

    private static string FilePath => Path.Combine(DataFolder, "einstellungen.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>Beim Start. Clippy braucht die Datei zum Anzeigen und Ändern, deshalb wird sie angelegt, wenn sie fehlt oder kaputt ist.</summary>
    public static RecorderSettings LoadOrCreate()
    {
        if (TryLoad(out var missing) is { } settings)
        {
            return settings;
        }

        settings = Read(TestFilePath, out _) ?? new();
        if (missing)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                File.WriteAllText(FilePath + ".neu", JsonSerializer.Serialize(settings, Json));
                File.Move(FilePath + ".neu", FilePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"Einstellungen nicht angelegt: {ex.Message}");
            }
        }

        return settings;
    }

    /// <summary>null = gerade nicht lesbar, dann bleibt alles, wie es ist.</summary>
    public static RecorderSettings? TryLoad() => TryLoad(out _);

    private static RecorderSettings? TryLoad(out bool missing)
    {
        // Clippy tauscht die Datei vielleicht genau jetzt aus
        for (var attempt = 0; ; attempt++)
        {
            var settings = Read(FilePath, out missing);
            if (settings is not null || missing || attempt == 5)
            {
                return settings;
            }

            Thread.Sleep(50);
        }
    }

    /// <param name="missing">Die Datei fehlt oder ihr Inhalt ist unbrauchbar. Sonst ist sie nur gerade gesperrt.</param>
    private static RecorderSettings? Read(string path, out bool missing)
    {
        missing = false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var settings = JsonSerializer.Deserialize<RecorderSettings>(stream, Json);
            missing = settings is null;
            return settings?.Checked();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            if (ex is JsonException)
            {
                Log.Write($"Einstellungen unbrauchbar: {ex.Message}");
            }

            missing = true;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Unmögliche Werte (von Hand geändert) würden den Puffer sprengen.</summary>
    private RecorderSettings Checked() => this with
    {
        ClipSeconds = Math.Clamp(ClipSeconds, 5, 600),
        Bitrate = Math.Clamp(Bitrate, 1000, 100000),
        MicrophoneDevice = string.IsNullOrWhiteSpace(MicrophoneDevice) ? null : MicrophoneDevice,
        MicrophoneDb = Math.Clamp(MicrophoneDb, -20, 30),
        NotGames = NotGames ?? [],
        ClipFolder = string.IsNullOrWhiteSpace(ClipFolder) ? new RecorderSettings().ClipFolder : ClipFolder,
    };

    /// <summary>Records vergleichen Listen nur nach Adresse, nicht nach Inhalt.</summary>
    public bool IsSameAs(RecorderSettings other) =>
        NotGames.SequenceEqual(other.NotGames) && this with { NotGames = other.NotGames } == other;

    /// <summary>Nur Gerät oder Lautstärke vom Mikro sind anders. Das geht, ohne den Puffer neu zu starten.</summary>
    public bool DiffersOnlyInMic(RecorderSettings other) =>
        IsSameAs(other with { MicrophoneDevice = MicrophoneDevice, MicrophoneDb = MicrophoneDb });
}

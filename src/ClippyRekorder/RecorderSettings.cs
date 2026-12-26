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

/// <summary>Einstellungen der Aufnahme (eigene Datei, unabhängig von denen in Clippy und OBS).</summary>
public sealed record RecorderSettings
{
    public PictureSource Picture { get; init; } = PictureSource.Game;
    public int ClipSeconds { get; init; } = 60;

    /// <summary>Video-Bitrate in kbit/s.</summary>
    public int Bitrate { get; init; } = 10000;

    /// <summary>Clip-Taste als Name aus <c>ObsKey</c>.</summary>
    public string Hotkey { get; init; } = "F9";
    public bool Microphone { get; init; } = true;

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

    public static RecorderSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<RecorderSettings>(File.ReadAllText(File.Exists(FilePath) ? FilePath : TestFilePath), Json) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}

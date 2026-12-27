using System.Text.Json;
using System.Text.Json.Nodes;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Recording;

/// <summary>Wofür ein Programm eine eigene Tonspur bekommt.</summary>
public enum RecorderAppRole { Music, Browser, Voice }

/// <summary>
/// Einstellungen der eingebauten Aufnahme (<c>einstellungen.json</c>). Die Datei gehört dem Rekorder: Er legt sie beim ersten Start an und
/// liest sie, sobald Clippy <see cref="RecorderLink.Reload"/> auslöst. Clippy ändert darin nur, was es kennt, alles andere bleibt stehen.
/// </summary>
public sealed class RecorderConfig
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly JsonObject _json;

    private RecorderConfig(JsonObject json) => _json = json;

    /// <summary>Ordner mit Einstellungen und Protokoll des Rekorders.</summary>
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.DataFolder, "rekorder");

    public static string DefaultPath { get; } = Path.Combine(DataFolder, "einstellungen.json");

    public static string LogPath { get; } = Path.Combine(DataFolder, "protokoll.txt");

    /// <summary>true = ganzer Bildschirm, false = nur das Spiel.</summary>
    public bool WholeScreen
    {
        get => string.Equals(Text("Picture"), "Monitor", StringComparison.OrdinalIgnoreCase);
        set => _json["Picture"] = value ? "Monitor" : "Game";
    }

    public int ClipSeconds
    {
        get => Number("ClipSeconds", 60);
        set => _json["ClipSeconds"] = value;
    }

    /// <summary>Video-Bitrate in kbit/s.</summary>
    public int Bitrate
    {
        get => Number("Bitrate", 10000);
        set => _json["Bitrate"] = value;
    }

    /// <summary>Clip-Taste, Namen wie in <see cref="RecorderKeys"/>.</summary>
    public string Hotkey
    {
        get => Text("Hotkey") ?? "F9";
        set => _json["Hotkey"] = value;
    }

    public bool Microphone
    {
        get => !_json.TryGetPropertyValue("Microphone", out var node) || node is not JsonValue value || !value.TryGetValue(out bool on) || on;
        set => _json["Microphone"] = value;
    }

    /// <summary>Kennung des Mikros in Windows, null = das Standard-Mikro.</summary>
    public string? MicrophoneDevice
    {
        get => Text("MicrophoneDevice");
        set => _json["MicrophoneDevice"] = value;
    }

    /// <summary>Leiseste und lauteste Einstellung für <see cref="MicrophoneDb"/>, dieselben Grenzen prüft der Rekorder.</summary>
    public const int MinMicrophoneDb = -20;
    public const int MaxMicrophoneDb = 30;

    /// <summary>So viel lauter oder leiser kommt das Mikro in den Clip.</summary>
    public int MicrophoneDb
    {
        get => _json["MicrophoneDb"] is JsonValue value && value.TryGetValue(out int db) ? Math.Clamp(db, MinMicrophoneDb, MaxMicrophoneDb) : 0;
        set => _json["MicrophoneDb"] = Math.Clamp(value, MinMicrophoneDb, MaxMicrophoneDb);
    }

    public string ClipFolder
    {
        get => Text("ClipFolder") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clippy");
        set => _json["ClipFolder"] = value;
    }

    /// <summary>exe-Namen, die der Nutzer mit „Das ist kein Spiel“ ausgeschlossen hat.</summary>
    public IReadOnlyList<string> NotGames =>
        [.. (_json["NotGames"] as JsonArray ?? []).Select(TextOf).OfType<string>().Where(exe => exe.Length > 0)];

    public void AddNotGame(string exe)
    {
        if (exe.Length > 0 && !NotGames.Contains(exe, StringComparer.OrdinalIgnoreCase))
        {
            SetNotGames([.. NotGames, exe]);
        }
    }

    public void ClearNotGames() => SetNotGames([]);

    /// <summary>exe-Name des Programms mit eigener Tonspur, null = aus.</summary>
    public string? AppFor(RecorderAppRole role) => _json.ContainsKey(KeyOf(role)) ? Text(KeyOf(role))
        : role switch { RecorderAppRole.Music => "Spotify.exe", RecorderAppRole.Voice => "Discord.exe", _ => null };

    /// <summary>Ein Programm geht nur auf eine Spur, sonst wäre es im Clip doppelt zu hören: Vorher verliert es seine alte.</summary>
    public void SetApp(RecorderAppRole role, string? exe)
    {
        foreach (var other in Enum.GetValues<RecorderAppRole>())
        {
            if (exe is not null && string.Equals(AppFor(other), exe, StringComparison.OrdinalIgnoreCase))
            {
                _json[KeyOf(other)] = null;
            }
        }

        _json[KeyOf(role)] = exe;
    }

    /// <summary>Ungefähre Größe eines vollen Clips. So viel Arbeitsspeicher braucht der Puffer auch.</summary>
    public int ClipMegabytes => (int)Math.Round(Bitrate / 8.0 / 1000 * ClipSeconds);

    public static RecorderConfig? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text) is JsonObject json ? new RecorderConfig(json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>null = der Rekorder hat noch keine angelegt, oder sie ist gerade nicht lesbar.</summary>
    public static RecorderConfig? TryLoad(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public override string ToString() => _json.ToJsonString(Indented);

    /// <summary>Schreibt daneben und tauscht dann, der Rekorder liest also nie eine halbe Datei.</summary>
    /// <exception cref="IOException">Auch nach mehreren Versuchen nicht geklappt.</exception>
    public void Save(string path)
    {
        var part = path + ".clippy";
        File.WriteAllText(part, ToString());
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(part, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(40); // Der Rekorder liest gerade
            }
        }
    }

    private void SetNotGames(IEnumerable<string> names) => _json["NotGames"] = new JsonArray([.. names.Select(name => (JsonNode)name)]);

    private static string KeyOf(RecorderAppRole role) => role switch
    {
        RecorderAppRole.Music => "MusicApp",
        RecorderAppRole.Browser => "BrowserApp",
        _ => "VoiceApp",
    };

    private string? Text(string key) => TextOf(_json[key]) is { Length: > 0 } text ? text : null;

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private int Number(string key, int fallback) =>
        _json[key] is JsonValue value && value.TryGetValue(out int number) && number > 0 ? number : fallback;
}

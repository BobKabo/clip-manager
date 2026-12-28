using ClipManager.Core.Storage;
using ClipManager.Core.Toast;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClipManager.Core.Recording;

/// <summary>
/// Einstellungen von Clippys eigener Aufnahme (ohne OBS). Liegt als <c>%AppData%\ClipManager\aufnahme.json</c>, nur Clippy schreibt sie, das
/// Aufnahme-Programm liest sie. Die Werte in den <c>settings</c> heißen genau wie in OBS, so passt alles 1:1.
/// </summary>
public sealed class RecordingConfig
{
    public const string FileName = "aufnahme.json";

    /// <summary>So viele Tonspuren kann ein Clip haben.</summary>
    public const int MaxTracks = 6;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public RecordingVideo Video { get; set; } = new();
    public RecordingEncoder Encoder { get; set; } = new();
    public RecordingAudio Audio { get; set; } = new();
    public List<RecordingSource> Sources { get; set; } = [];
    public RecordingClip Clip { get; set; } = new();
    public RecordingHotkeys Hotkeys { get; set; } = new();

    /// <summary>exe-Namen, die nie als Spiel gelten sollen.</summary>
    public List<string> NotGames { get; set; } = [];

    /// <summary>exe-Namen, die immer als Spiel gelten, auch im normalen Fenster.</summary>
    public List<string> AlwaysGames { get; set; } = [];

    /// <summary>Programme im Vollbild auch dann als Spiel nehmen, wenn Clippy sie nicht kennt.</summary>
    public bool UnknownFullscreen { get; set; } = true;

    /// <summary>Läuft OBS, ruht die eigene Aufnahme: Pro Spiel kommt nur eins von beiden an das Bild.</summary>
    public bool PauseWhenObsRuns { get; set; } = true;

    /// <summary>Auch wenn der Desktop aufgenommen wird: ohne Spiel ruht die Aufnahme.</summary>
    public bool OnlyWithGame { get; set; }

    /// <summary>Beim Kodieren teure Extras weglassen (Vorausschau, zweiter Durchgang), das entlastet die Grafikkarte.</summary>
    public bool SaveGpu { get; set; } = true;

    /// <summary>Womit in OBS aufgenommen wurde, für die Kachel „Wie in OBS“. null = nie aus OBS übernommen.</summary>
    public RecordingFromObs? FromObs { get; set; }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppIdentity.DataFolder, FileName);

    /// <summary>null = gibt es noch nicht oder ist nicht lesbar.</summary>
    public static RecordingConfig? Load(string path)
    {
        try
        {
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Wie <see cref="Load"/>, aber eine kaputte Datei wird umbenannt: Sonst sähe es aus wie „noch nie eingerichtet“, und das nächste
    /// Einrichten würde Mixer und Filter überschreiben.
    /// </summary>
    /// <param name="aside">Dort liegt die kaputte Datei jetzt, null = es gab keine.</param>
    public static RecordingConfig? LoadOrSetAside(string path, DateTime now, out string? aside)
    {
        aside = null;
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                if (Parse(File.ReadAllText(path)) is { } config)
                {
                    return config;
                }
            }
            catch (JsonException ex)
            {
                Log.Error("Aufnahme-Einstellungen sind kaputt", ex);
            }

            aside = BrokenFiles.SetAside(path, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Aufnahme-Einstellungen lesen", ex);
        }

        return null;
    }

    /// <summary>Ein <c>null</c> in der Datei zählt wie „nicht angegeben“, dann gilt der Standard.</summary>
    public static RecordingConfig? Parse(string json)
    {
        var root = JsonNode.Parse(json);
        RemoveNulls(root);
        var config = root.Deserialize<RecordingConfig>(Json);
        config?.Hotkeys.DropDoubled();
        return config;
    }

    private static void RemoveNulls(JsonNode? node)
    {
        if (node is JsonObject all)
        {
            foreach (var name in all.Where(p => p.Value is null).Select(p => p.Key).ToList())
            {
                all.Remove(name);
            }

            // Die Werte für OBS selbst gehen Clippy nichts an
            foreach (var (name, value) in all)
            {
                if (!name.EndsWith("settings", StringComparison.OrdinalIgnoreCase))
                {
                    RemoveNulls(value);
                }
            }
        }
        else if (node is JsonArray list)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] is null)
                {
                    list.RemoveAt(i);
                }
            }

            foreach (var value in list)
            {
                RemoveNulls(value);
            }
        }
    }

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    /// <summary>Über eine Zwischendatei, damit die Aufnahme nie eine halbe Datei liest.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".neu";
        File.WriteAllText(part, Serialize());
        File.Move(part, path, overwrite: true);
    }

    public RecordingConfig Copy() => Parse(Serialize())!;

    /// <summary>Was es in OBS nicht gibt, bleibt beim Übernehmen so, wie es der Nutzer hier eingestellt hatte.</summary>
    public RecordingConfig KeepFrom(RecordingConfig? before)
    {
        if (before is not null)
        {
            (NotGames, AlwaysGames) = (before.NotGames, before.AlwaysGames);
            (UnknownFullscreen, PauseWhenObsRuns, Clip.NameByGame) = (before.UnknownFullscreen, before.PauseWhenObsRuns, before.Clip.NameByGame);
            (OnlyWithGame, SaveGpu) = (before.OnlyWithGame, before.SaveGpu);
            Hotkeys.Pause = before.Hotkeys.Pause;
            Hotkeys.DropDoubled();
        }

        return this;
    }

    /// <summary>Freie Kennung für eine neue Tonquelle.</summary>
    public string NewKey()
    {
        for (var i = Sources.Count + 1; ; i++)
        {
            if (Sources.All(s => s.Key != $"q{i}"))
            {
                return $"q{i}";
            }
        }
    }

    /// <summary>Name, den es noch nicht gibt. OBS findet Quellen über ihren Namen (Kompressor mit Sidechain).</summary>
    public string FreeName(string wanted)
    {
        var name = wanted;
        for (var i = 2; Sources.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
        {
            name = $"{wanted} {i}";
        }

        return name;
    }

    /// <summary>Spur löschen: Die dahinter rutschen auf, auch bei den Quellen.</summary>
    public void RemoveTrack(int index)
    {
        if (index < 0 || index >= Audio.Tracks.Count || Audio.Tracks.Count == 1)
        {
            return;
        }

        Audio.Tracks.RemoveAt(index);
        foreach (var source in Sources)
        {
            var below = source.Mixers & ((1 << index) - 1);
            source.Mixers = below | (source.Mixers >> (index + 1)) << index;
        }
    }
}

public static class RecordingPicture
{
    /// <summary>Nur das erkannte Spiel. Ohne Spiel ruht die Aufnahme.</summary>
    public const string Game = "game";

    /// <summary>Das Spiel, ohne Spiel der ganze Bildschirm.</summary>
    public const string GameOrMonitor = "gameOrMonitor";

    public const string Monitor = "monitor";
}

public sealed class RecordingVideo
{
    /// <summary>Siehe <see cref="RecordingPicture"/>.</summary>
    public string Source { get; set; } = RecordingPicture.Game;

    /// <summary>Kennung wie in OBS, leer = Hauptmonitor.</summary>
    public string MonitorId { get; set; } = "";

    /// <summary>Weitere Werte der Spiel- und Bildschirmaufnahme wie in OBS (Mauszeiger, Overlays, Verfahren …).</summary>
    public JsonObject GameSettings { get; set; } = [];
    public JsonObject MonitorSettings { get; set; } = [];

    /// <summary>Leinwand, 0 = so groß wie der Monitor.</summary>
    public int BaseWidth { get; set; }
    public int BaseHeight { get; set; }

    /// <summary>Größe des Clips, 0 = wie die Leinwand.</summary>
    public int OutputWidth { get; set; }
    public int OutputHeight { get; set; }
    public int FpsNum { get; set; } = 60;
    public int FpsDen { get; set; } = 1;
    public string Scale { get; set; } = "bicubic";
    public string Format { get; set; } = "NV12";
    public string Space { get; set; } = "709";
    public string Range { get; set; } = "Partial";

    /// <summary>Nur bei HDR: Helligkeit von normalem Weiß und vom hellsten Weiß, in nits.</summary>
    public int SdrWhite { get; set; } = 300;
    public int HdrPeak { get; set; } = 1000;

    [JsonIgnore]
    public double Fps => (double)FpsNum / Math.Max(1, FpsDen);
}

public sealed class RecordingEncoder
{
    /// <summary>Kennung wie in OBS, leer = von selbst der beste (NVIDIA, AMD, Intel, zuletzt der Prozessor).</summary>
    public string Id { get; set; } = "";
    public JsonObject Settings { get; set; } = [];
}

public sealed class RecordingAudio
{
    public int SampleRate { get; set; } = 48000;
    public string Speakers { get; set; } = "Stereo";

    /// <summary>Leer = AAC.</summary>
    public string Encoder { get; set; } = "";
    public List<RecordingTrack> Tracks { get; set; } = [];
}

public sealed class RecordingTrack
{
    public string Name { get; set; } = "";
    public int Bitrate { get; set; } = 160;
}

/// <summary>Tonquelle im Mixer.</summary>
public sealed class RecordingSource
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Art wie in OBS (<see cref="RecordingSourceKind"/>), leer = der Ton des Spiels.</summary>
    public string ObsId { get; set; } = "";
    public JsonObject Settings { get; set; } = [];

    /// <summary>Faktor, 1 = 0 dB.</summary>
    public double Volume { get; set; } = 1;
    public bool Muted { get; set; }

    /// <summary>Tonspuren als Bits, 1 = Spur 1.</summary>
    public int Mixers { get; set; } = 1;

    /// <summary>Verzögerung in Millisekunden.</summary>
    public int Sync { get; set; }

    /// <summary>0 = links, 0,5 = Mitte, 1 = rechts.</summary>
    public double Balance { get; set; } = 0.5;
    public bool Mono { get; set; }
    public List<RecordingFilter> Filters { get; set; } = [];

    public bool IsOn(int track) => (Mixers >> track & 1) != 0;

    public void SetTrack(int track, bool on) => Mixers = on ? Mixers | 1 << track : Mixers & ~(1 << track);

    [JsonIgnore]
    public double Decibel
    {
        get => Volume <= 0.00001 ? double.NegativeInfinity : 20 * Math.Log10(Volume);
        set => Volume = double.IsNegativeInfinity(value) || value <= -100 ? 0 : Math.Pow(10, value / 20);
    }

    /// <summary>Programm, dessen Ton aufgenommen wird („Discord.exe“), sonst leer.</summary>
    [JsonIgnore]
    public string Program => ObsId == RecordingSourceKind.Program ? ObsWindow.Parse(ObsValue.Text(Settings["window"])).Exe : "";
}

public static class RecordingSourceKind
{
    public const string Game = "";
    public const string Microphone = "wasapi_input_capture";
    public const string Speakers = "wasapi_output_capture";
    public const string Program = "wasapi_process_output_capture";
}

public sealed class RecordingFilter
{
    public string Name { get; set; } = "";
    public string Id { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public JsonObject Settings { get; set; } = [];
}

public sealed class RecordingClip
{
    public int Seconds { get; set; } = 60;
    public string Folder { get; set; } = "";
    public string Extension { get; set; } = "mp4";

    /// <summary>Arbeitsspeicher für den Puffer, 0 = so viel wie nötig.</summary>
    public int MaxMegabytes { get; set; }
    public bool NameByGame { get; set; } = true;
}

public sealed class RecordingHotkeys
{
    public RecordingHotkey? Clip { get; set; }
    public RecordingHotkey? Pause { get; set; }

    /// <summary>Dieselbe Taste für beides hieße: Clip speichern und im selben Moment anhalten. Dann bleibt sie nur zum Clippen.</summary>
    public void DropDoubled()
    {
        if (Clip?.IsSame(Pause) == true)
        {
            Pause = null;
        }
    }
}

public sealed class RecordingHotkey
{
    /// <summary>Name in OBS, z. B. „OBS_KEY_F9“.</summary>
    public string Key { get; set; } = "";
    public bool Ctrl { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }
    public bool Win { get; set; }

    /// <summary>So steht die Taste auf der Tastatur („Ü“), null = aus dem Namen.</summary>
    public string? Label { get; set; }

    /// <summary>Drückt man für beide dasselbe? Die Beschriftung zählt nicht.</summary>
    public bool IsSame(RecordingHotkey? other) =>
        Key.Length > 0 && other is not null && (Key, Ctrl, Shift, Alt, Win) == (other.Key, other.Ctrl, other.Shift, other.Alt, other.Win);

    [JsonIgnore]
    public string Text => (Win ? "Windows + " : "") + Obs.ObsHotkeys.Describe(Label ?? Obs.ObsHotkeys.LabelOf(Key), Ctrl, Shift, Alt);
}

public sealed class RecordingFromObs
{
    public string Profile { get; set; } = "";
    public string Scenes { get; set; } = "";
    public RecordingEncoder Encoder { get; set; } = new();
}

/// <summary>So schreibt OBS ein Fenster auf: „Titel:Klasse:Programm.exe“, mit #3A für Doppelpunkte darin.</summary>
public readonly record struct ObsWindow(string Title, string Class, string Exe)
{
    public static ObsWindow Parse(string? text)
    {
        var parts = (text ?? "").Split(':').Select(p => p.Replace("#3A", ":").Replace("#22", "#")).ToArray();
        return parts.Length >= 3 ? new ObsWindow(parts[0], parts[1], parts[2]) : new ObsWindow("", "", "");
    }

    public override string ToString() => string.Join(':', new[] { Title, Class, Exe }.Select(p => p.Replace("#", "#22").Replace(":", "#3A")));
}

/// <summary>
/// Werte aus den OBS-Einstellungen lesen, egal ob sie aus einer Datei kommen oder gerade erst gesetzt wurden (dann stehen Zahlen anders im Speicher).
/// </summary>
public static class ObsValue
{
    public static double? Number(JsonNode? node)
    {
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number)
        {
            return null;
        }

        return double.TryParse(value.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;
    }

    public static bool? Flag(JsonNode? node) => node?.GetValueKind() switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };

    public static string? Text(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;
}

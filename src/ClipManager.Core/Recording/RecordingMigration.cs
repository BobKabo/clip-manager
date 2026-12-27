using System.Text.Json;
using System.Text.Json.Nodes;
using ClipManager.Core.Language;
using ClipManager.Core.Obs;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Recording;

/// <summary>
/// Einstellungen der ersten eingebauten Aufnahme (bis v0.29, <c>rekorder\einstellungen.json</c>) für die neue übersetzen, damit nach dem Update
/// niemand alles neu einstellen muss.
/// </summary>
public static class RecordingMigration
{
    public static string OldPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.DataFolder, "rekorder", "einstellungen.json");

    /// <summary>null = gibt es nicht oder ist nicht lesbar.</summary>
    public static RecordingConfig? Load(string path)
    {
        try
        {
            return File.Exists(path) ? Convert(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static RecordingConfig? Convert(string json)
    {
        JsonObject? old;
        try
        {
            old = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (old is null)
        {
            return null;
        }

        string? Text(string name) => ObsValue.Text(old[name]) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;
        int Number(string name, int otherwise) => (int)(ObsValue.Number(old[name]) ?? otherwise);

        // Den ganzen Bildschirm nahm die alte Aufnahme ohne eigene Spur für das Spiel auf, jetzt bekommt es immer eine
        var config = new RecordingSetup
        {
            Picture = string.Equals(Text("Picture"), "Monitor", StringComparison.OrdinalIgnoreCase) ? RecordingPicture.Monitor : RecordingPicture.Game,
            Quality = QualityFor(Number("Bitrate", 10000)),
            Microphone = ObsValue.Flag(old["Microphone"]) == false ? null : Text("MicrophoneDevice") ?? "default",
            Discord = false,
            Media = false,
            Seconds = Math.Clamp(Number("ClipSeconds", 60), 5, 600),
            Folder = Text("ClipFolder") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clippy"),
            Hotkey = new RecordingHotkey { Key = "OBS_KEY_" + (Text("Hotkey") ?? "F9").ToUpperInvariant() },
        }.Apply(null, default, []);

        if (config.Sources.FirstOrDefault(s => s.ObsId == RecordingSourceKind.Microphone) is { } microphone)
        {
            microphone.Decibel = Math.Clamp(Number("MicrophoneDb", 0), -20, 30);
        }

        foreach (var (track, exe) in new[] { ("Discord", Text("VoiceApp")), (L.T("Musik"), Text("MusicApp")), ("Browser", Text("BrowserApp")) })
        {
            if (exe is not null)
            {
                var app = ObsSetupPlan.BrowserFor(exe);
                RecordingSetup.Add(config, track, (app.Name, RecordingSourceKind.Program, RecordingPresets.Program(app)));
            }
        }

        config.NotGames = [.. (old["NotGames"] as JsonArray ?? []).Select(ObsValue.Text).OfType<string>().Where(exe => exe.Length > 0)];
        return config;
    }

    private static ObsQuality QualityFor(int bitrate) => ObsSetupPlan.Presets.MinBy(p => Math.Abs(p.Bitrate - bitrate))!.Quality;
}

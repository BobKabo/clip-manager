using System.Globalization;

namespace ClipManager.Core.Recording;

/// <summary>Was beim Übernehmen aus OBS mitkommt, in Worten.</summary>
public static class RecordingSummary
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static IReadOnlyList<(string Label, string Value)> Of(ObsImportResult import, IReadOnlyList<(string Id, string Name)> monitors)
    {
        var config = import.Config;
        var video = config.Video;
        var list = new List<(string, string)>
        {
            ("Kodierer", $"{EncoderName(config.Encoder.Id)}, {RecordingPresets.Describe(config.Encoder)}"),
            ("Bild", $"{video.OutputWidth}×{video.OutputHeight}, {video.Fps.ToString("0.##", German)} FPS, " + video.Source switch
            {
                RecordingPicture.Game => "nur das Spiel",
                RecordingPicture.Monitor => "ganzer Bildschirm",
                _ => "Spiel, sonst der Bildschirm",
            }),
        };
        if (video.Source != RecordingPicture.Game && monitors.FirstOrDefault(m => m.Id == video.MonitorId).Name is { } monitor)
        {
            list.Add(("Monitor", monitor));
        }

        list.Add(("Clip-Länge", $"{config.Clip.Seconds} Sekunden"));
        list.Add(("Clip-Ordner", config.Clip.Folder.Length > 0 ? config.Clip.Folder : "keiner eingestellt"));
        list.Add(("Clip-Taste", config.Hotkeys.Clip?.Text ?? "keine eingestellt"));
        list.Add(("Spuren", string.Join(", ", config.Audio.Tracks.Select((t, i) => $"{i + 1} {t.Name}"))));
        foreach (var source in config.Sources)
        {
            var parts = new List<string> { source.Muted ? "stumm" : Decibel(source) };
            var tracks = Enumerable.Range(0, config.Audio.Tracks.Count).Where(source.IsOn).Select(t => (t + 1).ToString()).ToList();
            parts.Add(tracks.Count == 0 ? "auf keiner Spur" : tracks.Count == 1 ? $"Spur {tracks[0]}" : $"Spuren {string.Join(", ", tracks)}");
            if (source.Sync != 0)
            {
                parts.Add($"{source.Sync} ms verzögert");
            }

            parts.AddRange(source.Filters.Select(f => f.Enabled ? f.Name : f.Name + " (aus)"));
            list.Add((source.Name, string.Join(", ", parts)));
        }

        list.Add(("Clip-Ton", import.ClipSound is null ? "keiner" : Path.GetFileNameWithoutExtension(import.ClipSound.Replace('\\', '/')) + (import.ClipSoundVolume < 100 ? $", {import.ClipSoundVolume} %" : "")));
        return list;
    }

    public static string Decibel(RecordingSource source) => source.Decibel <= -60 ? "−∞ dB" : source.Decibel.ToString("0.0", German).Replace("-", "−") + " dB";

    /// <summary>Kurzer Name für die üblichen Kodierer.</summary>
    public static string EncoderName(string id) => id switch
    {
        "obs_nvenc_h264_tex" => "NVIDIA NVENC H.264",
        "obs_nvenc_hevc_tex" => "NVIDIA NVENC HEVC",
        "obs_nvenc_av1_tex" => "NVIDIA NVENC AV1",
        "h264_texture_amf" => "AMD H.264",
        "h265_texture_amf" => "AMD HEVC",
        "av1_texture_amf" => "AMD AV1",
        "obs_qsv11_v2" => "Intel QuickSync H.264",
        "obs_qsv11_hevc" => "Intel QuickSync HEVC",
        "obs_qsv11_av1" => "Intel QuickSync AV1",
        "obs_x264" => "x264 (Prozessor)",
        "" => "der beste für diesen PC",
        _ => id,
    };
}

using ClipManager.Core.Language;
using System.Globalization;

namespace ClipManager.Core.Recording;

/// <summary>Was beim Übernehmen aus OBS mitkommt, in Worten.</summary>
public static class RecordingSummary
{
    public static IReadOnlyList<(string Label, string Value)> Of(ObsImportResult import, IReadOnlyList<(string Id, string Name)> monitors)
    {
        var config = import.Config;
        var video = config.Video;
        var list = new List<(string, string)>
        {
            (L.T("Kodierer"), $"{EncoderName(config.Encoder.Id)}, {RecordingPresets.Describe(config.Encoder)}"),
            (L.T("Bild"), $"{video.OutputWidth}×{video.OutputHeight}, {video.Fps.ToString("0.##", L.Culture)} FPS, " + video.Source switch
            {
                RecordingPicture.Game => L.T("nur das Spiel"),
                RecordingPicture.Monitor => L.T("ganzer Desktop"),
                _ => L.T("Spiel, sonst der Desktop"),
            }),
        };
        if (video.Source != RecordingPicture.Game && monitors.FirstOrDefault(m => m.Id == video.MonitorId).Name is { } monitor)
        {
            list.Add((L.T("Monitor"), monitor));
        }

        list.Add((L.T("Clip-Länge"), L.F($"{config.Clip.Seconds} Sekunden")));
        list.Add((L.T("Clip-Ordner"), config.Clip.Folder.Length > 0 ? config.Clip.Folder : L.T("keiner eingestellt")));
        list.Add((L.T("Clip-Taste"), config.Hotkeys.Clip?.Text ?? L.T("keine eingestellt")));
        list.Add((L.T("Spuren"), string.Join(", ", config.Audio.Tracks.Select((t, i) => $"{i + 1} {t.Name}"))));
        foreach (var source in config.Sources)
        {
            var parts = new List<string> { source.Muted ? L.T("stumm") : Decibel(source) };
            var tracks = Enumerable.Range(0, config.Audio.Tracks.Count).Where(source.IsOn).Select(t => (t + 1).ToString()).ToList();
            parts.Add(tracks.Count == 0 ? L.T("auf keiner Spur") : tracks.Count == 1 ? L.F($"Spur {tracks[0]}") : L.F($"Spuren {string.Join(", ", tracks)}"));
            if (source.Sync != 0)
            {
                parts.Add(L.F($"{source.Sync} ms verzögert"));
            }

            parts.AddRange(source.Filters.Select(f => f.Enabled ? f.Name : f.Name + L.T(" (aus)")));
            list.Add((source.Name, string.Join(", ", parts)));
        }

        list.Add((L.T("Clip-Ton"), import.ClipSound is null ? L.T("keiner") : Path.GetFileNameWithoutExtension(import.ClipSound.Replace('\\', '/')) + (import.ClipSoundVolume < 100 ? $", {import.ClipSoundVolume} %" : "")));
        return list;
    }

    public static string Decibel(RecordingSource source) => source.Decibel <= -60 ? "−∞ dB" : source.Decibel.ToString("0.0", L.Culture).Replace("-", "−") + " dB";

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
        "obs_x264" => L.T("x264 (Prozessor)"),
        "" => L.T("der beste für diesen PC"),
        _ => id,
    };
}

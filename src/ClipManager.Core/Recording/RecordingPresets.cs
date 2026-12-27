using System.Text.Json.Nodes;
using ClipManager.Core.Obs;

namespace ClipManager.Core.Recording;

/// <summary>Fertige Einstellungen: Qualitätsstufen und der Anfang für Leute, die noch nie OBS hatten.</summary>
public static class RecordingPresets
{
    /// <summary>Werte einer Stufe für diesen Encoder. Bei NVIDIA genau Kevs Einstellung.</summary>
    public static RecordingEncoder Encoder(ObsQuality quality, string encoderId)
    {
        var preset = ObsSetupPlan.PresetFor(quality);
        var kind = encoderId.Contains("nvenc", StringComparison.OrdinalIgnoreCase) ? ObsEncoderKind.Nvidia
            : encoderId.Contains("amf", StringComparison.OrdinalIgnoreCase) ? ObsEncoderKind.Amd : ObsEncoderKind.Cpu;
        var settings = ObsConfigWriter.EncoderSettings(new ObsSetupOptions { Quality = quality, Encoder = kind });
        settings.Remove("preset2");
        settings.Remove("psycho_aq");
        if (encoderId.Contains("hevc") || encoderId.Contains("h265") || encoderId.Contains("av1"))
        {
            settings["profile"] = "main";
        }

        if (encoderId.Contains("qsv"))
        {
            // Intel kennt andere Namen für dieselben Dinge
            settings.Remove("preset");
            settings["max_bitrate"] = preset.MaxBitrate;
        }

        return new RecordingEncoder { Id = encoderId, Settings = settings };
    }

    /// <summary>Welche Stufe ist eingestellt? null = etwas Eigenes.</summary>
    public static ObsQuality? QualityOf(RecordingEncoder encoder)
    {
        foreach (var preset in ObsSetupPlan.Presets)
        {
            if (JsonNode.DeepEquals(Encoder(preset.Quality, encoder.Id).Settings, encoder.Settings))
            {
                return preset.Quality;
            }
        }

        return null;
    }

    /// <summary>„VBR 10 Mbit/s“, „CQP 20“ …</summary>
    public static string Describe(RecordingEncoder encoder)
    {
        double? Number(params string[] names) => names.Select(n => ObsValue.Number(encoder.Settings[n])).FirstOrDefault(d => d is not null);
        var rate = (ObsValue.Text(encoder.Settings["rate_control"]) ?? "").ToUpperInvariant();
        var level = rate switch
        {
            "CQP" or "CQ" => Number("cqp", "target_quality", "qpi"),
            "CRF" => Number("crf"),
            "ICQ" or "LA_ICQ" => Number("icq_quality"),
            "CQVBR" => Number("target_quality", "cqp"),
            _ => null,
        };
        if (level is not null)
        {
            return $"{rate} {level:0}";
        }

        // Bei fester Qualität steht oft noch eine Bitrate daneben, die gar nicht gilt
        return rate is not ("CQP" or "CQ" or "CRF" or "ICQ" or "LA_ICQ" or "CQVBR" or "QVBR") && Number("bitrate") is { } bitrate ? $"{rate} {(bitrate / 1000).ToString("0.#", German)} Mbit/s".Trim() : rate.Length > 0 ? rate : "Standard";
    }

    private static readonly System.Globalization.CultureInfo German = System.Globalization.CultureInfo.GetCultureInfo("de-DE");

    /// <summary>
    /// Ohne OBS von vorne: Spiel, Mikro, Discord und Spotify/Browser je auf einer eigenen Spur, Spur 1 mit allem, wie beim OBS-Assistenten.
    /// </summary>
    public static RecordingConfig Fresh(string encoderId, string clipFolder, IReadOnlyList<ObsApp> mediaApps)
    {
        var config = new RecordingConfig
        {
            Encoder = Encoder(ObsQuality.Medium, encoderId),
            Clip = { Folder = clipFolder },
            Hotkeys = { Clip = new RecordingHotkey { Key = ObsHotkeys.Default.ObsName } },
        };
        void Add(string track, params (string Name, string ObsId, JsonObject Settings)[] sources)
        {
            var number = config.Audio.Tracks.Count;
            config.Audio.Tracks.Add(new RecordingTrack { Name = track });
            foreach (var (name, id, settings) in sources)
            {
                config.Sources.Add(new RecordingSource { Key = config.NewKey(), Name = name, ObsId = id, Settings = settings, Mixers = 1 | 1 << number });
            }
        }

        Add("Alles");
        Add("Spiel", ("Spiel", RecordingSourceKind.Game, []));
        Add("Mikro", ("Mikro", RecordingSourceKind.Microphone, new JsonObject { ["device_id"] = "default" }));
        Add("Discord", ("Discord", RecordingSourceKind.Program, Program(new ObsApp("Discord", "Discord.exe"))));
        if (mediaApps.Count > 0)
        {
            Add(ObsSetupPlan.MediaTrackName(mediaApps), [.. mediaApps.Select(a => (a.Name, RecordingSourceKind.Program, Program(a)))]);
        }

        return config;
    }

    /// <summary>Ton eines Programms, gefunden über die exe: Titel und Fenster dürfen sich ändern.</summary>
    public static JsonObject Program(ObsApp app) => new()
    {
        ["window"] = new ObsWindow(app.Name, app.WindowClass, app.Exe).ToString(),
        ["priority"] = 2,
    };
}

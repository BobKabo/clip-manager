using System.Text.Json.Nodes;
using ClipManager.Core.Obs;
using ClipManager.Core.Recording;

namespace ClipManager.Core.Tests;

/// <summary>„Aus OBS übernehmen“: Was in OBS eingestellt ist, muss genauso in Clippys Aufnahme ankommen.</summary>
public class RecordingImportTests
{
    /// <summary>Wie bei Kev: fünf Spuren, NVIDIA mit CQP 20, Limiter auf dem Mikro.</summary>
    private const string KevProfile = """
        [General]
        Name=Kevs Profil

        [Output]
        Mode=Advanced

        [AdvOut]
        RecType=Standard
        RecEncoder=obs_nvenc_h264_tex
        RecFilePath=F:\\OBS Clips
        RecFormat2=hybrid_mp4
        RecTracks=31
        RecRB=true
        RecRBTime=90
        RecRBSize=2048
        Track1Name=Alles
        Track2Name=Spiel
        Track3Name=Mikro
        Track4Name=Discord
        Track5Name=Spotify
        Track3Bitrate=192

        [Video]
        BaseCX=2560
        BaseCY=1440
        OutputCX=1920
        OutputCY=1080
        FPSType=0
        FPSCommon=60
        ScaleType=lanczos

        [Hotkeys]
        OBSBasic.SaveReplayBuffer={"bindings":[{"control":true,"key":"OBS_KEY_OEM_1"}]}
        """;

    private const string KevScenes = """
        {
          "name": "Kevs Szenen", "current_scene": "Spielen", "current_program_scene": "Spielen",
          "AuxAudioDevice1": { "id": "wasapi_input_capture", "versioned_id": "wasapi_input_capture", "name": "Mikrofon", "mixers": 5, "volume": 1.4125,
            "sync": 150000000, "flags": 2, "balance": 0.5, "settings": { "device_id": "{mikro}" },
            "filters": [
              { "id": "noise_suppress_filter", "versioned_id": "noise_suppress_filter_v2", "name": "Rauschen", "enabled": false, "settings": { "method": "rnnoise" } },
              { "id": "limiter_filter", "versioned_id": "limiter_filter", "name": "Limiter", "enabled": true, "settings": { "threshold": -6.5, "release_time": 80 } }
            ] },
          "sources": [
            { "id": "scene", "name": "Spielen", "settings": { "items": [
              { "name": "Altes Mikro", "visible": false }, { "name": "Discord", "visible": true }, { "name": "Spotify", "visible": true }, { "name": "Spiel", "visible": true } ] } },
            { "id": "scene", "name": "Andere", "settings": { "items": [ { "name": "Woanders", "visible": true } ] } },
            { "id": "game_capture", "name": "Spiel", "mixers": 3, "volume": 0.5, "settings": { "capture_mode": "any_fullscreen", "capture_audio": true, "capture_cursor": false, "window": "a:b:c.exe" } },
            { "id": "wasapi_process_output_capture", "name": "Discord", "mixers": 9, "settings": { "window": "Discord:Chrome_WidgetWin_1:Discord.exe", "priority": 2 } },
            { "id": "wasapi_process_output_capture", "name": "Spotify", "mixers": 17, "muted": true, "settings": { "window": "Spotify:Chrome_WidgetWin_1:Spotify.exe", "priority": 2 } },
            { "id": "wasapi_input_capture", "name": "Altes Mikro", "mixers": 255, "settings": {} },
            { "id": "wasapi_input_capture", "name": "Woanders", "mixers": 255, "settings": {} }
          ],
          "modules": { "scripts-tool": [ { "path": "C:/Kev/obs/clip-ton.lua", "settings": { "volume": 40, "sound": "C:/Töne/pling.wav" } } ] }
        }
        """;

    private static ObsImportResult Import(string profile, string scenes = "{}", string? record = null, string? stream = null) =>
        ObsImport.Convert(IniFile.Parse(profile), record is null ? null : (JsonObject)JsonNode.Parse(record)!, stream is null ? null : (JsonObject)JsonNode.Parse(stream)!,
            (JsonObject)JsonNode.Parse(scenes)!, "Ordner", "Szenen");

    private static ObsImportResult Kev() => Import(KevProfile, KevScenes, """{ "rate_control": "CQP", "cqp": 20, "preset": "p5" }""");

    [Fact]
    public void Kev_KeepsAllFiveTracks()
    {
        var config = Kev().Config;

        Assert.Equal(["Alles", "Spiel", "Mikro", "Discord", "Spotify"], config.Audio.Tracks.Select(t => t.Name));
        Assert.Equal(192, config.Audio.Tracks[2].Bitrate);
        Assert.Equal(160, config.Audio.Tracks[0].Bitrate);
        int Mixers(string name) => config.Sources.Single(s => s.Name == name).Mixers;
        Assert.Equal(0b00011, Mixers("Spiel"));
        Assert.Equal(0b00101, Mixers("Mikrofon"));
        Assert.Equal(0b01001, Mixers("Discord"));
        Assert.Equal(0b10001, Mixers("Spotify"));
        Assert.Equal(4, config.Sources.Count);
        Assert.Equal(4, config.Sources.Select(s => s.Key).Distinct().Count());
    }

    [Fact]
    public void Kev_TakesVolumeDelayAndFilters()
    {
        var mic = Kev().Config.Sources.Single(s => s.Name == "Mikrofon");

        Assert.Equal(3, mic.Decibel, 1);
        Assert.Equal(150, mic.Sync);
        Assert.True(mic.Mono);
        Assert.Equal("{mikro}", (string?)mic.Settings["device_id"]);
        Assert.Equal(["Rauschen", "Limiter"], mic.Filters.Select(f => f.Name));
        Assert.Equal("noise_suppress_filter_v2", mic.Filters[0].Id);
        Assert.False(mic.Filters[0].Enabled);
        Assert.True(mic.Filters[1].Enabled);
        Assert.Equal(-6.5, (double)mic.Filters[1].Settings["threshold"]!);
        Assert.True(Kev().Config.Sources.Single(s => s.Name == "Spotify").Muted);
    }

    [Fact]
    public void Kev_TakesPictureEncoderAndClip()
    {
        var result = Kev();
        var config = result.Config;

        Assert.Equal(RecordingPicture.Game, config.Video.Source);
        Assert.Equal((2560, 1440, 1920, 1080), (config.Video.BaseWidth, config.Video.BaseHeight, config.Video.OutputWidth, config.Video.OutputHeight));
        Assert.Equal(60, config.Video.Fps);
        Assert.Equal("lanczos", config.Video.Scale);
        Assert.False((bool)config.Video.GameSettings["capture_cursor"]!);
        Assert.False(config.Video.GameSettings.ContainsKey("window"));
        Assert.False(config.Video.GameSettings.ContainsKey("capture_mode"));
        Assert.Equal("obs_nvenc_h264_tex", config.Encoder.Id);
        Assert.Equal(20, (int)config.Encoder.Settings["cqp"]!);
        Assert.Equal(@"F:\OBS Clips", config.Clip.Folder);
        Assert.Equal(90, config.Clip.Seconds);
        Assert.Equal(2048, config.Clip.MaxMegabytes);
        Assert.Equal("Strg + ", config.Hotkeys.Clip!.Text[..7]);
        Assert.Equal("Kevs Profil", result.ProfileName);
        Assert.Equal("Kevs Szenen", result.ScenesName);
        Assert.Equal((@"C:\Töne\pling.wav", 40), (result.ClipSound, result.ClipSoundVolume));
        Assert.Contains(result.Notes, n => n.Contains("Altes Mikro"));
        Assert.DoesNotContain(result.Notes, n => n.Contains("Woanders"));
    }

    [Fact]
    public void FromObs_IsItsOwnCopy()
    {
        var config = Kev().Config;
        config.Encoder.Settings["cqp"] = 30;

        Assert.Equal(20, (int)config.FromObs!.Encoder.Settings["cqp"]!);
    }

    [Fact]
    public void GapsInTracks_CloseUp()
    {
        // OBS nimmt nur Spur 1, 3 und 6 auf: Im Clip sind das 1, 2 und 3
        var config = Import("[Output]\nMode=Advanced\n[AdvOut]\nRecEncoder=obs_x264\nRecTracks=37\nTrack3Name=Mikro", """
            { "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mic", "mixers": 38, "settings": {} } }
            """).Config;

        Assert.Equal(["Alles", "Mikro", "Spur 6"], config.Audio.Tracks.Select(t => t.Name));
        Assert.Equal(0b110, config.Sources.Single().Mixers);
    }

    [Theory]
    [InlineData("HQ", 1920, 1080, 16)]
    [InlineData("Small", 1920, 1080, 23)]
    [InlineData("HQ", 1280, 720, 14)]
    [InlineData("HQ", 640, 360, 10)]
    public void SimpleMode_CalculatesLikeObs(string quality, int width, int height, int cqp)
    {
        var encoder = Import($"[Output]\nMode=Simple\n[SimpleOutput]\nRecQuality={quality}\nRecEncoder=nvenc\nRecTracks=3\n[Video]\nOutputCX={width}\nOutputCY={height}").Config;

        // 1280x720 hat 1468 Punkte Diagonale, bis 2000 zieht OBS ab (CROSS_DIST_CUTOFF)
        Assert.Equal("obs_nvenc_h264_tex", encoder.Encoder.Id);
        Assert.Equal("CQP", (string?)encoder.Encoder.Settings["rate_control"]);
        Assert.Equal(cqp, (int)encoder.Encoder.Settings["cqp"]!);
        Assert.Equal(2, encoder.Audio.Tracks.Count);
        Assert.Equal(512, encoder.Clip.MaxMegabytes);
    }

    [Fact]
    public void SimpleMode_SameAsStream_HasOneTrack()
    {
        var config = Import("[Output]\nMode=Simple\n[SimpleOutput]\nRecQuality=Stream\nStreamEncoder=x264\nVBitrate=8000\nRecTracks=7").Config;

        Assert.Equal("obs_x264", config.Encoder.Id);
        Assert.Equal(8000, (int)config.Encoder.Settings["bitrate"]!);
        Assert.Single(config.Audio.Tracks);
        Assert.Equal(0, config.Clip.MaxMegabytes); // feste Bitrate: Die Aufnahme rechnet selbst
    }

    [Fact]
    public void OldNvidiaNames_AreTranslated()
    {
        var encoder = Import("[Output]\nMode=Advanced\n[AdvOut]\nRecEncoder=jim_nvenc", record: """{ "preset2": "p6", "psycho_aq": false, "bitrate": 9000 }""").Config.Encoder;

        Assert.Equal("obs_nvenc_h264_tex", encoder.Id);
        Assert.Equal("p6", (string?)encoder.Settings["preset"]);
        Assert.False((bool)encoder.Settings["adaptive_quantization"]!);
        Assert.False(encoder.Settings.ContainsKey("preset2"));
    }

    [Fact]
    public void RecordingUsesStreamEncoder_WhenObsDoes()
    {
        var config = Import("[Output]\nMode=Advanced\n[AdvOut]\nRecEncoder=none\nEncoder=obs_x264\nRescaleFilter=3\nRescaleRes=1280x720",
            stream: """{ "bitrate": 7000 }""", record: """{ "bitrate": 1 }""").Config;

        Assert.Equal(7000, (int)config.Encoder.Settings["bitrate"]!);
        Assert.Equal((1280, 720), (config.Video.OutputWidth, config.Video.OutputHeight));
    }

    [Theory]
    [InlineData("FPSType=0\nFPSCommon=59.94", 60000, 1001)]
    [InlineData("FPSType=1\nFPSInt=144", 144, 1)]
    [InlineData("FPSType=2\nFPSNum=120\nFPSDen=2", 120, 2)]
    [InlineData("FPSType=0", 30, 1)]
    public void Fps_AllThreeWays(string lines, int num, int den) =>
        Assert.Equal((num, den), (Import("[Video]\n" + lines).Config.Video.FpsNum, Import("[Video]\n" + lines).Config.Video.FpsDen));

    [Fact]
    public void Groups_AndNestedScenes_Count_UnknownFilters_AreNamed()
    {
        var result = Import("", """
            { "current_scene": "A", "sources": [
                { "id": "scene", "name": "A", "settings": { "items": [ { "name": "G", "visible": true }, { "name": "B", "visible": true }, { "name": "Bild", "visible": true }, { "name": "Browser", "visible": true } ] } },
                { "id": "scene", "name": "B", "settings": { "items": [ { "name": "A", "visible": true }, { "name": "Schirm", "visible": true } ] } },
                { "id": "monitor_capture", "name": "Schirm", "settings": { "monitor_id": "M1", "method": 2 } },
                { "id": "image_source", "name": "Bild", "settings": {} },
                { "id": "browser_source", "name": "Browser", "settings": {} },
                { "id": "wasapi_output_capture", "name": "Alles", "monitoring_type": 1, "settings": { "device_id": "default" },
                  "filters": [ { "id": "reafir_fx", "name": "Fremd" }, { "id": "crop_filter", "name": "Rand" }, { "id": "vst_filter", "name": "VST", "settings": { "plugin_path": "x.dll" } } ] } ],
              "groups": [ { "id": "group", "name": "G", "settings": { "items": [ { "name": "Alles", "visible": true } ] } } ] }
            """);

        var source = result.Config.Sources.Single();
        Assert.Equal(RecordingSourceKind.Speakers, source.ObsId);
        Assert.True(source.Muted); // nur Monitoring: in OBS auch nicht im Clip
        Assert.Equal("VST", source.Filters.Single().Name);
        Assert.Equal((RecordingPicture.Monitor, "M1"), (result.Config.Video.Source, result.Config.Video.MonitorId));
        Assert.Equal(2, (int)result.Config.Video.MonitorSettings["method"]!);
        Assert.Contains(result.Notes, n => n.Contains("„Fremd“"));
        Assert.DoesNotContain(result.Notes, n => n.Contains("Rand"));
        Assert.Contains(result.Notes, n => n.Contains("„Bild“"));
        Assert.Contains(result.Notes, n => n.Contains("„Browser“"));
    }

    [Fact]
    public void Summary_SaysWhatComesAlong()
    {
        var import = Kev();
        var lines = RecordingSummary.Of(import, []).ToDictionary(l => l.Label, l => l.Value);

        Assert.Equal("NVIDIA NVENC H.264, CQP 20", lines["Kodierer"]);
        Assert.Equal("1920×1080, 60 FPS, nur das Spiel", lines["Bild"]);
        Assert.Equal("90 Sekunden", lines["Clip-Länge"]);
        Assert.Equal("1 Alles, 2 Spiel, 3 Mikro, 4 Discord, 5 Spotify", lines["Spuren"]);
        Assert.Equal("3,0 dB, Spuren 1, 3, 150 ms verzögert, Rauschen (aus), Limiter", lines["Mikrofon"]);
        Assert.Equal("−6,0 dB, Spuren 1, 2", lines["Spiel"]);
        Assert.StartsWith("stumm, ", lines["Spotify"]);
        Assert.DoesNotContain("Monitor", lines.Keys);

        import.Config.Video.Source = RecordingPicture.GameOrMonitor;
        import.Config.Video.MonitorId = "m1";
        import.Config.Sources[1].Mixers = 0;
        import.Config.Sources[1].Volume = 0;
        lines = RecordingSummary.Of(import, [("m1", "Links")]).ToDictionary(l => l.Label, l => l.Value);
        Assert.Equal("Links", lines["Monitor"]);
        Assert.Equal("−∞ dB, auf keiner Spur", lines["Spiel"]);
    }

    [Fact]
    public void ReadsFiles_AndLeavesObsAlone()
    {
        using var dir = new TempDir();
        var profile = Directory.CreateDirectory(Path.Combine(dir.Path, "basic", "profiles", "Kev")).FullName;
        var scenes = Directory.CreateDirectory(Path.Combine(dir.Path, "basic", "scenes")).FullName;
        File.WriteAllText(Path.Combine(profile, "basic.ini"), KevProfile);
        File.WriteAllText(Path.Combine(profile, "recordEncoder.json"), """{ "cqp": 18, "rate_control": "CQP" }""");
        File.WriteAllText(Path.Combine(scenes, "Kev.json"), KevScenes);
        var before = Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);

        var result = ObsImport.Read(dir.Path, "Kev", "Kev");

        Assert.Equal(18, (int)result!.Config.Encoder.Settings["cqp"]!);
        Assert.Equal(4, result.Config.Sources.Count);
        Assert.Equal(before, Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText));
        Assert.Null(ObsImport.Read(dir.Path, "Gibtsnicht", "Kev"));
    }

    [Fact]
    public void ClippysOwnObsProfile_ComesBackTheSame()
    {
        // Was der OBS-Assistent schreibt, muss die Übernahme genauso wieder lesen
        var options = new ObsSetupOptions { Encoder = ObsEncoderKind.Nvidia, MicrophoneId = "{mikro}" };
        var tracks = ObsSetupPlan.Tracks(options);
        var config = ObsImport.Convert(IniFile.Parse("[Output]\nMode=Advanced\n[AdvOut]\nRecEncoder=obs_nvenc_h264_tex\nRecTracks=" + ((1 << tracks.Count) - 1)),
            ObsConfigWriter.EncoderSettings(options), null, ObsConfigWriter.SceneCollection(options, tracks)).Config;

        Assert.Equal(tracks.Count, config.Audio.Tracks.Count);
        Assert.Contains(config.Sources, s => s.ObsId == RecordingSourceKind.Game && s.Mixers == 0b11);
        Assert.Contains(config.Sources, s => s.ObsId == RecordingSourceKind.Microphone);
        Assert.Contains(config.Sources, s => s.Program == "Discord.exe");
        Assert.All(config.Sources, s => Assert.True(s.IsOn(0)));
    }
}

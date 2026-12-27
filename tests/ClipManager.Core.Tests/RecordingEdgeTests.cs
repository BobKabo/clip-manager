using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using ClipManager.Core.Obs;
using ClipManager.Core.Recording;
using ClipManager.Core.Toast;
using ClipManager.Core.Updates;

namespace ClipManager.Core.Tests;

/// <summary>Randfälle der Aufnahme ohne OBS: Profile, wie sie bei echten Leuten herumliegen, kaputte Dateien, nichts geht beim Speichern verloren.</summary>
public class RecordingEdgeTests
{
    private const string Advanced = "[Output]\nMode=Advanced\n[AdvOut]\nRecEncoder=obs_nvenc_h264_tex\n";

    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static ObsImportResult Import(string profile, string? scenes = "{}", string? record = null, string? stream = null) =>
        ObsImport.Convert(IniFile.Parse(profile), record is null ? null : Json(record), stream is null ? null : Json(stream), scenes is null ? null : Json(scenes), "Ordner", "Szenen");

    /// <summary>Eine Szene, in der alle Quellen sichtbar sind.</summary>
    private static string Scene(params string[] sources)
    {
        var items = new JsonArray([.. sources.Select(s => (JsonNode)new JsonObject { ["name"] = (string)Json(s)["name"]!, ["visible"] = true })]);
        var all = new JsonArray([.. sources.Select(s => (JsonNode)Json(s)), new JsonObject { ["id"] = "scene", ["name"] = "Szene", ["settings"] = new JsonObject { ["items"] = items } }]);
        return new JsonObject { ["current_scene"] = "Szene", ["sources"] = all }.ToJsonString();
    }

    // ---------- Kodierer ----------

    [Theory]
    [InlineData("obs_nvenc_hevc_tex", """{ "rate_control": "CQP", "cqp": 22, "preset": "p6", "tune": "hq", "multipass": "fullres", "bf": 0, "lookahead": true }""", "NVIDIA NVENC HEVC, CQP 22", 700)]
    [InlineData("obs_nvenc_av1_tex", """{ "rate_control": "VBR", "bitrate": 12000, "max_bitrate": 18000, "profile": "main10" }""", "NVIDIA NVENC AV1, VBR 12 Mbit/s", 0)]
    [InlineData("h265_texture_amf", """{ "rate_control": "QVBR", "qvbr_quality_level": 21, "ffmpeg_opts": "MaxNumRefFrames=4" }""", "AMD HEVC, QVBR", 700)]
    [InlineData("av1_texture_amf", """{ "rate_control": "CBR", "bitrate": 8500 }""", "AMD AV1, CBR 8,5 Mbit/s", 0)]
    [InlineData("obs_qsv11_hevc", """{ "rate_control": "ICQ", "icq_quality": 19, "target_usage": "TU4" }""", "Intel QuickSync HEVC, ICQ 19", 700)]
    [InlineData("obs_x264", """{ "rate_control": "CRF", "crf": 17, "x264opts": "ref=4", "tune": "" }""", "x264 (Prozessor), CRF 17", 700)]
    [InlineData("obs_x264", """{ "rate_control": "ABR", "bitrate": 20000 }""", "x264 (Prozessor), ABR 20 Mbit/s", 0)]
    [InlineData("ein_fremder_encoder", """{ "ganz": { "eigen": [1, 2.5, null] } }""", "ein_fremder_encoder, Standard", 0)]
    public void EveryEncoder_ComesOverOneToOne(string id, string settings, string words, int megabytes)
    {
        var import = Import($"[Output]\nMode=Advanced\n[AdvOut]\nRecEncoder={id}\nRecRBSize=700", record: settings, stream: """{ "bitrate": 1 }""");

        Assert.Equal(id, import.Config.Encoder.Id);
        Assert.True(JsonNode.DeepEquals(Json(settings), import.Config.Encoder.Settings), import.Config.Encoder.Settings.ToJsonString());
        Assert.Equal(megabytes, import.Config.Clip.MaxMegabytes); // bei fester Bitrate rechnet die Aufnahme selbst
        Assert.Equal(words, RecordingSummary.Of(import, []).Single(l => l.Label == "Kodierer").Value);

        // Auch einmal durch die Datei darf kein Wert anders werden
        Assert.True(JsonNode.DeepEquals(Json(settings), import.Config.Copy().Encoder.Settings));
    }

    [Theory]
    [InlineData("jim_hevc_nvenc", "obs_nvenc_hevc_tex")]
    [InlineData("jim_av1_nvenc", "obs_nvenc_av1_tex")]
    [InlineData("ffmpeg_nvenc", "obs_nvenc_h264_tex")]
    [InlineData("ffmpeg_hevc_nvenc", "obs_nvenc_hevc_tex")]
    public void OldNvidiaNames_KeepEverythingElse(string before, string now)
    {
        var encoder = Import($"[Output]\nMode=Advanced\n[AdvOut]\nRecEncoder={before}", record: """{ "rate_control": "CQP", "cqp": 18, "bf": 3, "multipass": "disabled" }""").Config.Encoder;

        Assert.Equal(now, encoder.Id);
        Assert.Equal((18, 3, "disabled"), ((int)encoder.Settings["cqp"]!, (int)encoder.Settings["bf"]!, (string?)encoder.Settings["multipass"]));

        // OBS speichert nur Geändertes. Ohne Eintrag gelten die Standardwerte von OBS
        Assert.Equal("p5", (string?)encoder.Settings["preset"]);
        Assert.True((bool)encoder.Settings["adaptive_quantization"]!);
    }

    /// <summary>
    /// OBS schreibt nur, was man geändert hat: Wer von Bitrate auf CQP wechselt und die vorgegebene 20 lässt, hat die alte Bitrate noch
    /// in der Datei, aber keine Qualität. Die Bitrate gilt dann nicht.
    /// </summary>
    [Theory]
    [InlineData("CQP")]
    [InlineData("CRF")]
    [InlineData("ICQ")]
    public void Describe_QualityMode_NeverShowsTheUnusedBitrate(string rate)
    {
        var words = RecordingPresets.Describe(new RecordingEncoder { Settings = new JsonObject { ["rate_control"] = rate, ["bitrate"] = 8000 } });

        Assert.StartsWith(rate, words);
        Assert.DoesNotContain("Mbit/s", words);
    }

    [Fact]
    public void Describe_StrangeValues_DoNotThrow()
    {
        Assert.Equal("Standard", RecordingPresets.Describe(new RecordingEncoder { Settings = Json("""{ "rate_control": 7, "bitrate": "viel" }""") }));
        Assert.Equal("LOSSLESS", RecordingPresets.Describe(new RecordingEncoder { Settings = Json("""{ "rate_control": "lossless" }""") }));
        Assert.Equal("CQP 20", RecordingPresets.Describe(new RecordingEncoder { Settings = Json("""{ "rate_control": "cqp", "cqp": 20.0 }""") }));
    }

    [Theory]
    [InlineData("nvenc_hevc", "obs_nvenc_hevc_tex", "CQP", "cqp", "main")]
    [InlineData("nvenc_av1", "obs_nvenc_av1_tex", "CQP", "cqp", "main")]
    [InlineData("amd", "h264_texture_amf", "CQP", "cqp", "high")]
    [InlineData("amd_hevc", "h265_texture_amf", "CQP", "cqp", "high")]
    [InlineData("qsv", "obs_qsv11_v2", "ICQ", "icq_quality", "high")]
    [InlineData("qsv_av1", "obs_qsv11_av1", "CQP", "cqp", "high")]
    [InlineData("x264", "obs_x264", "CRF", "crf", "high")]
    public void SimpleMode_EveryEncoder(string name, string id, string rate, string level, string profile)
    {
        var encoder = Import($"[SimpleOutput]\nRecQuality=HQ\nRecEncoder={name}\nStreamEncoder=x264\n[Video]\nOutputCX=2560\nOutputCY=1440").Config.Encoder;

        Assert.Equal(id, encoder.Id);
        Assert.Equal((rate, 16, profile), ((string?)encoder.Settings["rate_control"], (int)encoder.Settings[level]!, (string?)encoder.Settings["profile"]));
    }

    /// <summary>
    /// SimpleOutput::CalcCRF in OBS 30, 31 und 32: <c>#define CROSS_DIST_CUTOFF 2000.0</c>, also wird schon unter 1080p nachgebessert.
    /// 1280×720: Diagonale 1468,6, das sind 73 % von 2000 → 2 besser.
    /// </summary>
    [Theory]
    [InlineData("HQ", "nvenc", 1920, 1080, 16)]
    [InlineData("HQ", "nvenc", 1600, 900, 16)]
    [InlineData("HQ", "nvenc", 1280, 720, 14)]
    [InlineData("Small", "nvenc", 1280, 720, 21)]
    [InlineData("HQ", "nvenc", 640, 360, 10)]
    [InlineData("Small", "x264_lowcpu", 1920, 1080, 21)]
    [InlineData("Small", "x264_lowcpu", 1280, 720, 19)]
    public void SimpleMode_QualityForSmallPictures_LikeObs(string quality, string encoder, int width, int height, int expected)
    {
        var settings = Import($"[SimpleOutput]\nRecQuality={quality}\nRecEncoder={encoder}\n[Video]\nOutputCX={width}\nOutputCY={height}").Config.Encoder.Settings;

        Assert.Equal(expected, (int)(settings["cqp"] ?? settings["crf"])!);
    }

    [Theory]
    [InlineData("obs_nvenc_hevc_tex", "main")]
    [InlineData("obs_nvenc_av1_tex", "main")]
    [InlineData("h265_texture_amf", "main")]
    [InlineData("av1_texture_amf", "main")]
    [InlineData("obs_qsv11_hevc", "main")]
    [InlineData("h264_texture_amf", "high")]
    [InlineData("obs_x264", "high")]
    public void Presets_ProfileFitsTheEncoder_AndStaysRecognised(string id, string profile)
    {
        foreach (var preset in ObsSetupPlan.Presets)
        {
            var encoder = RecordingPresets.Encoder(preset.Quality, id);
            Assert.Equal(profile, (string?)encoder.Settings["profile"]);
            Assert.Equal(preset.Quality, RecordingPresets.QualityOf(encoder));
        }

        Assert.Null(RecordingPresets.QualityOf(new RecordingEncoder { Id = id }));
    }

    // ---------- Spuren ----------

    [Theory]
    [InlineData(1, 0b111111, 0b1)]
    [InlineData(63, 0b111111, 0b111111)]
    [InlineData(255, 255, 0b111111)]     // OBS kennt nur sechs, mehr Bits stören nicht
    [InlineData(0b100010, 0b100000, 0b10)]
    [InlineData(0b100010, 0b011101, 0)]  // liegt in OBS nur auf Spuren, die nicht aufgenommen werden
    [InlineData(0, 0b1, 0b1)]
    [InlineData(64, 0b1, 0b1)]
    public void Tracks_EveryMaskKeepsItsSources(int recorded, int mixers, int expected)
    {
        var config = Import(Advanced + $"RecTracks={recorded}", $$"""{ "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro", "mixers": {{mixers}} } }""").Config;

        Assert.Equal(expected, config.Sources.Single().Mixers);
        Assert.Equal(Math.Max(1, int.PopCount(recorded & 63)), config.Audio.Tracks.Count);
    }

    [Fact]
    public void Tracks_WithUmlauts_AndOwnBitrates()
    {
        var tracks = Import(Advanced + "RecTracks=50\nTrack2Name=Größe = laut\nTrack5Name=Müßig & Söhne\nTrack5Bitrate=320\nTrack6Bitrate=kaputt").Config.Audio.Tracks;

        Assert.Equal(["Größe = laut", "Müßig & Söhne", "Spur 6"], tracks.Select(t => t.Name));
        Assert.Equal([160, 320, 160], tracks.Select(t => t.Bitrate));
    }

    [Fact]
    public void SimpleMode_KeepsTracksAndBitrate_WithOwnRecordingQuality()
    {
        var config = Import("[SimpleOutput]\nRecQuality=Small\nRecEncoder=amd\nRecTracks=13\nABitrate=256\nFilePath=D:/Aufnahmen/Größe\nRecFormat2=mkv\nRecRBTime=2\nRecAudioEncoder=opus\n[AdvOut]\nTrack3Name=Mikro\nRecTracks=1",
            """{ "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro", "mixers": 4 } }""").Config;

        Assert.Equal(["Alles", "Mikro", "Spur 4"], config.Audio.Tracks.Select(t => t.Name));
        Assert.All(config.Audio.Tracks, t => Assert.Equal(192, t.Bitrate)); // ABitrate gilt in OBS nur für „Wie Stream“
        Assert.Equal(0b010, config.Sources.Single().Mixers);
        Assert.Equal((@"D:\Aufnahmen\Größe", "mkv", 5, "ffmpeg_opus"), (config.Clip.Folder, config.Clip.Extension, config.Clip.Seconds, config.Audio.Encoder));
    }

    /// <summary>„Benutzerdefinierte Ausgabe (FFmpeg)“ hat in OBS ihre eigenen Haken für die Spuren (AdvancedOutput::SetupFFmpeg liest FFAudioMixes).</summary>
    [Fact]
    public void CustomFfmpegOutput_LosesNoTrack()
    {
        var import = Import("[Output]\nMode=Advanced\n[AdvOut]\nRecType=FFmpeg\nFFAudioMixes=7\nEncoder=obs_x264\nTrack2Name=Spiel\nTrack3Name=Mikro", stream: """{ "bitrate": 6000 }""");

        Assert.Contains(import.Notes, n => n.Contains("FFmpeg"));
        Assert.Equal("obs_x264", import.Config.Encoder.Id);
        Assert.Equal(["Alles", "Spiel", "Mikro"], import.Config.Audio.Tracks.Select(t => t.Name));
    }

    // ---------- Tonquellen ----------

    [Fact]
    public void GlobalDevices_AllSix_InTheOrderOfTheMixer()
    {
        var config = Import(Advanced + "RecTracks=63", """
            {
              "AuxAudioDevice4": { "id": "wasapi_input_capture", "name": "Mikro 4", "mixers": 32 },
              "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro/AUX", "mixers": 4 },
              "AuxAudioDevice2": { "id": "wasapi_input_capture", "name": "Mikro/AUX 2", "mixers": 8, "muted": true },
              "AuxAudioDevice3": { "id": "wasapi_input_capture", "name": "Gitarre (Zuhörplatz)", "mixers": 16 },
              "DesktopAudioDevice2": { "id": "wasapi_output_capture", "name": "Kopfhörer", "mixers": 2, "settings": { "device_id": "{0.0.0.00000000}.{ü}" } },
              "DesktopAudioDevice1": { "id": "wasapi_output_capture", "name": "Desktop-Audio", "mixers": 1, "settings": { "device_id": "default" } }
            }
            """).Config;

        Assert.Equal(["Desktop-Audio", "Kopfhörer", "Mikro/AUX", "Mikro/AUX 2", "Gitarre (Zuhörplatz)", "Mikro 4"], config.Sources.Select(s => s.Name));
        Assert.Equal([1, 2, 4, 8, 16, 32], config.Sources.Select(s => s.Mixers));
        Assert.Equal("{0.0.0.00000000}.{ü}", (string?)config.Sources[1].Settings["device_id"]);
        Assert.Equal([false, false, false, true, false, false], config.Sources.Select(s => s.Muted));
        Assert.Equal(6, config.Sources.Select(s => s.Key).Distinct().Count());
    }

    [Fact]
    public void DesktopAudio_CountsAsGameSound()
    {
        var game = """{ "id": "game_capture", "name": "Spiel", "settings": { "capture_mode": "any_fullscreen" } }""";
        var desktop = """{ "id": "wasapi_output_capture", "name": "PC", "settings": {} }""";

        Assert.Contains(Import("", Scene(game)).Notes, n => n.Contains("Ton des Spiels"));
        Assert.DoesNotContain(Import("", Scene(game, desktop)).Notes, n => n.Contains("Ton des Spiels"));
    }

    [Theory]
    [InlineData(0.35481339693069458)]
    [InlineData(1.0)]
    [InlineData(0.0)]
    [InlineData(19.952623367309570)] // +26 dB, mehr geht auch in OBS nicht
    [InlineData(1e-05)]
    public void Volume_StaysExactlyTheSame_AlsoAfterSaving(double volume)
    {
        var source = new JsonObject { ["id"] = "wasapi_input_capture", ["name"] = "Mikro", ["volume"] = volume, ["balance"] = 0.12345678806304932, ["sync"] = -50_000_000L };
        var config = Import("", new JsonObject { ["AuxAudioDevice1"] = source }.ToJsonString()).Config.Copy();

        Assert.Equal((volume, 0.12345678806304932, -50), (config.Sources.Single().Volume, config.Sources.Single().Balance, config.Sources.Single().Sync));
    }

    [Fact]
    public void Filters_KeepOrderValuesAndState_AlsoAfterSaving()
    {
        const string filters = """
            [
              { "id": "vst_filter", "versioned_id": "vst_filter", "name": "Größe", "enabled": true, "settings": { "plugin_path": "C:\\Töne\\äöü.dll", "chunk_data": "AAECAwQ=+/", "open_when_active_vst_settings": false } },
              { "id": "noise_gate_filter", "name": "Tor", "enabled": false, "settings": { "open_threshold": -26.5, "close_threshold": -32.000001, "attack_time": 25 } },
              { "id": "compressor_filter", "name": "Ducking", "settings": { "sidechain_source": "Mikro/AUX", "ratio": 32.0 } },
              { "id": "limiter_filter", "name": "Tor", "settings": {} },
              { "id": "basic_eq_filter", "name": "EQ" },
              { "id": "gain_filter", "name": "Lauter", "settings": { "db": 30.0, "neu": [1, { "a": null }] } }
            ]
            """;
        var source = Import("", $$"""{ "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro", "filters": {{filters}} } }""").Config.Copy().Sources.Single();
        var wanted = ((JsonArray)JsonNode.Parse(filters)!).OfType<JsonObject>().ToList();

        Assert.Equal(wanted.Select(f => (string)f["name"]!), source.Filters.Select(f => f.Name));
        Assert.Equal(wanted.Select(f => (string)f["id"]!), source.Filters.Select(f => f.Id));
        Assert.Equal([true, false, true, true, true, true], source.Filters.Select(f => f.Enabled));
        foreach (var (want, got) in wanted.Zip(source.Filters))
        {
            Assert.True(JsonNode.DeepEquals(want["settings"] ?? new JsonObject(), got.Settings), got.Name + ": " + got.Settings.ToJsonString());
        }
    }

    [Fact]
    public void GameSource_KeepsItsStrip()
    {
        var config = Import(Advanced + "RecTracks=3", Scene("""
            { "id": "game_capture", "name": "Spielaufnahme", "mixers": 2, "volume": 0.25, "muted": true, "sync": 20000000, "settings": { "capture_audio": true, "window": "x:y:z.exe" },
              "filters": [ { "id": "limiter_filter", "name": "Limiter", "settings": { "threshold": -3.0 } } ] }
            """)).Config;

        var game = config.Sources.Single();
        Assert.Equal((RecordingSourceKind.Game, 0b10, 0.25, true, 20), (game.ObsId, game.Mixers, game.Volume, game.Muted, game.Sync));
        Assert.Equal("Limiter", game.Filters.Single().Name);
        Assert.Empty(game.Settings); // welches Fenster, sucht Clippy selbst
    }

    /// <summary>Viele haben je Spiel eine eigene Spielaufnahme, und nur bei manchen ist „Audio erfassen“ an.</summary>
    [Fact]
    public void SecondGameCapture_WithTheSound_DoesNotLoseIt()
    {
        var config = Import(Advanced + "RecTracks=3", Scene(
            """{ "id": "game_capture", "name": "Mit Ton", "mixers": 2, "volume": 0.5, "settings": { "capture_audio": true } }""",
            """{ "id": "game_capture", "name": "Ohne Ton", "mixers": 3, "settings": { "capture_audio": false } }""")).Config;

        var game = Assert.Single(config.Sources, s => s.ObsId == RecordingSourceKind.Game);
        Assert.Equal((0b10, 0.5), (game.Mixers, game.Volume));
    }

    [Fact]
    public void SameNames_GetTheirOwn_ButTheNoteNamesTheOriginal()
    {
        var import = Import("", """
            { "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro", "monitoring_type": 1 },
              "AuxAudioDevice2": { "id": "wasapi_input_capture", "name": "MIKRO", "monitoring_type": 2 },
              "AuxAudioDevice3": { "id": "wasapi_input_capture", "push-to-talk": true } }
            """);

        Assert.Equal(["Mikro", "MIKRO 2", "Ton"], import.Config.Sources.Select(s => s.Name));
        Assert.Equal([true, false, false], import.Config.Sources.Select(s => s.Muted));
        Assert.Contains(import.Notes, n => n.StartsWith("„Mikro“ steht in OBS auf „Nur Monitoring“"));
        Assert.Contains(import.Notes, n => n.StartsWith("„Ton“: Die Sprechtaste"));
    }

    [Fact]
    public void SourceInTwoScenes_ComesOnce()
    {
        var import = Import("", """
            { "current_scene": "Vorschau", "current_program_scene": "Haupt", "sources": [
                { "id": "scene", "name": "Haupt", "settings": { "items": [ { "name": "Ton", "visible": true }, { "name": "Mikro", "visible": true }, { "name": "Weg", "visible": true }, { "name": "Mikro", "visible": true, "group_item_backup": true } ] } },
                { "id": "scene", "name": "Ton", "settings": { "items": [ { "name": "Mikro", "visible": true } ] } },
                { "id": "scene", "name": "Vorschau", "settings": { "items": [ { "name": "Falsch", "visible": true } ] } },
                { "id": "wasapi_input_capture", "name": "Mikro" }, { "id": "wasapi_input_capture", "name": "Falsch" } ] }
            """);

        Assert.Equal("Mikro", import.Config.Sources.Single().Name);
    }

    /// <summary>In der einen Szene ausgeblendet, über eine eingebettete aber zu hören: Dann ist sie dabei und darf nicht als fehlend gemeldet werden.</summary>
    [Fact]
    public void HiddenHere_ButAudibleThere_IsNotReportedAsMissing()
    {
        var import = Import("", """
            { "current_scene": "Haupt", "sources": [
                { "id": "scene", "name": "Haupt", "settings": { "items": [ { "name": "Ton", "visible": true }, { "name": "Mikro", "visible": false } ] } },
                { "id": "scene", "name": "Ton", "settings": { "items": [ { "name": "Mikro", "visible": true } ] } },
                { "id": "wasapi_input_capture", "name": "Mikro" } ] }
            """);

        Assert.Equal("Mikro", import.Config.Sources.Single().Name);
        Assert.DoesNotContain(import.Notes, n => n.Contains("ausgeblendet"));
    }

    // ---------- Bild, Taste, Ordner ----------

    [Fact]
    public void Picture_HdrAndOwnRecordingSize()
    {
        var video = Import(Advanced + "RecRescaleFilter=3\nRecRescaleRes=2560x1440\nRescaleFilter=3\nRescaleRes=1280x720\n[Video]\nBaseCX=3840\nBaseCY=2160\nOutputCX=1920\nOutputCY=1080\nFPSCommon=24 NTSC\nColorFormat=P010\nColorSpace=2100PQ\nColorRange=Full").Config.Video;

        Assert.Equal((3840, 2160, 2560, 1440), (video.BaseWidth, video.BaseHeight, video.OutputWidth, video.OutputHeight));
        Assert.Equal(("P010", "2100PQ", "Full"), (video.Format, video.Space, video.Range));
        Assert.Equal((24000, 1001), (video.FpsNum, video.FpsDen));
    }

    [Theory]
    [InlineData("RecRescaleFilter=0\nRecRescaleRes=1280x720")]
    [InlineData("RecRescaleFilter=3\nRecRescaleRes=")]
    [InlineData("RecRescaleFilter=3\nRecRescaleRes=0x0")]
    [InlineData("RecRescaleFilter=3\nRecRescaleRes=groß")]
    public void Rescale_OffOrBroken_KeepsTheOutput(string lines)
    {
        var video = Import(Advanced + lines + "\n[Video]\nOutputCX=1920\nOutputCY=1080\nFPSType=2\nFPSNum=60\nFPSDen=0").Config.Video;

        Assert.Equal((1920, 1080, 60.0), (video.OutputWidth, video.OutputHeight, video.Fps));
    }

    [Fact]
    public void Hotkey_AsObsItselfSavesIt()
    {
        var key = Import("""
            [Hotkeys]
            ReplayBuffer={"ReplayBuffer.Save":[{"shift":true,"alt":true,"command":true,"key":"OBS_KEY_MOUSE4"},{"key":"OBS_KEY_F1"}]}
            """).Config.Hotkeys.Clip!;

        Assert.Equal(("OBS_KEY_MOUSE4", false, true, true, true), (key.Key, key.Ctrl, key.Shift, key.Alt, key.Win));
    }

    /// <summary>
    /// Bis OBS 32 steht die Taste zum Speichern nur unter „ReplayBuffer“, den anderen Eintrag schreibt dort nur Clippys Assistent. Stellt man
    /// die Taste danach in OBS um, bleibt er liegen und darf nicht gewinnen. Ab OBS 33 ist es genau andersherum.
    /// </summary>
    [Fact]
    public void Hotkey_ChangedInObsLater_WinsOverTheOldEntry()
    {
        var key = Import("""
            [Hotkeys]
            OBSBasic.SaveReplayBuffer={"bindings":[{"key":"OBS_KEY_F9"}]}
            ReplayBuffer={"ReplayBuffer.Save":[{"key":"OBS_KEY_F7"}]}
            """).Config.Hotkeys.Clip!;

        Assert.Equal("OBS_KEY_F7", key.Key);
    }

    [Theory]
    [InlineData(33, "OBS_KEY_F9")]
    [InlineData(32, "OBS_KEY_F7")]
    [InlineData(0, "OBS_KEY_F7")]
    public void Hotkey_WhichEntryCounts_DependsOnTheVersion(int version, string expected)
    {
        using var dir = new TempDir();
        var root = ObsFolder(dir, "P", "S", Advanced + "[Hotkeys]\nOBSBasic.SaveReplayBuffer={\"bindings\":[{\"key\":\"OBS_KEY_F9\"}]}\nReplayBuffer={\"ReplayBuffer.Save\":[{\"key\":\"OBS_KEY_F7\"}]}", null, "{}");
        if (version > 0)
        {
            File.WriteAllText(Path.Combine(root, "global.ini"), $"[General]\nLastVersion={(version << 24) + 3}\n");
        }

        Assert.Equal(expected, ObsImport.Read(root, "P", "S")!.Config.Hotkeys.Clip!.Key);
    }

    /// <summary>Im einfachen Modus schreibt OBS den Encoder nicht auf, wenn man ihn nie umgestellt hat. Mit NVIDIA-Karte nimmt es dann diese.</summary>
    [Theory]
    [InlineData(true, "obs_nvenc_h264_tex")]
    [InlineData(false, "obs_x264")]
    public void SimpleMode_EncoderNeverChanged_LikeObs(bool nvidia, string expected)
    {
        using var dir = new TempDir();
        var root = ObsFolder(dir, "P", "S", "[Output]\nMode=Simple\n[SimpleOutput]\nRecQuality=HQ", null, "{}");
        Assert.Equal(expected, ObsImport.Read(root, "P", "S", nvidia)!.Config.Encoder.Id);
    }

    [Fact]
    public void HiddenGroup_ItsSoundIsMissedOut_AndSaid()
    {
        var import = Import("", """
            { "current_scene": "Haupt", "sources": [
                { "id": "scene", "name": "Haupt", "settings": { "items": [ { "name": "Gruppe", "visible": false }, { "name": "Spiel", "visible": false } ] } },
                { "id": "game_capture", "name": "Spiel", "settings": { "capture_audio": true } },
                { "id": "wasapi_input_capture", "name": "Gitarre" } ],
              "groups": [ { "id": "group", "name": "Gruppe", "settings": { "items": [ { "name": "Gitarre", "visible": true } ] } } ] }
            """);

        Assert.Empty(import.Config.Sources);
        Assert.Contains(import.Notes, n => n.Contains("„Gitarre“") && n.Contains("„Spiel“") && n.Contains("ausgeblendet"));
    }

    [Fact]
    public void KeepFrom_KeepsWhatObsDoesNotKnow()
    {
        var before = new RecordingConfig
        {
            NotGames = ["editor.exe"], AlwaysGames = ["spiel.exe"], UnknownFullscreen = false, PauseWhenObsRuns = false,
            Clip = { NameByGame = false, Seconds = 90 }, Hotkeys = { Pause = new RecordingHotkey { Key = "OBS_KEY_F10" } },
        };
        var config = Import(Advanced + "RecRBTime=30\n[Hotkeys]\nReplayBuffer={\"ReplayBuffer.Save\":[{\"key\":\"OBS_KEY_F7\"}]}").Config.KeepFrom(before);

        Assert.Equal(["editor.exe"], config.NotGames);
        Assert.Equal(["spiel.exe"], config.AlwaysGames);
        Assert.False(config.UnknownFullscreen || config.PauseWhenObsRuns || config.Clip.NameByGame);
        Assert.Equal(("OBS_KEY_F7", "OBS_KEY_F10", 30), (config.Hotkeys.Clip!.Key, config.Hotkeys.Pause!.Key, config.Clip.Seconds));
        Assert.Same(config, config.KeepFrom(null));
    }

    [Theory]
    [InlineData("an=1\ndesign=glas", false)]
    [InlineData("an=1\naufnahme=0", true)]
    [InlineData("aufnahme=1", true)]
    [InlineData("", false)]
    public void ToastFile_OfAnOldVersion_IsNoticed(string file, bool knows) => Assert.Equal(knows, ToastConfig.Parse(file).KnowsRecording);

    [Fact]
    public void UnnamedTracks_AreCountedAsInTheClip()
    {
        var import = Import(Advanced + "RecTracks=14\nTrack2Name=Spiel\nTrack4Name= ");

        Assert.Equal(["Spiel", "Spur 3", "Spur 4"], import.Config.Audio.Tracks.Select(t => t.Name));
        Assert.Equal([1, 2], import.UnnamedTracks);
    }

    [Theory]
    [InlineData("""ReplayBuffer={"ReplayBuffer.Save":[]}""")]
    [InlineData("""ReplayBuffer={}""")]
    [InlineData("""ReplayBuffer={ kaputt""")]
    [InlineData("""ReplayBuffer={"ReplayBuffer.Save":[{"key":""}]}""")]
    [InlineData("""ReplayBuffer=null""")]
    [InlineData("""ReplayBuffer=[1]""")]
    [InlineData("""ReplayBuffer="F9" """)]
    public void Hotkey_MissingOrBroken_IsNone(string line) => Assert.Null(Import("[Hotkeys]\n" + line).Config.Hotkeys.Clip);

    /// <summary>
    /// Wer den Ordner in OBS nie geändert hat, hat ihn auch nicht in der basic.ini: OBS nimmt dann den Videos-Ordner. Ohne Ordner fängt die
    /// Aufnahme nicht an („Es ist kein Clip-Ordner eingestellt“), also braucht es einen, oder wenigstens einen Hinweis.
    /// </summary>
    [Theory]
    [InlineData("[Output]\nMode=Simple")]
    [InlineData("[Output]\nMode=Advanced")]
    public void DefaultFolderOfObs_IsNotJustEmpty(string profile)
    {
        var import = Import(profile, Scene("""{ "id": "game_capture", "name": "Spiel", "settings": { "capture_audio": true } }"""));

        Assert.True(import.Config.Clip.Folder.Length > 0 || import.Notes.Any(n => n.Contains("Ordner", StringComparison.OrdinalIgnoreCase)),
            "Ordner leer und kein Hinweis: " + string.Join(" | ", import.Notes));
    }

    // ---------- Fehlende und kaputte Dateien ----------

    private static string ObsFolder(TempDir dir, string profile, string scenes, string? ini, string? record, string? sceneJson)
    {
        var folder = Directory.CreateDirectory(Path.Combine(dir.Path, "basic", "profiles", profile)).FullName;
        var list = Directory.CreateDirectory(Path.Combine(dir.Path, "basic", "scenes")).FullName;
        if (ini is not null)
        {
            File.WriteAllText(Path.Combine(folder, "basic.ini"), ini, new UTF8Encoding(true)); // OBS schreibt mit BOM
        }

        if (record is not null)
        {
            File.WriteAllText(Path.Combine(folder, "recordEncoder.json"), record);
        }

        if (sceneJson is not null)
        {
            File.WriteAllText(Path.Combine(list, scenes + ".json"), sceneJson);
        }

        return dir.Path;
    }

    [Fact]
    public void Files_WithUmlautsEverywhere()
    {
        using var dir = new TempDir();
        var root = ObsFolder(dir, "Für_Spaß", "Größe äöü", "[General]\r\nName=Für Spaß\r\n\r\n" + Advanced.Replace("\n", "\r\n") + "RecFilePath=D:\\\\Müll & Töne\\\\ß\r\n",
            """{ "rate_control": "CQP", "cqp": 23 }""", """{ "name": "Größe äöü", "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro für Jörg" } }""");

        var import = ObsImport.Read(root, "Für_Spaß", "Größe äöü")!;

        Assert.Equal(("Für Spaß", "Größe äöü"), (import.ProfileName, import.ScenesName));
        Assert.Equal(@"D:\Müll & Töne\ß", import.Config.Clip.Folder);
        Assert.Equal("Mikro für Jörg", import.Config.Sources.Single().Name);
        Assert.Equal(23, (int)import.Config.Encoder.Settings["cqp"]!);
        Assert.Equal(("Für Spaß", "Größe äöü"), (import.Config.FromObs!.Profile, import.Config.FromObs.Scenes));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ kaputt")]
    [InlineData("[]")]
    [InlineData("null")]
    public void Files_MissingOrBrokenJson_StillGiveTheRest(string? json)
    {
        using var dir = new TempDir();
        var import = ObsImport.Read(ObsFolder(dir, "P", "S", Advanced + "RecTracks=7\nRecFilePath=D:/Clips", json, json), "P", "S")!;

        Assert.Equal(("obs_nvenc_h264_tex", 0), (import.Config.Encoder.Id, import.Config.Encoder.Settings.Count));
        Assert.Equal(3, import.Config.Audio.Tracks.Count);
        Assert.Equal(@"D:\Clips", import.Config.Clip.Folder);
        Assert.Contains(import.Notes, n => n.Contains("Szenensammlung ließ sich nicht lesen"));
        Assert.Equal(("P", "S"), (import.ProfileName, import.ScenesName));
        Assert.NotEmpty(RecordingSummary.Of(import, []));
    }

    [Fact]
    public void Files_FolderWithoutProfile_IsNull()
    {
        using var dir = new TempDir();
        Assert.Null(ObsImport.Read(ObsFolder(dir, "P", "S", null, "{}", "{}"), "P", "S"));
        Assert.Null(ObsImport.Read(Path.Combine(dir.Path, "gibt es nicht"), "P", "S"));
    }

    /// <summary>Einzelne Einträge mit falscher Art (von Hand geändert, Zusatz-Programme): Der Rest kommt trotzdem mit.</summary>
    [Theory]
    [InlineData("\"modules\": []")]
    [InlineData("\"modules\": { \"scripts-tool\": [ 5, {}, { \"path\": 3 } ] }")]
    [InlineData("\"sources\": {}, \"groups\": 3, \"current_scene\": 7")]
    [InlineData("\"current_scene\": \"A\", \"sources\": [ 1, null, {}, { \"id\": \"scene\", \"name\": \"A\", \"settings\": [] } ]")]
    [InlineData("\"current_scene\": \"A\", \"sources\": [ { \"id\": \"scene\", \"name\": \"A\", \"settings\": { \"items\": [ null, 3, {}, { \"name\": \"fehlt\" }, { \"name\": \"G\" } ] } }, { \"id\": \"game_capture\", \"name\": \"G\", \"settings\": \"x\" } ]")]
    public void Scenes_WithWrongKinds_StillGiveTheMicrophone(string part)
    {
        var import = Import("", $$"""{ "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro", "volume": "laut", "mixers": null, "filters": [ 1, {} ], "settings": 4 }, {{part}} }""");

        var mic = Assert.Single(import.Config.Sources, s => s.Name == "Mikro");
        Assert.Equal((1.0, 1), (mic.Volume, mic.Mixers));
        Assert.Null(import.ClipSound);
    }

    [Fact]
    public void Profile_WithNonsense_FallsBackToDefaults()
    {
        var config = Import("[Output]\nMode=\n[Audio]\nSampleRate=viel\n[Video]\nBaseCX=\nFPSType=9\nFPSCommon=abc\n[SimpleOutput]\nRecRBTime=-3\nRecTracks=x\nRecFormat2=flv\n[General]\nName=").Config;

        Assert.Equal((48000, "Stereo", 30.0, 5, "mp4"), (config.Audio.SampleRate, config.Audio.Speakers, config.Video.Fps, config.Clip.Seconds, config.Clip.Extension));
        Assert.Equal("Ordner", config.FromObs!.Profile);
        Assert.Single(config.Audio.Tracks);
    }

    [Theory]
    [InlineData("""{ "path": "C:\\Kev\\obs\\clip-ton.lua" }""", @"C:\Kev\obs\toene\0 Clippy.wav", 100)]
    [InlineData("""{ "path": "D:/Söhne/Clip-Ton.LUA", "settings": { "volume": 250, "sound": "" } }""", @"D:\Söhne\toene\0 Clippy.wav", 100)]
    [InlineData("""{ "path": "D:/clip-ton.lua", "settings": { "volume": 0, "sound": "E:/a/b.wav" } }""", @"E:\a\b.wav", 0)]
    public void ClipSound_OfTheScript(string script, string path, int volume)
    {
        var import = Import("", $$"""{ "modules": { "scripts-tool": [ { "path": "C:/anderes.lua" }, {{script}} ] } }""");
        Assert.Equal((path, volume), (import.ClipSound, import.ClipSoundVolume));
    }

    // ---------- Speichern und Laden ----------

    [Fact]
    public void Config_EverythingSurvivesSaving()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "Jörgs Größe", RecordingConfig.FileName);
        var config = Import(Advanced + "RecTracks=5\nTrack3Name=Stimme \"laut\" <&>\nRecFilePath=\\\\\\\\nas\\\\Töne", """
            { "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Mikro 🎤", "volume": 0.70794576406478882, "flags": 2, "balance": 0.25, "sync": 123000000,
                "filters": [ { "id": "vst_filter", "name": "ß", "enabled": false, "settings": { "chunk_data": "a+/=" } } ] } }
            """, record: """{ "cqp": 21, "rate_control": "CQP", "groß": 9007199254740993, "winzig": 1e-7 }""").Config;
        config.Hotkeys.Clip = new RecordingHotkey { Key = "OBS_KEY_OEM_1", Label = "Ü", Win = true, Alt = true };
        config.Hotkeys.Pause = new RecordingHotkey { Key = "OBS_KEY_F10", Ctrl = true, Shift = true };
        (config.NotGames, config.AlwaysGames, config.UnknownFullscreen, config.PauseWhenObsRuns) = (["blender.exe"], ["Übung.exe"], false, false);
        config.Clip.NameByGame = false;
        (config.Video.Source, config.Video.MonitorId) = (RecordingPicture.Monitor, @"\\?\DISPLAY#ABC#{x}");
        config.Video.MonitorSettings["method"] = 2;
        config.Save(path);
        config.Save(path); // zweites Mal über die vorhandene Datei

        var again = RecordingConfig.Load(path)!;
        Assert.Equal(config.Serialize(), again.Serialize());
        Assert.Equal(@"\\nas\Töne", again.Clip.Folder);
        Assert.Equal("Stimme \"laut\" <&>", again.Audio.Tracks[1].Name);
        var mic = again.Sources.Single();
        Assert.Equal(("Mikro 🎤", 0.70794576406478882, true, 0.25, 123, 0b11), (mic.Name, mic.Volume, mic.Mono, mic.Balance, mic.Sync, mic.Mixers));
        Assert.Equal((false, "a+/="), (mic.Filters[0].Enabled, (string?)mic.Filters[0].Settings["chunk_data"]));
        Assert.Equal("9007199254740993", again.Encoder.Settings["groß"]!.ToJsonString());
        Assert.Equal(("Ü", true, true), (again.Hotkeys.Clip!.Label, again.Hotkeys.Clip.Win, again.Hotkeys.Clip.Alt));
        Assert.Equal(("OBS_KEY_F10", true, true), (again.Hotkeys.Pause!.Key, again.Hotkeys.Pause.Ctrl, again.Hotkeys.Pause.Shift));
        Assert.Equal((false, false, false), (again.UnknownFullscreen, again.PauseWhenObsRuns, again.Clip.NameByGame));
        Assert.Equal("Übung.exe", again.AlwaysGames.Single());
        Assert.Equal(["Jörgs Größe"], Directory.GetDirectories(dir.Path).Select(Path.GetFileName));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void Config_OldOrNewerFile_LoadsWithDefaults()
    {
        var config = RecordingConfig.Parse("""{ "ausDerZukunft": { "a": 1 }, "clip": { "seconds": 30, "neu": true }, "sources": [ { "key": "q1", "settings": { "x": 1 }, "neu": [] } ] }""")!;

        Assert.Equal((30, "mp4", true), (config.Clip.Seconds, config.Clip.Extension, config.Clip.NameByGame));
        Assert.Equal((1.0, 1, 0.5), (config.Sources[0].Volume, config.Sources[0].Mixers, config.Sources[0].Balance));
        Assert.Equal((true, true, 60.0), (config.PauseWhenObsRuns, config.UnknownFullscreen, config.Video.Fps));
        Assert.Null(config.FromObs);
        Assert.Equal(1, (int)config.Copy().Sources[0].Settings["x"]!);
        Assert.NotNull(RecordingConfig.Parse("{}")!.Encoder.Settings);
    }

    /// <summary>
    /// Die Aufnahme liest dieselbe Datei und nimmt bei <c>null</c> den Standard (Settings.Part/Items). Clippy darf daran auch nicht hängen bleiben,
    /// <see cref="RecordingConfig.Load"/> verspricht: lesbar oder null.
    /// </summary>
    [Theory]
    [InlineData("sources")]
    [InlineData("video")]
    [InlineData("encoder")]
    [InlineData("audio")]
    [InlineData("clip")]
    [InlineData("hotkeys")]
    public void Config_NullParts_AreDefaults(string part)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(path, $$"""{ "{{part}}": null }""");

        if (RecordingConfig.Load(path) is { } config)
        {
            Assert.All(new object?[] { config.Sources, config.Video, config.Encoder, config.Audio, config.Clip, config.Hotkeys }, Assert.NotNull);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "clip": { "seconds": "lang" } }""")]
    public void Config_NotReadable_IsNull(string text)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "a.json");
        File.WriteAllText(path, text);
        Assert.Null(RecordingConfig.Load(path));
    }

    [Fact]
    public void RemoveTrack_AtBothEnds()
    {
        RecordingConfig New() => new() { Audio = { Tracks = [new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }] }, Sources = [new() { Mixers = 0b111 }, new() { Mixers = 0b001 }, new() { Mixers = 0b100 }] };

        var config = New();
        config.RemoveTrack(0);
        Assert.Equal([0b11, 0, 0b10], config.Sources.Select(s => s.Mixers));

        config = New();
        config.RemoveTrack(2);
        Assert.Equal([0b11, 0b1, 0], config.Sources.Select(s => s.Mixers));

        config = New();
        config.RemoveTrack(-1);
        config.RemoveTrack(3);
        Assert.Equal(["A", "B", "C"], config.Audio.Tracks.Select(t => t.Name));
        config.RemoveTrack(0);
        config.RemoveTrack(0);
        config.RemoveTrack(0); // die letzte bleibt
        Assert.Equal("C", config.Audio.Tracks.Single().Name);
        Assert.Equal([1, 0, 1], config.Sources.Select(s => s.Mixers));
    }

    [Fact]
    public void KeysAndNames_StayFree_AfterDeleting()
    {
        var config = new RecordingConfig();
        for (var i = 0; i < 3; i++)
        {
            config.Sources.Add(new RecordingSource { Key = config.NewKey(), Name = config.FreeName("Mikro") });
        }

        Assert.Equal(["Mikro", "Mikro 2", "Mikro 3"], config.Sources.Select(s => s.Name));
        config.Sources.RemoveAt(0);
        config.Sources.Add(new RecordingSource { Key = config.NewKey(), Name = config.FreeName("mikro") });
        Assert.Equal("mikro", config.Sources[^1].Name);
        Assert.Equal(3, config.Sources.Select(s => s.Key).Distinct().Count());
    }

    [Theory]
    [InlineData("#3A:K:a.exe", ":", "a.exe")]
    [InlineData("#223A:K:a.exe", "#3A", "a.exe")] // steht wirklich „#3A“ im Titel, bleibt es das
    [InlineData("::Jörgs Spiel.exe", "", "Jörgs Spiel.exe")]
    [InlineData(null, "", "")]
    public void Window_LikeObs(string? text, string title, string exe)
    {
        var window = ObsWindow.Parse(text);
        Assert.Equal((title, exe), (window.Title, window.Exe));
        Assert.Equal(window, ObsWindow.Parse(window.ToString()));
    }

    [Fact]
    public void Fresh_WithoutMediaApps_HasFourTracks()
    {
        var config = RecordingPresets.Fresh("", "", []);
        Assert.Equal(["Alles", "Spiel", "Mikro", "Discord"], config.Audio.Tracks.Select(t => t.Name));
        Assert.Equal([0b11, 0b101, 0b1001], config.Sources.Select(s => s.Mixers));
        Assert.Equal("Discord.exe", config.Sources[2].Program);
        Assert.Equal("", config.Sources[1].Program);
        Assert.All(config.Audio.Tracks.Select((_, i) => i), i => Assert.Contains(config.Sources, s => s.IsOn(i))); // keine Spur ohne Quelle
    }

    [Fact]
    public void Summary_OddValues()
    {
        var import = Import("[Video]\nOutputCX=1920\nOutputCY=1080\nFPSCommon=59.94", """
            { "AuxAudioDevice1": { "id": "wasapi_input_capture", "name": "Leise", "volume": 0.0001 }, "AuxAudioDevice2": { "id": "wasapi_input_capture", "name": "Laut", "volume": 3.9810717 },
              "modules": { "scripts-tool": [ { "path": "C:/o/clip-ton.lua", "settings": { "volume": 40, "sound": "C:/Töne/Pling 1.2.wav" } } ] } }
            """);
        var lines = RecordingSummary.Of(import, []).ToDictionary(l => l.Label, l => l.Value);

        Assert.Equal("1920×1080, 59,94 FPS, nur das Spiel", lines["Bild"]);
        Assert.Equal("−∞ dB, Spur 1", lines["Leise"]);
        Assert.Equal("12,0 dB, Spur 1", lines["Laut"]);
        Assert.Equal("Pling 1.2, 40 %", lines["Clip-Ton"]);
        Assert.Equal("keine eingestellt", lines["Clip-Taste"]);
        import.Config.Video.Source = RecordingPicture.Monitor;
        Assert.DoesNotContain(RecordingSummary.Of(import, [("anderer", "Links")]), l => l.Label == "Monitor");
    }

    // ---------- Stand der Aufnahme ----------

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    [Theory]
    [InlineData("idle", "", "1", "Wartet auf ein Spiel", false)]
    [InlineData("idle", "Jörgs Spiel", "1", "Jörgs Spiel startet gerade …", false)]
    [InlineData("idle", "Valorant", "0", "Kein Bild von Valorant", false)]
    [InlineData("capturing", "", "1", "Nimmt auf: Bildschirm", true)]
    [InlineData("ending", "X", "1", "Spiel ist zu", true)]
    [InlineData("paused", "", "1", "Pausiert", false)]
    [InlineData("obs", "", "1", "Pausiert, OBS läuft", false)]
    [InlineData("failed", "", "1", "Aufnahme geht gerade nicht", false)]
    public void Status_EveryState(string state, string game, string picture, string headline, bool canSave)
    {
        var status = RecordingStatus.Parse($"recorder={state}\r\ngame={game}\r\npicture={picture}\r\ntime=1800000000\r\n", Now);
        Assert.Equal((headline, canSave, true), (status.Headline, status.CanSave, status.IsRunning));
    }

    [Fact]
    public void Status_LimitsAndNonsense()
    {
        RecordingStatus At(string more, long time) => RecordingStatus.Parse($"recorder=capturing\ntime={time}\n{more}", Now);

        Assert.True(At("", 1_800_000_000 - GameAudioStatus.StaleSeconds).IsRunning);
        Assert.False(At("", 1_800_000_000 - GameAudioStatus.StaleSeconds - 1).IsRunning);
        Assert.True(At("", 1_800_000_030).IsRunning); // Uhr zurückgestellt
        Assert.Equal(1, At("since=1700000000\nlength=60", 1_800_000_000).Fill(Now));
        Assert.Equal(0, At("since=1800000050\nlength=60", 1_800_000_000).Fill(Now));
        Assert.Equal(0, At("since=1799999990\nlength=0", 1_800_000_000).Fill(Now));
        Assert.Null(At("since=99999999999999999", 1_800_000_000).Since);
        Assert.Null(At("cliptime=gestern", 1_800_000_000).LastClipAt);
        var saved = At("clip=C:\\Töne = laut\\Ä.mp4\ncliptime=1799999999\nsaving=1\ncliperror=Kein Platz", 1_800_000_000);
        Assert.Equal((@"C:\Töne = laut\Ä.mp4", "Kein Platz", false), (saved.LastClip, saved.LastClipError, saved.CanSave));
        Assert.False(RecordingStatus.Parse(null, Now).IsRunning);
    }

    [Fact]
    public void Status_ReadsWhileTheRecorderWrites()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, RecordingStatus.FileName);
        Assert.False(RecordingStatus.Read(path, Now).IsRunning);
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        writer.Write("recorder=paused\ntime=1800000000"u8);
        writer.Flush();
        Assert.Equal("Pausiert", RecordingStatus.Read(path, Now).Headline);
    }

    // ---------- Leitung ----------

    /// <summary>Eine unsinnige Zeile darf die Leitung nicht für immer lahmlegen, sonst fehlen bis zum Neustart Pegel und Antworten.</summary>
    [Theory]
    [InlineData("kaputt {")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"n":"eins"}""")]
    [InlineData("""{"n":999,"ok":true}""")]
    [InlineData("""{"levels":{"q1":[1,2]}}""")]
    [InlineData("""{"levels":{"q1":[null,-4,-10,-11]}}""")]
    [InlineData("""{"levels":{"q1":["-inf",-4,-10,-11]}}""")]
    public async Task Link_SurvivesNonsense(string line)
    {
        var name = "clippy-test-" + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var link = new RecorderLink(name);
        link.Levels += _ => { }; // ohne Zuhörer rechnet die Leitung die Pegel gar nicht erst aus
        link.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
        for (var i = 0; !link.IsConnected && i < 200; i++)
        {
            await Task.Delay(10);
        }

        await server.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
        await Task.Delay(100);
        Assert.True(link.IsConnected, "Leitung ist nach der Zeile tot: " + line);
        var asking = link.AskAsync("state", new JsonObject { ["name"] = "Größe\nzwei Zeilen" });
        var request = Json((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))!);
        Assert.Equal("Größe\nzwei Zeilen", (string?)request["name"]);
        await server.WriteAsync(Encoding.UTF8.GetBytes($"{{\"n\":{(int)request["n"]!},\"ok\":true,\"data\":\"da\"}}\n"));
        Assert.Equal("da", (string?)(await asking.WaitAsync(TimeSpan.FromSeconds(12)))?["data"]);
        await link.DisposeAsync();
    }

    [Fact]
    public async Task Link_AnswersInOtherOrder_AndRefusedCommand()
    {
        var name = "clippy-test-" + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var link = new RecorderLink(name);
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        link.Connected += on => { if (on) connected.TrySetResult(); };
        link.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await connected.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);

        // Zwei Fragen gleichzeitig mit denselben Werten, Antworten in verkehrter Reihenfolge
        var values = new JsonObject { ["id"] = "x" };
        var first = link.AskAsync("page", values);
        var second = link.AskAsync("page", values);
        var numbers = new[] { (int)Json((await reader.ReadLineAsync())!)["n"]!, (int)Json((await reader.ReadLineAsync())!)["n"]! }.Order().ToArray();
        await server.WriteAsync(Encoding.UTF8.GetBytes($"{{\"n\":{numbers[1]},\"ok\":true,\"data\":2}}\n{{\"n\":{numbers[0]},\"ok\":false,\"error\":\"geht nicht\"}}\n"));

        Assert.Null(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, (int)(await second.WaitAsync(TimeSpan.FromSeconds(5)))!["data"]!);
        Assert.Equal("""{"id":"x"}""", values.ToJsonString()); // die übergebenen Werte bleiben unberührt
    }

    // ---------- Mini-Programm ----------

    [Theory]
    [InlineData("cliptonlaut=-5", 0)]
    [InlineData("cliptonlaut=500", 100)]
    [InlineData("cliptonlaut=NaN", 100)]
    [InlineData("cliptonlaut=laut", 100)]
    [InlineData("cliptonlaut=12.5", 12.5)]
    [InlineData("an=1", 100)]
    public void Toast_ClipSoundVolume_StaysInRange(string text, double expected)
    {
        var config = ToastConfig.Parse(text);
        Assert.Equal((expected, "", false), (config.ClipSoundVolume, config.ClipSound, config.Recording)); // alte Dateien ohne die Einträge: aus
    }

    [Fact]
    public void Toast_SoundPath_NeverBreaksTheFile()
    {
        var config = ToastConfig.Parse(new ToastConfig { ClipSound = "C:\\Töne = laut\\a.wav\naufnahme=1" }.Serialize());
        Assert.False(config.Recording);
        Assert.StartsWith(@"C:\Töne = laut\a.wav", config.ClipSound);
    }

    [Fact]
    public void Signal_TextWithLines_ComesBackInOne()
    {
        var signal = ToastSignal.Parse(Encoding.UTF8.GetString(new ToastSignal(ToastSignal.Problem, Game: "Jörgs Spiel  ", Text: "Kein Platz\r\nevent=clip\nsource=clippy").ToBytes()))!;
        Assert.Equal((ToastSignal.Problem, "Jörgs Spiel  ", false), (signal.Event, signal.Game, signal.FromRecorder));
        Assert.Contains("Kein Platz", signal.Text);
        Assert.Contains("event=clip", signal.Text);

        Assert.DoesNotContain("text=", Encoding.UTF8.GetString(new ToastSignal(ToastSignal.Clip).ToBytes())); // ältere Mini-Programme sehen dasselbe wie immer
        Assert.False(ToastSignal.Parse("event=clip\nsource=obs")!.FromRecorder);
        Assert.Null(ToastSignal.Parse("event=gibtsnicht\nsource=clippy"));
    }

    private static byte[] Wav(int format, int bits, byte[] samples, int? subFormat = null, uint? size = null, byte[]? extra = null)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8);
        if (extra is not null)
        {
            w.Write("LIST"u8); w.Write(extra.Length); w.Write(extra);
            if (extra.Length % 2 == 1)
            {
                w.Write((byte)0);
            }
        }

        w.Write("fmt "u8); w.Write(subFormat is null ? 16 : 40);
        w.Write((short)(subFormat is null ? format : 0xFFFE)); w.Write((short)1); w.Write(48000); w.Write(48000 * bits / 8); w.Write((short)(bits / 8)); w.Write((short)bits);
        if (subFormat is { } sub)
        {
            w.Write((short)22); w.Write((short)bits); w.Write(4); w.Write((short)sub); w.Write(new byte[14]);
        }

        w.Write("data"u8); w.Write(size ?? (uint)samples.Length); w.Write(samples);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(1, 8, new byte[] { 0, 128, 228 }, new byte[] { 64, 128, 178 })]
    [InlineData(1, 24, new byte[] { 0, 0, 0x80, 0, 0, 0x40, 0xFE, 0xFF, 0xFF }, new byte[] { 0, 0, 0xC0, 0, 0, 0x20, 0xFF, 0xFF, 0xFF })]
    [InlineData(1, 32, new byte[] { 0, 0, 0, 0x80, 0, 0, 0, 0x40 }, new byte[] { 0, 0, 0, 0xC0, 0, 0, 0, 0x20 })]
    [InlineData(1, 16, new byte[] { 0, 0x80, 0xFF, 0x7F, 9 }, new byte[] { 0, 0xC0, 0xFF, 0x3F, 9 })] // halbes Sample am Ende bleibt liegen
    public void Sound_EveryFormat_HalfAsLoud(int format, int bits, byte[] samples, byte[] expected)
    {
        foreach (var wav in new[]
        {
            Wav(format, bits, samples),
            Wav(format, bits, samples, subFormat: format),
            Wav(format, bits, samples, extra: [1, 2, 3]),       // Titel davor, ungerade lang
            Wav(format, bits, samples, size: uint.MaxValue),    // Länge unbekannt, so schreibt es FFmpeg in eine Leitung
        })
        {
            var quiet = ToastSound.Scale(wav, 0.5)!;
            Assert.Equal(expected, quiet[^samples.Length..]);
            Assert.Equal(wav[..^samples.Length], quiet[..^samples.Length]);
        }
    }

    [Fact]
    public void Sound_SilentAndBroken()
    {
        var wav = Wav(1, 16, [1, 2, 3, 4]);
        Assert.Equal(wav, ToastSound.Scale(wav, 1));
        Assert.Equal(new byte[4], ToastSound.Scale(wav, 0)![^4..]);
        Assert.Equal(44, ToastSound.Scale(Wav(1, 16, []), 0.5)!.Length);
        Assert.Null(ToastSound.Scale(wav[..40], 0.5));
        Assert.Null(ToastSound.Scale(Wav(3, 64, new byte[8]), 0.5)); // 64-Bit-Kommazahlen spielt Windows notfalls laut ab
        var noFormat = Wav(1, 16, [1, 2, 3, 4]);
        noFormat[12] = (byte)'x';
        Assert.Null(ToastSound.Scale(noFormat, 0.5));
    }

    // ---------- Update ----------

    [Theory]
    [InlineData(@"C:\Clippy\")]
    [InlineData(@"D:\Jörgs Spiele & Größe (neu)\Clippy")]
    public void Update_ClosesTheRecorderOnlyWhereItExists(string app)
    {
        var folder = app.TrimEnd('\\');
        var lines = UpdateScript.Build(42, @"C:\Temp\neu\", app, "ClipManager.exe").Split("\r\n").ToList();
        var recorder = Assert.Single(lines, l => l.Contains("ClippyRekorder"));

        // Alte Versionen ohne Aufnahme: ohne „if exist“ käme eine Fehlermeldung von Windows
        Assert.StartsWith($"if exist \"{folder}\\rekorder\\ClippyRekorder.exe\" ", recorder);
        Assert.EndsWith(" --beenden", recorder);
        Assert.True(lines.IndexOf(":wait") < lines.IndexOf(recorder)); // erst ist Clippy zu, sonst startet es die Aufnahme wieder
        Assert.DoesNotContain("ClippyRekorder", UpdateScript.BuildSetup(42, @"C:\Temp\Clippy-Setup.exe"));
    }
}

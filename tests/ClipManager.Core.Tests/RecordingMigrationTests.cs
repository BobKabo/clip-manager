using ClipManager.Core.Obs;
using ClipManager.Core.Recording;

namespace ClipManager.Core.Tests;

/// <summary>Einstellungen der ersten eingebauten Aufnahme gehen beim Umstieg nicht verloren.</summary>
public class RecordingMigrationTests
{
    [Fact]
    public void Convert_KeepsEverythingThatWasSet()
    {
        var config = RecordingMigration.Convert("""
            { "Picture": "Monitor", "Bitrate": 19000, "Microphone": true, "MicrophoneDevice": "{mik}", "MicrophoneDb": 6.0,
              "ClipSeconds": 90, "ClipFolder": "D:\\Clips", "Hotkey": "F8", "NotGames": ["wallpaper64"],
              "VoiceApp": "Discord.exe", "MusicApp": "brave.exe", "BrowserApp": "zen.exe" }
            """)!;

        Assert.Equal(RecordingPicture.Monitor, config.Video.Source);
        Assert.Equal(RecordingPresets.Encoder(ObsQuality.High, "").Settings.ToJsonString(), config.Encoder.Settings.ToJsonString());
        Assert.Equal((90, @"D:\Clips"), (config.Clip.Seconds, config.Clip.Folder));
        Assert.Equal("OBS_KEY_F8", config.Hotkeys.Clip!.Key);
        Assert.Equal(["wallpaper64"], config.NotGames);
        Assert.Equal(["Alles", "Spiel", "Mikro", "Discord", "Musik", "Browser"], config.Audio.Tracks.Select(t => t.Name));

        var microphone = config.Sources.Single(s => s.ObsId == RecordingSourceKind.Microphone);
        Assert.Equal("{mik}", ObsValue.Text(microphone.Settings["device_id"]));
        Assert.Equal(6, microphone.Decibel, 0.01);
        Assert.Equal(["Discord.exe", "brave.exe", "zen.exe"], config.Sources.Where(s => s.Program.Length > 0).Select(s => s.Program));

        // Jede Quelle liegt auf „Alles“ und auf ihrer eigenen Spur, auch das Spiel beim ganzen Bildschirm
        foreach (var (source, i) in config.Sources.Select((s, i) => (s, i)))
        {
            Assert.Equal(1 | 1 << i + 1, source.Mixers);
        }
    }

    [Fact]
    public void Convert_EmptyFileGivesDefaults()
    {
        var config = RecordingMigration.Convert("{}")!;
        Assert.Equal(RecordingPicture.Game, config.Video.Source);
        Assert.Equal("OBS_KEY_F9", config.Hotkeys.Clip!.Key);
        Assert.Equal(["Alles", "Spiel", "Mikro"], config.Audio.Tracks.Select(t => t.Name));
        Assert.EndsWith("Clippy", config.Clip.Folder);
    }

    [Fact]
    public void Convert_WithoutMicrophoneHasNoMicrophoneTrack() =>
        Assert.Equal(["Alles", "Spiel"], RecordingMigration.Convert("""{ "Microphone": false }""")!.Audio.Tracks.Select(t => t.Name));

    [Theory]
    [InlineData("kaputt")]
    [InlineData("[]")]
    public void Convert_UnreadableIsNull(string json) => Assert.Null(RecordingMigration.Convert(json));

    [Fact]
    public void Load_MissingFileIsNull() => Assert.Null(RecordingMigration.Load(Path.Combine(Path.GetTempPath(), "gibt-es-nicht.json")));
}

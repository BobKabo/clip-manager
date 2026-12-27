using ClipManager.Core.Recording;

namespace ClipManager.Core.Tests;

/// <summary>Seite „Aufnahme“: ausführlicher Stand, Einstellungen ändern, Clip-Taste, Programme.</summary>
public class RecorderControlTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1000);

    private static RecorderStatus Status(string lines) => RecorderStatus.Parse(lines + "\ntime=1000\n", Now);

    [Fact]
    public void Status_ReadsEverythingThePageShows()
    {
        var status = Status("""
            state=capturing
            game=Rocket League
            folder=C:\Clips
            mic=ok
            exe=RocketLeague.exe
            starting=0
            monitor=0
            since=970
            length=60
            tracks=Alles|Spiel|Mikro
            encoder=NVIDIA NVENC H.264
            saving=1
            cliptime=990
            clip=C:\Clips\a=b.mp4
            clipbytes=1048576
            cliptracks=3
            clipblack=1
            cliperror=
            """);
        Assert.Equal("RocketLeague.exe", status.Executable);
        Assert.Equal(new[] { "Alles", "Spiel", "Mikro" }, status.Tracks);
        Assert.Equal("NVIDIA NVENC H.264", status.Encoder);
        Assert.True(status.Saving);
        Assert.Equal(new RecorderClip(DateTimeOffset.FromUnixTimeSeconds(990), @"C:\Clips\a=b.mp4", 1048576, 3, true, ""), status.Clip);
        Assert.Equal(30, status.BufferedSeconds(Now));
        Assert.Equal(60, status.BufferedSeconds(Now.AddMinutes(5)));
        Assert.Equal(0, status.BufferedSeconds(Now.AddMinutes(-5)));
    }

    /// <summary>Nach einem Update läuft vielleicht noch der Rekorder aus 0.9.0, der nur den kurzen Stand schreibt.</summary>
    [Fact]
    public void Status_FromOlderRecorder_StillWorks()
    {
        var status = Status("state=waiting\ngame=\nfolder=C:\\Clips\nmic=off");
        Assert.Equal("Wartet auf Spiel", status.Headline);
        Assert.Empty(status.Tracks);
        Assert.Null(status.Clip);
        Assert.Equal(0, status.BufferedSeconds(Now));
    }

    [Theory]
    [InlineData("since=x\nlength=-5\ncliptime=99999999999999999\nclipbytes=viel")]
    [InlineData("since=99999999999999\nlength=99999999999")]
    public void Status_NonsenseNumbers_DoNotThrow(string lines)
    {
        var status = Status("state=waiting\n" + lines);
        Assert.Equal(0, status.BufferedSeconds(Now));
        Assert.Null(status.Clip);
    }

    [Theory]
    [InlineData("state=capturing\ngame=X", "Nimmt auf:", "")]
    [InlineData("state=capturing\ngame=X\nmonitor=1", "Nimmt Bildschirm auf", "Hauptmonitor")]
    [InlineData("state=waiting\ngame=X", "Erkannt:", "Das Bild kommt gleich")]
    [InlineData("state=waiting\ngame=X\nnopicture=1", "Erkannt:", "Ganzer Bildschirm")]
    [InlineData("state=waiting\ngame=", "Wartet auf Spiel", "Starte dein Spiel")]
    [InlineData("state=waiting\nstarting=1", "Startet …", "Gleich")]
    [InlineData("state=failed\nerror=Datenträger voll", "Nimmt nicht auf", "Datenträger voll")]
    [InlineData("state=failed", "Nimmt nicht auf", "Protokoll")]
    [InlineData("state=closed", "Aufnahme läuft nicht", "kein Clip")]
    public void Status_ExplainsItself(string lines, string headline, string detail)
    {
        var status = Status(lines);
        Assert.Equal(headline, status.Headline);
        Assert.Contains(detail, status.Detail);
    }

    [Fact]
    public void Status_Starting_IsShownInLibrary() => Assert.Equal("Aufnahme startet", Status("state=waiting\nstarting=1").Text);

    private const string Written = """
        {
          "Picture": "Game", "ClipSeconds": 60, "Bitrate": 10000, "Hotkey": "F9", "Microphone": true,
          "MusicApp": "Spotify.exe", "BrowserApp": "zen.exe", "VoiceApp": "Discord.exe",
          "NotGames": [ "a.exe" ], "ClipFolder": "C:\\Clips", "Neu": { "x": 1 }
        }
        """;

    [Fact]
    public void Config_ChangesOnlyWhatItKnows()
    {
        var config = RecorderConfig.Parse(Written)!;
        config.WholeScreen = true;
        config.ClipSeconds = 30;
        config.Microphone = false;
        var again = RecorderConfig.Parse(config.ToString())!;
        Assert.True(again.WholeScreen);
        Assert.Equal(30, again.ClipSeconds);
        Assert.False(again.Microphone);
        Assert.Equal(10000, again.Bitrate);
        Assert.Equal(@"C:\Clips", again.ClipFolder);
        Assert.Contains("\"Neu\"", config.ToString());
        Assert.Contains("\"Picture\": \"Monitor\"", config.ToString());
    }

    [Fact]
    public void Config_Microphone_DeviceAndVolume()
    {
        var config = RecorderConfig.Parse(Written)!;
        Assert.Null(config.MicrophoneDevice);
        Assert.Equal(0, config.MicrophoneDb);

        config.MicrophoneDevice = "{0.0.1.00000000}.{abc}";
        config.MicrophoneDb = 99;
        var again = RecorderConfig.Parse(config.ToString())!;
        Assert.Equal("{0.0.1.00000000}.{abc}", again.MicrophoneDevice);
        Assert.Equal(RecorderConfig.MaxMicrophoneDb, again.MicrophoneDb);

        again.MicrophoneDevice = null;
        Assert.Null(RecorderConfig.Parse(again.ToString())!.MicrophoneDevice);
        Assert.Equal(-20, RecorderConfig.Parse("""{ "MicrophoneDb": -500 }""")!.MicrophoneDb);
        Assert.Equal(0, RecorderConfig.Parse("""{ "MicrophoneDb": "laut" }""")!.MicrophoneDb);
    }

    [Fact]
    public void Config_AppGetsOnlyOneTrack()
    {
        var config = RecorderConfig.Parse(Written)!;
        config.SetApp(RecorderAppRole.Music, "ZEN.exe");
        Assert.Equal("ZEN.exe", config.AppFor(RecorderAppRole.Music));
        Assert.Null(config.AppFor(RecorderAppRole.Browser));
        Assert.Equal("Discord.exe", config.AppFor(RecorderAppRole.Voice));

        config.SetApp(RecorderAppRole.Voice, null);
        Assert.Null(RecorderConfig.Parse(config.ToString())!.AppFor(RecorderAppRole.Voice)); // aus bleibt aus

        config.SetApp(RecorderAppRole.Music, "ZEN.exe"); // nochmal dasselbe wählen
        Assert.Equal("ZEN.exe", config.AppFor(RecorderAppRole.Music));
    }

    [Fact]
    public void Config_NotGames_AddOnceAndClear()
    {
        var config = RecorderConfig.Parse(Written)!;
        config.AddNotGame("A.EXE");
        config.AddNotGame("");
        config.AddNotGame("b.exe");
        Assert.Equal(new[] { "a.exe", "b.exe" }, config.NotGames);
        config.ClearNotGames();
        Assert.Empty(config.NotGames);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "Picture": 5, "ClipSeconds": "viel", "Bitrate": -1, "Hotkey": null, "Microphone": "ja", "NotGames": "x", "ClipFolder": "" }""")]
    public void Config_BrokenValues_FallBack(string text)
    {
        var config = RecorderConfig.Parse(text)!;
        Assert.False(config.WholeScreen);
        Assert.Equal(60, config.ClipSeconds);
        Assert.Equal(10000, config.Bitrate);
        Assert.Equal("F9", config.Hotkey);
        Assert.True(config.Microphone);
        Assert.Empty(config.NotGames);
        Assert.EndsWith("Clippy", config.ClipFolder);
        Assert.Equal(75, config.ClipMegabytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[1]")]
    [InlineData("null")]
    [InlineData("{ halb")]
    public void Config_NotJson_IsNull(string text) => Assert.Null(RecorderConfig.Parse(text));

    [Fact]
    public void Config_SaveAndLoad()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "einstellungen.json");
            Assert.Null(RecorderConfig.TryLoad(path));
            File.WriteAllText(path, Written);
            var config = RecorderConfig.TryLoad(path)!;
            config.Hotkey = "Mouse4";
            config.Save(path);
            Assert.Equal("Mouse4", RecorderConfig.TryLoad(path)!.Hotkey);
            Assert.Single(folder.GetFiles());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData("F9", "F9", "F9", false)]
    [InlineData("F24", "F24", "F24", false)]
    [InlineData("F", "F", "F", true)]
    [InlineData("D5", "D5", "5", true)]
    [InlineData("D", "D", "D", true)]
    [InlineData("NumPad7", "Num7", "Num 7", true)]
    [InlineData("Prior", "Pageup", "Bild auf", false)]
    [InlineData("PageUp", "Pageup", "Bild auf", false)]
    [InlineData("Next", "Pagedown", "Bild ab", false)]
    [InlineData("End", "End", "Ende", false)]
    [InlineData("Scroll", "Scrolllock", "Rollen", false)]
    [InlineData("XButton1", "Mouse4", "Maus 4", false)]
    public void Keys_AreTranslated(string wpf, string name, string label, bool writing)
    {
        Assert.Equal(name, RecorderKeys.FromWpf(wpf));
        Assert.Equal(label, RecorderKeys.Label(name));
        Assert.Equal(writing, RecorderKeys.IsUsedForWriting(name));
    }

    [Theory]
    [InlineData("Left")]
    [InlineData("Middle")]
    [InlineData("Escape")]
    [InlineData("LeftCtrl")]
    [InlineData("F25")]
    [InlineData("NumLock")]
    [InlineData("None")]
    public void Keys_OthersAreRefused(string wpf) => Assert.Null(RecorderKeys.FromWpf(wpf));

    [Theory]
    [InlineData("\"C:\\Program Files\\Zen Browser\\zen.exe\" -url", "zen.exe")]
    [InlineData("C:\\x\\Brave.EXE", "Brave.EXE")]
    [InlineData("firefox.exe", "firefox.exe")]
    [InlineData("nichts", null)]
    [InlineData(null, null)]
    public void Apps_ExeOfCommand(string? command, string? exe) => Assert.Equal(exe, RecorderApps.ExeOfCommand(command));

    [Fact]
    public void Apps_LabelAndSort()
    {
        Assert.Equal("Edge", RecorderApps.Label("msedge.exe"));
        Assert.Equal("Zen", RecorderApps.Label("zen.exe"));
        Assert.Equal(new[] { "brave.exe", "msedge.exe", "zen.exe" }, RecorderApps.Sorted(["zen.exe", "msedge.exe", "ZEN.exe", "brave.exe"]));
    }
}

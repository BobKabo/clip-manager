using ClipManager.Core.Media;
using ClipManager.Core.Recording;
using ClipManager.Core.Settings;
using ClipManager.Core.Toast;
using ClipManager.Core.Updates;

namespace ClipManager.Core.Tests;

/// <summary>Eingebaute Aufnahme: Stand lesen, Spurnamen aus ihren Clips, Namen passend in Installer und Update-Skript.</summary>
public class RecorderTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1000);

    [Theory]
    [InlineData("state=capturing\ngame=Rocket League\nfolder=C:\\Clips\ntime=990\n", RecorderState.Capturing, "Nimmt auf: Rocket League")]
    [InlineData("state=capturing\ngame=\nfolder=C:\\Clips\ntime=990\n", RecorderState.Capturing, "Nimmt Bildschirm auf")]
    [InlineData("state=waiting\r\ngame=\r\ntime=1000\r\n", RecorderState.Waiting, "Wartet auf Spiel")]
    [InlineData("state=failed\ntime=1000", RecorderState.Failed, "Aufnahme geht nicht")]
    [InlineData("state=closed\ntime=1000", RecorderState.Closed, "Aufnahme aus")]
    [InlineData("state=capturing\ngame=X\ntime=900", RecorderState.Closed, "Aufnahme aus")]
    [InlineData("state=capturing\ngame=X", RecorderState.Closed, "Aufnahme aus")]
    [InlineData("", RecorderState.Closed, "Aufnahme aus")]
    public void Status_IsParsed(string text, RecorderState state, string shown)
    {
        var status = RecorderStatus.Parse(text, Now);
        Assert.Equal(state, status.State);
        Assert.Equal(shown, status.Text);
    }

    [Theory]
    [InlineData("mic=ok", MicState.Ok)]
    [InlineData("mic=silent", MicState.Silent)]
    [InlineData("mic=off", MicState.Off)]
    [InlineData("", MicState.Off)]
    public void Status_KnowsMic(string line, MicState expected) =>
        Assert.Equal(expected, RecorderStatus.Parse($"state=waiting\n{line}\ntime=1000", Now).Mic);

    [Fact]
    public void Status_MissingFile_IsClosed() =>
        Assert.Equal(RecorderStatus.Closed, RecorderStatus.Read(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), Now));

    private static IReadOnlyList<AudioTrackInfo> Tracks(string videoName, params string[] names) => MediaInfo.ParseFfprobeJson(
        $$$"""{"streams":[{"codec_type":"video","width":1920,"height":1080,"tags":{"handler_name":"{{{videoName}}}"}},"""
        + string.Join(",", names.Select(n => $$$"""{"codec_type":"audio","channels":2,"tags":{"handler_name":"{{{n}}}"}}"""))
        + """],"format":{"duration":"10"}}""")!.AudioTracks;

    [Fact]
    public void RecorderClip_TrackNamesWinOverOwnNames()
    {
        var settings = new AppSettings { TrackNames = { [2] = "Discord" } };
        var own = Tracks("ClippyVideo", "Alles", "Spiel", "Mikro");
        Assert.Equal("Mikro", settings.TrackNameOf(2, own[2], 3));

        // Aus OBS oder woanders her: wie bisher, „SoundHandler“ ist kein Name
        var other = Tracks("VideoHandler", "SoundHandler", "SoundHandler", "SoundHandler");
        Assert.Null(other[1].Title);
        Assert.Equal("Discord", settings.TrackNameOf(2, other[2], 3));
        Assert.Equal("Spur 2", settings.TrackNameOf(1, other[1], 3));
    }

    [Fact]
    public void WholeScreenClip_StartsWithMixOnly()
    {
        var settings = new AppSettings();
        Assert.Equal(new[] { 0 }, settings.EnabledTracksFor(Tracks("ClippyVideo", "Alles", "PC-Ton", "Mikro", "Discord")));
        Assert.Equal(new[] { 1, 2 }, settings.EnabledTracksFor(Tracks("ClippyVideo", "Alles", "Spiel", "Mikro")));
        Assert.Equal(new[] { 1, 2 }, settings.EnabledTracksFor(Tracks("VideoHandler", "Alles", "PC-Ton", "Mikro")));
    }

    [Fact]
    public void UpdateScript_ClosesRecorderBeforeCopying()
    {
        var script = UpdateScript.Build(1, @"C:\t\files", @"C:\Mein Clippy\", "ClipManager.exe");
        var close = script.IndexOf(@"start """" /wait ""C:\Mein Clippy\rekorder\ClippyRekorder.exe"" --beenden", StringComparison.Ordinal);
        Assert.True(close > 0 && close < script.IndexOf("robocopy", StringComparison.Ordinal));
    }

    /// <summary>Der Rekorder ist ein eigenes Programm und benutzt keinen Code von hier, die Namen müssen trotzdem passen.</summary>
    [Fact]
    public void Names_MatchRecorderAndInstaller()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "installer", "Clippy.iss")))
        {
            root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("Repo nicht gefunden");
        }

        Assert.Contains($"'{AppIdentity.RecorderAutostart}'", File.ReadAllText(Path.Combine(root, "installer", "Clippy.iss")));
        var source = Path.Combine(root, "src", "ClippyRekorder");
        var program = File.ReadAllText(Path.Combine(source, "Program.cs"));
        foreach (var name in new[] { RecorderLink.Reload, RecorderLink.SaveClip, RecorderLink.Retry })
        {
            Assert.Contains($"@\"{name}\"", program);
        }

        // Jedes Feld, das Clippy ändert, muss der Rekorder unter genau diesem Namen lesen
        var settings = File.ReadAllText(Path.Combine(source, "RecorderSettings.cs"));
        Assert.All(new[] { "Picture", "ClipSeconds", "Bitrate", "Hotkey", "Microphone", "MicrophoneDevice", "MicrophoneDb", "ClipFolder", "NotGames", "MusicApp", "BrowserApp", "VoiceApp" },
            name => Assert.Contains($" {name} {{ get; init; }}", settings));
        Assert.Contains($"\"{Path.GetFileName(RecorderConfig.DefaultPath)}\"", settings);
        Assert.Contains($"\"{AppIdentity.DataFolder}\", \"{Path.GetFileName(RecorderConfig.DataFolder)}\"", settings);
        var link = File.ReadAllText(Path.Combine(source, "Clippy.cs"));
        Assert.Contains($"\"{AppIdentity.DataFolder}\", \"{Path.GetFileName(RecorderStatus.DefaultPath)}\"", link);
        Assert.Contains($"\"{ToastSignal.WindowClass}\"", link);
        Assert.Contains($"0x{ToastSignal.CopyDataId:X}", link);
    }
}

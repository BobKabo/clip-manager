using ClipManager.Core.Editing;
using ClipManager.Core.Library;
using ClipManager.Core.Media;
using Xunit;

namespace ClipManager.Core.Tests;

/// <summary>Der Windows-Player rundet die Länge auf ganze Sekunden ab, dadurch fehlte das Ende (27.12.2026).</summary>
public class ClipLengthTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void Best_PrefersExactLength()
    {
        Assert.Equal(S(6.5), ClipLength.Best(S(6.5), S(6)));
        Assert.Equal(S(6.5), ClipLength.Best(S(6.5), null));
        Assert.Equal(S(6), ClipLength.Best(null, S(6)));
        Assert.Equal(S(6), ClipLength.Best(TimeSpan.Zero, S(6)));
        Assert.Null(ClipLength.Best(null, null));
    }

    [Fact]
    public void OldEdits_WithRoundedLength_ReachRealEnd()
    {
        var state = new ClipEditState
        {
            In = 1,
            Out = 6,
            Overlays = new() { new OverlayItem { Id = "ende", Start = 2, End = 6 }, new OverlayItem { Id = "mitte", Start = 2, End = 4 } },
            Tracks = new() { new TrackEditState { Index = 0, Enabled = true, Volume = 1, Muted = new() { new[] { 5.0, 6.0 } } } },
            Speeds = new() { new[] { 3, 6, 0.5, 0, 0, 0.0 } },
        };
        var timeline = new EditTimeline(S(6.5));
        timeline.InitTracks(1, new[] { 0 });
        timeline.Load(state);

        Assert.Equal(S(1), timeline.In);
        Assert.Equal(S(6.5), timeline.Out);
        Assert.Equal(6.5, timeline.FindOverlay("ende")!.End, 3);
        Assert.Equal(4, timeline.FindOverlay("mitte")!.End, 3);
        Assert.Equal(S(6.5), timeline.Tracks[0].Muted[0].End);
        Assert.Equal(S(6.5), timeline.Speeds[0].Range.End);
        // Die Bibliothek hält dieselben Schnitte im Speicher, sie dürfen sich nicht ändern.
        Assert.Equal(6, state.Out);
        Assert.Equal(6, state.Overlays[0].End);
        Assert.Equal(S(6.5), ClipPreview.KeptRanges(state, S(6.5))[^1].End);
    }

    [Fact]
    public void OldEdits_CutEarlierByHand_StayAsTheyAre()
    {
        var timeline = new EditTimeline(S(6.5));
        timeline.Load(new ClipEditState { Out = 4.2 });
        Assert.Equal(S(4.2), timeline.Out);

        timeline = new EditTimeline(S(6.5));
        timeline.Load(new ClipEditState { In = 1, Out = 6.2 });
        Assert.Equal(S(6.2), timeline.Out);
    }

    [Fact]
    public void NewEdits_CutAtFullSecond_StayAsTheyAre()
    {
        var timeline = new EditTimeline(S(6.5));
        timeline.Load(new ClipEditState { Out = 6, Length = 6.5 });
        Assert.Equal(S(6), timeline.Out);

        var again = new EditTimeline(S(6.5));
        again.Load(timeline.ToState());
        Assert.Equal(S(6), again.Out);
    }

    [Theory]
    [InlineData("""{"streams":[{"codec_type":"video","width":320,"height":180,"start_time":"0.5","duration":"6.0"}],"format":{"start_time":"0.0","duration":"7.0"}}""", 6.5)]
    [InlineData("""{"streams":[{"codec_type":"video","width":320,"height":180,"start_time":"0.0","tags":{"DURATION":"00:00:06.021000000"}}],"format":{"duration":"6.5"}}""", 6.021)]
    public void VideoEnd_IsRead(string json, double expected) =>
        Assert.Equal(expected, MediaInfo.ParseFfprobeJson(json)!.VideoEnd!.Value.TotalSeconds, 3);

    [Fact]
    public void PlayerPosition_StaysOnLastPicture()
    {
        Assert.Equal(S(3), ClipLength.PlayerPosition(S(3), S(6), 50));
        Assert.Equal(S(5.99), ClipLength.PlayerPosition(S(6.5), S(6), 50));
        Assert.Equal(S(6.5), ClipLength.PlayerPosition(S(6.5), null, 50));
    }

    /// <summary>WebM ohne Längenangabe, Ton länger als das Bild: Länge und Bild-Ende stimmen auch mit der Kopie für den Player.</summary>
    [Fact]
    public async Task WebmCopy_KeepsRealEnd()
    {
        if (FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"))
            is not { Ffprobe: { } ffprobe } ffmpeg)
        {
            return;
        }

        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "Clip.webm");
        var made = await new ProcessRunner().RunAsync(
            ffmpeg.Ffmpeg,
            new[]
            {
                "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=30:d=2.5", "-f", "lavfi", "-i", "sine=d=3.5",
                "-c:v", "libvpx", "-deadline", "realtime", "-cpu-used", "8", "-c:a", "libopus", "-live", "1", "-f", "webm", source,
            },
            TimeSpan.FromSeconds(60));
        Assert.True(made.ExitCode == 0, made.StdErr);

        var reader = new MediaInfoReader(new ProcessRunner());
        var info = await reader.ReadAsync(ffprobe, source);
        Assert.InRange(info!.Duration.TotalSeconds, 3.45, 3.6);

        var file = new FileInfo(source);
        var copy = await new PlayableCopies(Path.Combine(dir.Path, "audio"))
            .GetOrCreateAsync(ffmpeg.Ffmpeg, new ClipFile(file.FullName, dir.Path, file.Length, file.LastWriteTimeUtc), info);
        var played = await reader.ReadAsync(ffprobe, copy!);
        Assert.InRange(played!.Duration.TotalSeconds, 3.45, 3.6);
        Assert.InRange(played.VideoEnd!.Value.TotalSeconds, 2.45, 2.6);
    }
}

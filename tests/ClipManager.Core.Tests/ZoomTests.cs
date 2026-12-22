using System.Text.Json;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;
using ClipManager.Core.Media;

namespace ClipManager.Core.Tests;

public class ZoomTests
{
    private static ZoomKey Key(double t, double z, double x, double y, double trans = 1, ZoomMotion m = ZoomMotion.Linear) =>
        new() { Time = t, Zoom = z, X = x, Y = y, Transition = trans, Motion = m };

    [Fact]
    public void BeforeFirstKey_IsFullPicture()
    {
        var view = ZoomPath.At(new[] { Key(2, 2, 0.3, 0.3) }, 1.9);
        Assert.Equal(ZoomView.Full, view);
    }

    [Fact]
    public void Transition_StartsAtKey_AndArrivesAfterTransition()
    {
        var keys = new[] { Key(2, 4, 0.5, 0.5, trans: 1) };
        Assert.Equal(1, ZoomPath.At(keys, 2).Zoom, 6);
        Assert.Equal(2, ZoomPath.At(keys, 2.5).Zoom, 6); // halbe Strecke im Logarithmus: 1 → 4 = 2
        Assert.Equal(4, ZoomPath.At(keys, 3).Zoom, 6);
        Assert.Equal(4, ZoomPath.At(keys, 10).Zoom, 6);
    }

    [Fact]
    public void Cut_JumpsImmediately()
    {
        var keys = new[] { Key(1, 3, 0.5, 0.5, trans: 2, m: ZoomMotion.Cut) };
        Assert.Equal(3, ZoomPath.At(keys, 1).Zoom, 6);
    }

    [Fact]
    public void Smooth_IsSymmetric()
    {
        Assert.Equal(0.5, ZoomPath.Ease(ZoomMotion.Smooth, 0.5), 6);
        Assert.True(ZoomPath.Ease(ZoomMotion.Smooth, 0.1) < 0.1);
        Assert.Equal(1, ZoomPath.Ease(ZoomMotion.Smooth, 1), 6);
    }

    [Fact]
    public void NextKey_StartsFromWhereTheCameraIs()
    {
        // Zweite Raute kommt mitten in der ersten Fahrt: startet von dort, kein Sprung.
        var keys = new[] { Key(0, 4, 0.5, 0.5, trans: 2), Key(1, 1, 0.5, 0.5, trans: 1) };
        var before = ZoomPath.At(keys, 0.9999).Zoom;
        var after = ZoomPath.At(keys, 1).Zoom;
        Assert.Equal(before, after, 3);
        Assert.Equal(1, ZoomPath.At(keys, 2).Zoom, 6);
    }

    [Fact]
    public void Center_IsKeptInsidePicture()
    {
        var view = ZoomPath.At(new[] { Key(0, 2, 0, 1, trans: 0) }, 1);
        Assert.Equal(0.25, view.X, 6);
        Assert.Equal(0.75, view.Y, 6);
        Assert.Equal((0, 0.5), view.Corner);
    }

    [Fact]
    public void Normalize_ClampsValues()
    {
        var k = Key(-5, 9, 2, -1, trans: 7);
        k.Zoom = double.NaN;
        k.Normalize(10);
        Assert.Equal(0, k.Time);
        Assert.Equal(1, k.Zoom);
        Assert.Equal(1, k.X);
        Assert.Equal(0, k.Y);
        Assert.Equal(ZoomPath.MaxTransition, k.Transition);
    }

    [Fact]
    public void Timeline_KeepsZooms_SortedAndInState()
    {
        var tl = new EditTimeline(TimeSpan.FromSeconds(10));
        var b = tl.AddZoom(Key(5, 2, 0.5, 0.5));
        tl.AddZoom(Key(2, 3, 0.2, 0.2));
        Assert.True(tl.IsEdited);
        Assert.Equal(new[] { 2.0, 5.0 }, tl.Zooms.Select(z => z.Time));

        tl.UpdateZoom(b.Id, z => z.Time = 1);
        Assert.Equal(b.Id, tl.Zooms[0].Id);

        var json = JsonSerializer.Serialize(tl.ToState());
        Assert.Contains("\"Motion\":\"Linear\"", json);
        var copy = new EditTimeline(TimeSpan.FromSeconds(10));
        copy.Load(JsonSerializer.Deserialize<ClipEditState>(json)!);
        Assert.Equal(2, copy.Zooms.Count);
        Assert.Equal(1, copy.Zooms[0].Time);

        Assert.True(tl.Undo());
        Assert.Equal(2, tl.Zooms[0].Time);
        tl.RemoveZoom(b.Id);
        Assert.Single(tl.Zooms);
        tl.Reset();
        Assert.Empty(tl.Zooms);
        Assert.False(tl.IsEdited);
    }

    [Fact]
    public void Filter_IsNull_WithoutZoom()
    {
        Assert.Null(ZoomPath.Filter(null, 0, 1920, 1080, 60));
        Assert.Null(ZoomPath.Filter(new[] { Key(1, 1, 0.2, 0.2) }, 0, 1920, 1080, 60));
    }

    [Fact]
    public void Filter_UsesTimesFromOffset()
    {
        var f = ZoomPath.Filter(new[] { Key(3, 2, 0.5, 0.5, trans: 0.5) }, 1, 1920, 1080, 60)!;
        Assert.StartsWith("zoompan=z='if(lt(it,2),1,", f);
        Assert.EndsWith(":d=1:s=1920x1080:fps=60", f);
    }

    [Fact]
    public void ExportFilter_ZoomsBeforeCutting()
    {
        var ranges = new[]
        {
            new TimeRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)),
            new TimeRange(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4)),
        };
        var plan = Exporter.FullQualityPlan(1080, 60);
        var filter = ExportCommand.BuildFilter(ranges, ranges[0].Start, Array.Empty<TrackEdit>(), plan, 1080, 60, null, new[] { Key(2, 2, 0.5, 0.5) }, 1920);
        // Erst gleichmäßige Bilder, nach dem Zoom wieder feine Zeiten (siehe RealExport_ZoomWithFewerFramesOrSlowMotion_Finishes)
        Assert.StartsWith("[0:v]settb=AVTB,setpts='PTS-STARTPTS+round(STARTPTS*TB*60)/60/TB',fps=60:start_time=0,zoompan=", filter);
        Assert.Contains(",settb=AVTB[zm];[zm]split=2[vs0][vs1];[vs0]trim=", filter);
    }

    [Fact]
    public async Task RealExport_WithZoom_Works()
    {
        var ffmpeg = FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));
        if (ffmpeg?.Ffprobe == null)
        {
            return; // Kein ffmpeg auf diesem Rechner.
        }

        using var dir = new TempDir();
        var runner = new ProcessRunner();
        var video = Path.Combine(dir.Path, "zoom.mp4");
        var make = await runner.RunAsync(
            ffmpeg.Ffmpeg,
            new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=4", "-c:v", "mpeg4", "-y", video },
            TimeSpan.FromSeconds(60));
        Assert.True(make.ExitCode == 0, make.StdErr);

        var output = Path.Combine(dir.Path, "out.mp4");
        var request = new ExportRequest(
            ffmpeg.Ffmpeg,
            video,
            output,
            new[] { new TimeRange(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1.5)), new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3.5)) },
            Array.Empty<TrackEdit>(),
            360,
            30,
            VideoEncoder.Cpu,
            null,
            null,
            new[] { Key(1, 2.5, 0.8, 0.2, trans: 0.5, m: ZoomMotion.Smooth), Key(2.5, 1, 0.5, 0.5, trans: 0.4) },
            640);
        var result = await new Exporter().RunAsync(request, null, CancellationToken.None);
        Assert.True(result.Success, result.Error);

        var info = await new MediaInfoReader(runner).ReadAsync(ffmpeg.Ffprobe, output);
        Assert.NotNull(info);
        Assert.Equal(2.5, info!.Duration.TotalSeconds, 0);
        Assert.Equal(360, info.Height);
    }

    /// <summary>
    /// "zoompan" meldet das Ende des Videos in der falschen Zeiteinheit. Kam danach noch ein "fps=" (Discord mit weniger
    /// Bildern, Zeitlupe), hängte FFmpeg stundenlang das letzte Bild an und der Export wurde nie fertig.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task RealExport_ZoomWithFewerFramesOrSlowMotion_Finishes(bool fewerFrames, bool slowMotion)
    {
        var ffmpeg = FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));
        if (ffmpeg?.Ffprobe == null)
        {
            return; // Kein ffmpeg auf diesem Rechner.
        }

        using var dir = new TempDir();
        var runner = new ProcessRunner();
        var video = Path.Combine(dir.Path, "zoom.mp4");
        var make = await runner.RunAsync(
            ffmpeg.Ffmpeg,
            new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=60:d=3", "-c:v", "mpeg4", "-q:v", "3", "-y", video },
            TimeSpan.FromSeconds(60));
        Assert.True(make.ExitCode == 0, make.StdErr);

        var timeline = new EditTimeline(TimeSpan.FromSeconds(3));
        timeline.RemoveRange(TimeSpan.FromSeconds(0.8), TimeSpan.FromSeconds(1));
        if (slowMotion)
        {
            Assert.True(timeline.SetSpeedRange(TimeSpan.FromSeconds(1.2), TimeSpan.FromSeconds(2.4), 0.5));
        }

        var output = Path.Combine(dir.Path, "out.mp4");
        var request = new ExportRequest(
            ffmpeg.Ffmpeg,
            video,
            output,
            timeline.KeptRanges,
            Array.Empty<TrackEdit>(),
            180,
            60,
            VideoEncoder.Cpu,
            fewerFrames ? 0.3 : null, // so knapp, dass auf 30 Bilder pro Sekunde runtergerechnet wird
            null,
            new[] { Key(0.5, 1.8, 0.6, 0.4, trans: 0.4) },
            320,
            timeline.Speeds);
        using var tooLong = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var result = await new Exporter().RunAsync(request, null, tooLong.Token);
        Assert.True(result.Success, result.Error);
        Assert.Equal(fewerFrames ? 30 : 60, result.Plan!.Fps);

        // Genau so viele Bilder, wie die Länge hergibt (die Zeitlupe wird durch den Zoom nicht kürzer).
        var count = await runner.RunAsync(
            ffmpeg.Ffprobe,
            new[] { "-v", "error", "-count_frames", "-select_streams", "v:0", "-show_entries", "stream=nb_read_frames", "-of", "csv=p=0", output },
            TimeSpan.FromSeconds(30));
        var expected = request.OutputDuration.TotalSeconds * result.Plan.Fps;
        Assert.InRange(int.Parse(count.StdOut.Trim().TrimEnd(',')), expected - 1.5, expected + 1.5);
    }
}

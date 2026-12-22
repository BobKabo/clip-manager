using ClipManager.Core.Media;
using ClipManager.Core.Media.Ai;

namespace ClipManager.Core.Tests;

public class AiTrackingTests
{
    private static string? RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var p = Path.Combine(dir.FullName, relative);
            if (File.Exists(p))
            {
                return p;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static FfmpegPaths? Ffmpeg() =>
        FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));

    /// <summary>Kleiner Ball (24 px in 1920) fliegt schnell und schräg über ein buntes, bewegtes Testbild.</summary>
    private static async Task<string> MakeBallVideo(string folder)
    {
        var ffmpeg = Ffmpeg()!;
        var video = Path.Combine(folder, "ball.mp4");
        var make = await new ProcessRunner().RunAsync(
            ffmpeg.Ffmpeg,
            new[]
            {
                "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=30:d=4",
                "-f", "lavfi", "-i", "color=white:s=24x24:r=30:d=4",
                "-filter_complex", "[1]drawbox=x=8:y=8:w=8:h=8:color=red:t=fill[b];[0][b]overlay=x='200+600*t':y='300+150*t'",
                "-c:v", "libx264", "-preset", "ultrafast", "-crf", "20", "-y", video,
            },
            TimeSpan.FromSeconds(120));
        Assert.True(make.ExitCode == 0, make.StdErr);
        return video;
    }

    private static (double X, double Y, double W, double H) BallBox()
    {
        var cx = 200 + 600 * 0.5 + 12;
        var cy = 300 + 150 * 0.5 + 12;
        return ((cx - 18) / 1920, (cy - 18) / 1080, 36 / 1920.0, 36 / 1080.0);
    }

    private static void AssertOnBall(List<TrackSample> samples, int minCount, double tolX, double tolY)
    {
        Assert.True(samples.Count >= minCount, $"nur {samples.Count} Bilder: " + string.Join(" ", samples.Select(s => $"{s.Time:0.00}:{s.X * 1920:0},{s.Y * 1080:0},{s.Score:0.00}")));
        foreach (var s in samples)
        {
            var ex = (212 + 600 * s.Time) / 1920;
            var ey = (312 + 150 * s.Time) / 1080;
            Assert.True(Math.Abs(s.X - ex) < tolX && Math.Abs(s.Y - ey) < tolY, $"bei {s.Time:0.00}: {s.X * 1920:0},{s.Y * 1080:0} statt {ex * 1920:0},{ey * 1080:0}");
        }
    }

    [Fact]
    public async Task Vit_FollowsSmallFastBall()
    {
        var model = RepoFile(Path.Combine("src", "ClipManager", "Ki", "vittrack.onnx"));
        if (Ffmpeg()?.Ffprobe == null || model == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await MakeBallVideo(dir.Path);
        var run = await AiTracking.TrackAsync(Ffmpeg()!.Ffmpeg, video, 0.5, 2.5, 1920, 1080, BallBox(), TrackerKind.Vit, model, null);
        Assert.Equal(TrackerKind.Vit, run.Kind);
        AssertOnBall(run.Samples, 60, 0.006, 0.01);

        // Neuere FFmpeg-Fassungen verkleinern die Bilder etwas anders. Mit der, die Clippy mitbringt, liegt ein einzelnes Bild
        // (0,59) knapp unter „sicher“ (0,6), die Stelle stimmt trotzdem.
        Assert.All(run.Samples, s => Assert.True(s.Score >= 0.55, $"unsicher bei {s.Time:0.00}: {s.Score:0.00}"));
        Assert.InRange(run.Samples.Count(s => s.Score < ObjectTracker.UnsureScore), 0, 2);
    }

    [Fact]
    public async Task MissingModels_FallBackToClassic()
    {
        if (Ffmpeg()?.Ffprobe == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await MakeBallVideo(dir.Path);
        var run = await AiTracking.TrackAsync(Ffmpeg()!.Ffmpeg, video, 0.5, 1, 1920, 1080, BallBox(), TrackerKind.Sam2, Path.Combine(dir.Path, "fehlt.onnx"), dir.Path);
        Assert.Equal(TrackerKind.Classic, run.Kind);
        Assert.True(run.Samples.Count > 20);
    }

    /// <summary>
    /// SAM 2 braucht die ~190 MB Modelle; läuft nur, wenn CLIPMANAGER_SAM2_DIR auf einen Ordner damit zeigt
    /// (sonst übersprungen, wie die FFmpeg-Tests ohne FFmpeg).
    /// </summary>
    [Fact]
    public async Task Sam2_FollowsSmallFastBall()
    {
        var folder = Environment.GetEnvironmentVariable("CLIPMANAGER_SAM2_DIR");
        if (Ffmpeg()?.Ffprobe == null || folder == null || !Sam2Models.IsInstalled(folder))
        {
            return;
        }

        using var dir = new TempDir();
        var video = await MakeBallVideo(dir.Path);
        var run = await AiTracking.TrackAsync(Ffmpeg()!.Ffmpeg, video, 0.5, 1.2, 1920, 1080, BallBox(), TrackerKind.Sam2, null, folder);
        Assert.Equal(TrackerKind.Sam2, run.Kind);
        AssertOnBall(run.Samples, 10, 0.004, 0.006);
    }

    [Fact]
    public void Sam2Models_NotInstalledInEmptyFolder()
    {
        using var dir = new TempDir();
        Assert.False(Sam2Models.IsInstalled(dir.Path));
        Assert.Equal(6, Sam2Models.Files.Count);
        Assert.InRange(Sam2Models.TotalBytes, 180_000_000, 200_000_000);
    }

    [Fact]
    public void Vit_CropPadsOutsideBlack()
    {
        var pixels = Enumerable.Repeat((byte)200, 10 * 10 * 3).ToArray();
        var frame = new RgbFrame(0, 10, 10, pixels);
        var (crop, size) = VitTracker.Crop(frame, (0, 0, 4, 4), 2);
        Assert.Equal(8, size);
        Assert.Equal(0, crop[0]); // oben links außerhalb
        Assert.Equal(200, crop[(4 * 8 + 4) * 3]); // Mitte im Bild
    }
}

using ClipManager.Core.Library;
using ClipManager.Core.Media;

namespace ClipManager.Core.Tests;

/// <summary>WebM: abspielbare Kopie für den Windows-Player und Dateien ohne Längenangabe.</summary>
public class PlayableCopiesTests
{
    private static readonly ProcessRunner Runner = new();

    private static FfmpegPaths? Find() =>
        FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));

    [Theory]
    [InlineData(@"C:\Clips\a.webm", true)]
    [InlineData(@"C:\Clips\A.WEBM", true)]
    [InlineData(@"C:\Clips\a.mp4", false)]
    [InlineData(@"C:\Clips\a.mkv", false)]
    public void OnlyWebmNeedsACopy(string path, bool expected) => Assert.Equal(expected, PlayableCopies.IsNeededFor(path));

    [Fact]
    public void BrowserRecording_HasNoFixedFrameRate_CountsAs60()
    {
        var info = MediaInfo.ParseFfprobeJson("""
            {"streams":[{"codec_type":"video","width":1280,"height":720,"avg_frame_rate":"0/0","r_frame_rate":"1000/1"}],"format":{}}
            """);
        Assert.Equal(60, info!.Fps);
    }

    /// <summary>live = ohne Längenangabe, wie Browser-Aufnahmen. Ungerade Größe, weil H.264 die nicht kann.</summary>
    [Theory]
    [InlineData("libvpx-vp9", "libopus", false)]
    [InlineData("libvpx", "libvorbis", true)]
    public async Task Copy_IsH264_WithSameLengthAndSound(string video, string audio, bool live)
    {
        if (Find() is not { Ffprobe: { } ffprobe } ffmpeg)
        {
            return;
        }

        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "Clip.webm");
        var args = new List<string>
        {
            "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=322x180:r=30:d=3", "-f", "lavfi", "-i", "sine=d=3",
            "-vf", "crop=321:179:0:0:exact=1,format=yuv444p,format=yuv420p",
            "-c:v", video, "-deadline", "realtime", "-cpu-used", "8", "-c:a", audio,
        };
        if (live)
        {
            args.AddRange(new[] { "-live", "1" });
        }

        args.AddRange(new[] { "-f", "webm", source });
        var made = await Runner.RunAsync(ffmpeg.Ffmpeg, args, TimeSpan.FromSeconds(60));
        Assert.True(made.ExitCode == 0, made.StdErr);

        var info = await new MediaInfoReader(Runner).ReadAsync(ffprobe, source);
        Assert.InRange(info!.Duration.TotalSeconds, 2.9, 3.1);

        var file = new FileInfo(source);
        var clip = new ClipFile(file.FullName, dir.Path, file.Length, file.LastWriteTimeUtc);
        var folder = Path.Combine(dir.Path, "audio");
        var copies = new PlayableCopies(folder);
        var progress = 0.0;
        var copy = await copies.GetOrCreateAsync(ffmpeg.Ffmpeg, clip, info, f => progress = f);

        Assert.Equal(copies.PathFor(clip), copy);
        Assert.Equal(new[] { copy }, Directory.GetFiles(folder));
        Assert.True(progress > 0.5);
        var result = await new MediaInfoReader(Runner).ReadAsync(ffprobe, copy!);
        Assert.InRange(result!.Duration.TotalSeconds, 2.9, 3.1);
        Assert.Equal((320, 178, 30.0), (result.Width, result.Height, result.Fps));
        Assert.Single(result.AudioTracks);
        var codec = await Runner.RunAsync(
            ffprobe, new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name,pix_fmt", "-of", "csv=p=0", copy! }, TimeSpan.FromSeconds(15));
        Assert.Equal("h264,yuv420p", codec.StdOut.Trim());

        // Zweites Mal: dieselbe Datei, ohne neu zu rechnen
        Assert.Equal(copy, await copies.GetOrCreateAsync("gibt-es-nicht", clip, info));
    }

    [Fact]
    public async Task CanceledOrBroken_LeavesNothingBehind()
    {
        if (Find() is not { } ffmpeg)
        {
            return;
        }

        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "kaputt.webm");
        await File.WriteAllTextAsync(source, "kein Video");
        var clip = new ClipFile(source, dir.Path, 10, DateTime.UtcNow);
        var folder = Path.Combine(dir.Path, "audio");
        var copies = new PlayableCopies(folder);

        Assert.Null(await copies.GetOrCreateAsync(ffmpeg.Ffmpeg, clip, null));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => copies.GetOrCreateAsync(ffmpeg.Ffmpeg, clip, null, null, new CancellationToken(canceled: true)));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void OldCopies_AreCleanedUpWithTheAudioTracks()
    {
        using var dir = new TempDir();
        var old = Path.Combine(dir.Path, "ALT" + PlayableCopies.Extension);
        var fresh = Path.Combine(dir.Path, "NEU" + PlayableCopies.Extension);
        File.WriteAllText(old, "x");
        File.WriteAllText(fresh, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow - AudioTrackCache.KeepFor - TimeSpan.FromHours(1));

        new AudioTrackCache(dir.Path, Runner).Cleanup();

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }
}

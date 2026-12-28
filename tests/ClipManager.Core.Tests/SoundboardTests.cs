using System.Globalization;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;
using ClipManager.Core.Media;

namespace ClipManager.Core.Tests;

public class SoundboardTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static TimeRange R(double from, double to) => new(S(from), S(to));

    private static TrackEdit Track(int index, params TimeRange[] muted) => new(index, true, 1, muted);

    private static FfmpegPaths? Find() =>
        FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));

    [Theory]
    [InlineData("WO IST DER HEALER?", "WO IST DER HEALER")]
    [InlineData("a/b\\c:d", "abcd")]
    [InlineData(" . ", "Sound")]
    [InlineData("x", "Sound")]
    [InlineData(null, "Sound")]
    [InlineData("123456789 123456789 123456789 12345", "123456789 123456789 123456789 12")]
    [InlineData("123456789 123456789 123456789 1😀", "123456789 123456789 123456789 1")]
    public void CleanName_FitsWindowsAndDiscord(string? name, string expected) => Assert.Equal(expected, SoundboardLimits.CleanName(name));

    [Fact]
    public void Shorten_CountsCutsAndSpeed()
    {
        var kept = new[] { R(0, 4), R(6, 20) };
        Assert.Equal(9.1, ClipSelection.Shorten(R(2, 15), kept, null, 5.1).End.TotalSeconds, 3); // 2 s, Lücke, 3,1 s
        Assert.Equal(R(2, 8), ClipSelection.Shorten(R(2, 8), kept, null, 5.1));
        var fast = new[] { new SpeedRange(R(6, 20), 2, 0, 0, false) };
        Assert.Equal(12.2, ClipSelection.Shorten(R(2, 15), kept, fast, 5.1).End.TotalSeconds, 2); // 3,1 s doppelt so schnell
    }

    [Fact]
    public void Gain_MatchesTarget_AndStopsAtSilence()
    {
        Assert.Equal(8, SoundboardCommand.GainFor(new SoundLevel(-24, -10))!.Value, 3);
        Assert.Equal(-6, SoundboardCommand.GainFor(new SoundLevel(-10, 0))!.Value, 3);
        Assert.Equal(SoundboardCommand.MaxGainDb, SoundboardCommand.GainFor(new SoundLevel(-58, -45))!.Value, 3);
        Assert.Equal(8.5, SoundboardCommand.GainFor(new SoundLevel(null, -10))!.Value, 3);
        Assert.Null(SoundboardCommand.GainFor(new SoundLevel(null, null)));
        Assert.Null(SoundboardCommand.GainFor(new SoundLevel(null, -75)));
        Assert.Null(SoundboardCommand.ReadLevel("irgendwas"));
        Assert.Equal(new SoundLevel(null, -18.06), SoundboardCommand.ReadLevel("{ \"input_i\" : \"-inf\",\n \"input_tp\" : \"-18.06\" }"));
    }

    /// <summary>Testclip: 12 s, Spur 0 = 440 Hz leise, Spur 1 = 1000 Hz laut, Spur 2 = still.</summary>
    private static async Task<string> MakeClipAsync(string ffmpeg, string folder)
    {
        var clip = Path.Combine(folder, "clip.mp4");
        var make = await new ProcessRunner().RunAsync(
            ffmpeg,
            new[]
            {
                "-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "testsrc2=s=320x180:r=30:d=12",
                "-f", "lavfi", "-i", "sine=f=440:d=12:r=48000,volume=-20dB",
                "-f", "lavfi", "-i", "sine=f=1000:d=12:r=48000,volume=15dB",
                "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=12",
                "-map", "0", "-map", "1", "-map", "2", "-map", "3", "-c:v", "mpeg4", "-c:a", "aac", "-y", clip,
            },
            S(60));
        Assert.True(make.ExitCode == 0, make.StdErr);
        return clip;
    }

    /// <summary>Lautstärke (LUFS) der Datei, mit Filter davor z.B. nur eine Tonhöhe oder ein Zeitraum.</summary>
    private static async Task<SoundLevel> LevelAsync(string ffmpeg, string file, string filter = "anull")
    {
        var run = await new ProcessRunner().RunAsync(
            ffmpeg, new[] { "-hide_banner", "-nostats", "-i", file, "-af", $"{filter},loudnorm=print_format=json", "-f", "null", "-" }, S(60));
        return SoundboardCommand.ReadLevel(run.StdErr)!;
    }

    private static async Task<double> SecondsAsync(FfmpegPaths ffmpeg, string file)
    {
        // Wirklich zählen, was in der Datei liegt (Pakete), nicht der Angabe im Kopf glauben.
        var run = await new ProcessRunner().RunAsync(
            ffmpeg.Ffprobe!, new[] { "-v", "error", "-show_entries", "packet=duration_time", "-of", "csv=p=0", file }, S(60));
        return run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).Sum(l => double.Parse(l.Trim().TrimEnd(','), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Export_FitsDiscord_AndSoundsEquallyLoud()
    {
        if (Find() is not { Ffprobe: not null } ffmpeg)
        {
            return;
        }

        using var dir = new TempDir();
        var clip = await MakeClipAsync(ffmpeg.Ffmpeg, dir.Path);
        async Task<string> Make(string name, TimeRange[] ranges, TrackEdit[] tracks, SpeedRange[]? speeds = null, SoundLayer[]? sounds = null, string? premix = null)
        {
            var output = Path.Combine(dir.Path, name + ".mp3");
            var result = await new SoundboardExporter().RunAsync(
                new SoundboardRequest(ffmpeg.Ffmpeg, clip, output, ranges, tracks, speeds, sounds, premix), CancellationToken.None);
            Assert.True(result.Success, $"{name}: {result.Error}");
            Assert.True(result.Bytes <= SoundboardLimits.DiscordBytes);
            var seconds = await SecondsAsync(ffmpeg, output);
            Assert.True(seconds <= SoundboardLimits.DiscordSeconds, $"{name}: {seconds} s");
            return output;
        }

        // Volle Länge (und etwas darüber): nie länger, als Discord erlaubt. Leise und laute Spur klingen gleich laut.
        var quiet = await Make("leise", [R(3, 8.1)], [Track(0)]);
        var loud = await Make("laut", [R(3, 8.14)], [Track(1)]);
        Assert.InRange(await SecondsAsync(ffmpeg, quiet), 5.0, 5.2);
        Assert.InRange((await LevelAsync(ffmpeg.Ffmpeg, quiet)).Loudness!.Value, -17.5, -14.5);
        Assert.InRange((await LevelAsync(ffmpeg.Ffmpeg, loud)).Loudness!.Value, -17.5, -14.5);

        // Nur die gewählte Spur ist drin: beim leisen Ton fehlt der laute mit 1000 Hz.
        Assert.True((await LevelAsync(ffmpeg.Ffmpeg, quiet, "bandpass=f=1000:w=50,bandpass=f=1000:w=50,bandpass=f=1000:w=50")).Loudness is null or < -45);

        // Stumme Stelle bleibt stumm (Sekunde 1 bis 2 im Sound).
        var muted = await Make("stumm", [R(3, 6)], [Track(1, R(4, 5))]);
        Assert.True((await LevelAsync(ffmpeg.Ffmpeg, muted, "atrim=1.15:1.9")).Peak is null or < -50);
        Assert.True((await LevelAsync(ffmpeg.Ffmpeg, muted, "atrim=2.2:2.9")).Peak > -20);

        // Schnitt und Zeitraffer zählen mit: 1 s + 4 s doppelt so schnell = 3 s.
        var cut = await Make("schnitt", [R(1, 2), R(5, 9)], [Track(0), Track(1)], [new SpeedRange(R(5, 9), 2, 0, 0, false)]);
        Assert.InRange(await SecondsAsync(ffmpeg, cut), 2.95, 3.15);

        // Eingefügter Sound allein, und fertig gemischter Ton (Plugins) statt der Spuren.
        var wav = Path.Combine(dir.Path, "eigener.wav");
        await new ProcessRunner().RunAsync(ffmpeg.Ffmpeg, new[] { "-loglevel", "error", "-f", "lavfi", "-i", "sine=f=2000:d=4:r=48000", "-ac", "2", "-y", wav }, S(60));
        var own = await Make("eigener-sound", [R(2, 4)], [], sounds: [new SoundLayer(wav, 2, 4, 0, 1, 0, 0, false)]);
        Assert.InRange(await SecondsAsync(ffmpeg, own), 1.95, 2.15);
        Assert.InRange((await LevelAsync(ffmpeg.Ffmpeg, own)).Loudness!.Value, -17.5, -14.5);
        var mixed = await Make("plugins", [R(2, 4)], [Track(1)], premix: wav);
        Assert.True((await LevelAsync(ffmpeg.Ffmpeg, mixed, "bandpass=f=1000:w=50,bandpass=f=1000:w=50,bandpass=f=1000:w=50")).Loudness is null or < -35);

        // Sehr kurz: zu kurz zum Messen, geht trotzdem.
        await Make("kurz", [R(2, 2.3)], [Track(1)]);
    }

    [Fact]
    public async Task Export_SilentPart_SaysSo()
    {
        if (Find() is not { } ffmpeg)
        {
            return;
        }

        using var dir = new TempDir();
        var clip = await MakeClipAsync(ffmpeg.Ffmpeg, dir.Path);
        var output = Path.Combine(dir.Path, "still.mp3");
        foreach (var tracks in new[] { new[] { Track(2) }, [Track(1, R(0, 12))], [] })
        {
            var result = await new SoundboardExporter().RunAsync(new SoundboardRequest(ffmpeg.Ffmpeg, clip, output, [R(2, 5)], tracks), CancellationToken.None);
            Assert.False(result.Success);
            Assert.StartsWith("An dieser Stelle ist nichts zu hören", result.Error);
            Assert.False(File.Exists(output));
        }

        Assert.Equal([clip], Directory.GetFileSystemEntries(dir.Path)); // nichts liegen gelassen
    }
}

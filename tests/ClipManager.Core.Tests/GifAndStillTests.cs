using System.Globalization;
using System.Text.Json;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;
using ClipManager.Core.Media;
using ClipManager.Core.Settings;
using ClipManager.Core.Storage;

namespace ClipManager.Core.Tests;

/// <summary>GIF aus einer kurzen Stelle und Standbild (ohne echtes FFmpeg).</summary>
public class GifAndStillTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static TimeRange R(double a, double b) => new(S(a), S(b));

    [Fact]
    public void KeptWithin_LeavesOutCutParts()
    {
        var kept = new[] { R(0, 4), R(6, 10) };
        var within = ClipSelection.KeptWithin(kept, S(3), S(7));
        Assert.Equal(new[] { R(3, 4), R(6, 7) }, within);

        // Rückwärts gezogen zählt genauso, ganz im rausgeschnittenen Teil = nichts
        Assert.Equal(within, ClipSelection.KeptWithin(kept, S(7), S(3)));
        Assert.Empty(ClipSelection.KeptWithin(kept, S(4.5), S(5.5)));
    }

    [Fact]
    public void DefaultRange_OneSecondBeforeTwoAfter_ShiftedAtTheEdges()
    {
        var kept = new[] { R(0, 20) };
        Assert.Equal(R(9, 12), ClipSelection.DefaultRange(S(10), kept));
        Assert.Equal(R(0, 3), ClipSelection.DefaultRange(S(0.4), kept));
        Assert.Equal(R(17, 20), ClipSelection.DefaultRange(S(19.5), kept));

        // Ganzer Clip kürzer als 3 s: alles
        Assert.Equal(R(1, 3), ClipSelection.DefaultRange(S(2), new[] { R(1, 3) }));
    }

    [Fact]
    public void DefaultRange_SkipsCutParts_AndCountsSlowMotion()
    {
        // 1 s vor dem Abspielkopf liegt hinter einem Schnitt (4–6 rausgeschnitten)
        var kept = new[] { R(0, 4), R(6, 20) };
        var range = ClipSelection.DefaultRange(S(6.5), kept);
        Assert.Equal(S(3.5), range.Start);
        Assert.Equal(S(8.5), range.End);
        Assert.Equal(3, ClipSelection.OutputLength(ClipSelection.KeptWithin(kept, range.Start, range.End), null).TotalSeconds, 3);

        // Zeitlupe 0,5×: 3 s im GIF sind nur 1,5 s im Original
        var speeds = new[] { SpeedRange.Create(R(0, 20), 0.5, 0, 0) };
        var slow = ClipSelection.DefaultRange(S(10), new[] { R(0, 20) }, speeds);
        Assert.Equal(9.5, slow.Start.TotalSeconds, 3);
        Assert.Equal(11, slow.End.TotalSeconds, 3);
        Assert.Equal(3, ClipSelection.OutputLength(new[] { slow }, speeds).TotalSeconds, 3);
    }

    [Fact]
    public void FromOutput_IsTheInverseOfToOutput()
    {
        var kept = new[] { R(0, 4), R(6, 10) };
        var speeds = new[] { SpeedRange.Create(R(7, 9), 0.25, 0.3, 0.3) };
        var pieces = SpeedMap.Pieces(kept, speeds);
        foreach (var t in new[] { 0.0, 1.5, 3.99, 6.0, 7.2, 8.5, 9.9 })
        {
            var output = SpeedMap.ToOutput(pieces, S(t)).TotalSeconds;
            Assert.Equal(t, ClipSelection.FromOutput(pieces, output, false).TotalSeconds, 3);
        }

        // Genau auf der Grenze: Ende des vorderen oder Anfang des hinteren Teils
        Assert.Equal(S(4), ClipSelection.FromOutput(pieces, 4, true));
        Assert.Equal(S(6), ClipSelection.FromOutput(pieces, 4, false));
    }

    [Fact]
    public void GifFrameSize_EvenAspect_NeverBiggerThanTheVideo()
    {
        Assert.Equal((480, 270), GifPlanner.FrameSize(1920, 1080, 480));
        Assert.Equal((320, 134), GifPlanner.FrameSize(3440, 1440, 320)); // Ultrawide
        Assert.Equal((2560, 1440), GifPlanner.FrameSize(2560, 1440, 0));
        Assert.Equal((1280, 720), GifPlanner.FrameSize(1280, 720, 1920));
        Assert.Equal((480, 270), GifPlanner.FrameSize(0, 1080, 480)); // Breite unbekannt = 16:9
    }

    [Fact]
    public void GifTarget_IsTheTierLimitButAtMost20Mb()
    {
        Assert.Equal((long)(20 * 1024 * 1024 * 0.95), GifPlanner.TargetBytes(20));
        Assert.Equal((long)(10 * 1024 * 1024 * 0.95), GifPlanner.TargetBytes(10));

        // Nitro: Discord zeigt Bilder über 20 MB nur als Download
        Assert.Equal(GifPlanner.TargetBytes(20), GifPlanner.TargetBytes(500));
    }

    [Fact]
    public void GifInitial_NeverMoreFpsThanTheVideo()
    {
        Assert.Equal(new GifAttempt(480, 270, 15), GifPlanner.Initial(new GifOptions(), 1920, 1080, 60));
        Assert.Equal(24, GifPlanner.Initial(new GifOptions(Fps: 30), 1920, 1080, 24).Fps);
        Assert.Equal(GifPlanner.MaxFps, GifPlanner.Initial(new GifOptions(Fps: 120), 1920, 1080, 144).Fps);
    }

    [Fact]
    public void GifShrink_FpsFirst_ThenWidth_ThenFewerColors()
    {
        var start = new GifAttempt(480, 270, 20);

        // Wenig zu groß: nur weniger Bilder pro Sekunde
        var a = GifPlanner.Shrink(start, 0.8, AnimationFormat.Gif);
        Assert.Equal(16, a.Fps);
        Assert.Equal(480, a.Width);
        Assert.Equal(256, a.Colors);

        // Viel zu groß: 10 fps, dann schmaler (Seitenverhältnis bleibt), Farben bleiben
        var b = GifPlanner.Shrink(start, 0.25, AnimationFormat.Gif);
        Assert.Equal(10, b.Fps);
        Assert.InRange(b.Width, 330, 345);
        Assert.Equal(b.Width * 270 / 480, b.Height, 1.0);
        Assert.Equal(256, b.Colors);

        // Schon ganz klein: weniger Farben mit gleichmäßigem Raster
        var c = GifPlanner.Shrink(new GifAttempt(GifPlanner.MinWidth, 90, 10), 0.7, AnimationFormat.Gif);
        Assert.Equal(128, c.Colors);
        Assert.True(c.Ordered);

        // Nichts mehr übrig: kein weiterer Versuch
        Assert.Null(GifPlanner.Next(c, 2_000_000, 1_000_000, AnimationFormat.Gif));
        Assert.Null(GifPlanner.Next(start, 900_000, 1_000_000, AnimationFormat.Gif)); // passt schon
    }

    [Fact]
    public void WebPShrink_LowersQualityFirst()
    {
        var a = GifPlanner.Shrink(new GifAttempt(480, 270, 15), 0.85, AnimationFormat.WebP);
        Assert.Equal(60, a.Quality);
        Assert.Equal(15, a.Fps);
        Assert.Equal(480, a.Width);

        var b = GifPlanner.Shrink(a, 0.5, AnimationFormat.WebP);
        Assert.Equal(GifPlanner.MinWebpQuality, b.Quality);
        Assert.Equal(10, b.Fps);
    }

    [Fact]
    public void GifFirst_StartsSmallerOnlyWhenTheEstimateIsFarOver()
    {
        var size = new GifAttempt(480, 270, 15);
        var target = GifPlanner.TargetBytes(20);
        Assert.Equal(size, GifPlanner.First(size, 5, AnimationFormat.Gif, false, target));
        Assert.Equal(size, GifPlanner.First(size, 25, AnimationFormat.Gif, false, null)); // Größe egal

        var big = GifPlanner.First(new GifAttempt(1280, 720, 30), 25, AnimationFormat.Gif, false, target);
        Assert.True(GifPlanner.EstimateBytes(big, 25, AnimationFormat.Gif, false) <= target);

        // Zwischenvideo nur bei riesiger Schätzung kleiner (alle Versuche rechnen daraus)
        Assert.Equal(size, GifPlanner.ForIntermediate(size, 10, AnimationFormat.Gif, false, target));
        var huge = GifPlanner.ForIntermediate(new GifAttempt(2560, 1440, 30), 30, AnimationFormat.Gif, false, target);
        Assert.True(huge.Width < 2560);
        Assert.True(GifPlanner.EstimateBytes(huge, 30, AnimationFormat.Gif, false) > target);
    }

    [Fact]
    public void Boomerang_DropsTheFramesAtTheTurns()
    {
        Assert.Equal(30, GifPlanner.FrameCount(2, 15, false));
        Assert.Equal(58, GifPlanner.FrameCount(2, 15, true));
        Assert.Equal(2, GifPlanner.FrameCount(0.1, 15, true)); // zu kurz für hin und zurück
    }

    [Fact]
    public void GifIntermediate_ScalesRightAfterZoom_BeforeCutting()
    {
        var request = new GifRequest(
            "ffmpeg", "clip.mp4", "out.gif", new[] { R(10, 12), R(14, 15) }, 1920, 1080, 60, new GifOptions(), 20,
            Zooms: new[] { new ZoomKey { Time = 10.5, Zoom = 2, Transition = 0.5 } });
        var args = GifCommand.Intermediate(request, new GifAttempt(480, 270, 15), "z.mkv");
        var filter = args[args.ToList().IndexOf("-filter_complex") + 1];

        var zoom = filter.IndexOf("zoompan", StringComparison.Ordinal);
        var scale = filter.IndexOf("scale=480:270:flags=lanczos", StringComparison.Ordinal);
        var trim = filter.IndexOf("trim=start=", StringComparison.Ordinal);
        Assert.True(zoom >= 0 && zoom < scale && scale < trim, filter);
        Assert.Contains("concat=n=2", filter);
        Assert.EndsWith("[v];[v]fps=15:round=up[g]", filter); // genau das Bild zur Zeit, nicht das danach
        Assert.DoesNotContain("[0:a", filter); // kein Ton
        Assert.Contains("-an", args);
        Assert.Equal("ffv1", args[args.ToList().IndexOf("-c:v") + 1]);
        Assert.Equal("10", args[args.ToList().IndexOf("-ss") + 1]);
        Assert.Equal("5", args[args.ToList().IndexOf("-t") + 1]);
    }

    [Fact]
    public void GifIntermediate_Boomerang_ReversesWithoutTurnFrames()
    {
        var request = new GifRequest("ffmpeg", "clip.mp4", "out.gif", new[] { R(0, 2) }, 1920, 1080, 30, new GifOptions(Fps: 30, Boomerang: true), null);
        var args = GifCommand.Intermediate(request, new GifAttempt(480, 270, 30), "z.mkv");
        var filter = args[args.ToList().IndexOf("-filter_complex") + 1];
        Assert.Contains("trim=start_frame=1,reverse,trim=start_frame=1", filter);
        Assert.Contains("[v]fps=30:round=up[vb]", filter); // gleich viele Bilder wie das Video: trotzdem gleichmäßig
        Assert.Equal("[g]", args[args.ToList().IndexOf("-map") + 1]);
    }

    [Fact]
    public void GifEncode_PaletteAndLoopForever()
    {
        var source = new GifAttempt(480, 270, 15);
        var palette = GifCommand.Palette("z.mkv", source, source, "p.png");
        Assert.Contains("palettegen=max_colors=256:stats_mode=full", palette);

        var gif = GifCommand.Encode("z.mkv", "p.png", source, source, AnimationFormat.Gif, "out.gif");
        Assert.Contains("[0:v]null[x];[x][1:v]paletteuse=dither=sierra2_4a:diff_mode=rectangle[g]", gif);
        Assert.Equal("0", gif[gif.ToList().IndexOf("-loop") + 1]);

        // Kleinerer Versuch: aus dem Zwischenvideo runterrechnen, gröberes Raster
        var smaller = new GifAttempt(320, 180, 10, 128, true);
        Assert.Equal("fps=10,scale=320:180:flags=lanczos", GifCommand.Prep(smaller, source));
        Assert.Contains("palettegen=max_colors=128:stats_mode=full", string.Join(' ', GifCommand.Palette("z.mkv", smaller, source, "p.png")));
        Assert.Contains("dither=bayer:bayer_scale=3", string.Join(' ', GifCommand.Encode("z.mkv", "p.png", smaller, source, AnimationFormat.Gif, "o.gif")));

        // WebP: ohne Palette, spielt endlos (Standard wäre nur einmal)
        var webp = GifCommand.Encode("z.mkv", null, source, source, AnimationFormat.WebP, "out.webp");
        Assert.Contains("libwebp_anim", webp);
        Assert.Equal("0", webp[webp.ToList().IndexOf("-loop") + 1]);
        Assert.Equal("75", webp[webp.ToList().IndexOf("-q:v") + 1]);
        Assert.DoesNotContain("-vf", webp);
    }

    [Fact]
    public void StillCommand_TakesTheLastFrameBeforeThePosition()
    {
        var request = new StillRequest("ffmpeg", "clip.mp4", "bild.png", S(10.0017), 60, 1920, 1080);
        var args = GifArgs(StillCommand.Build(request, StillMethod.LastFrame, "bild.png"));
        Assert.Equal("9.9517", args.Value("-ss")); // 3 Bilder davor
        Assert.Contains("trim=end=0.0502,reverse,trim=end_frame=1,setpts=0.05/TB", args.Filter);
        Assert.EndsWith("format=rgb24[still]", args.Filter);
        Assert.Equal("png", args.Value("-c:v"));
        Assert.Equal("1", args.Value("-frames:v"));

        // Am Clip-Anfang nicht vor 0 springen
        var first = GifArgs(StillCommand.Build(request with { Position = S(0.01) }, StillMethod.LastFrame, "b.png"));
        Assert.Equal("0", first.Value("-ss"));

        // Auswege: halbe Sekunde davor, zuletzt einfach das Bild ab der Stelle
        Assert.Equal("9.5017", GifArgs(StillCommand.Build(request, StillMethod.WideWindow, "b.png")).Value("-ss"));
        var after = GifArgs(StillCommand.Build(request, StillMethod.FirstAfter, "b.png"));
        Assert.Equal("10.0017", after.Value("-ss"));
        Assert.Contains("trim=end_frame=1,setpts=0", after.Filter);

        // JPG
        var jpg = GifArgs(StillCommand.Build(request, StillMethod.LastFrame, "bild.jpg"));
        Assert.Equal("mjpeg", jpg.Value("-c:v"));
    }

    [Fact]
    public void StillCommand_OnlyObjectsVisibleAtThatMoment_AndZoom()
    {
        var overlays = new[]
        {
            new OverlayLayer("vorher.png", new PixelRect(0, 0, 100, 100), 0, 5),
            new OverlayLayer("jetzt.png", new PixelRect(10, 10, 100, 100), 8, 12),
        };
        var request = new StillRequest(
            "ffmpeg", "clip.mp4", "bild.png", S(10), 60, 1920, 1080, overlays, new[] { new ZoomKey { Time = 9, Zoom = 2, Transition = 0.5 } });
        var args = StillCommand.Build(request, StillMethod.LastFrame, "bild.png");
        Assert.Contains("jetzt.png", args);
        Assert.DoesNotContain("vorher.png", args);

        var filter = GifArgs(args).Filter;
        Assert.Contains("[f][1:v]overlay=10:10", filter);
        Assert.Contains("zoompan", filter);
        Assert.True(filter.IndexOf("overlay", StringComparison.Ordinal) < filter.IndexOf("zoompan", StringComparison.Ordinal));
    }

    [Fact]
    public void GifObject_StartedBeforeTheExport_KeepsRunningInsteadOfRestarting()
    {
        // GIF-Objekt mit 10 Bildern, 10 fps, ab 1 s. Export ab 3,25 s: dort zeigt die Vorschau Bild FrameAt(2,25) = 2.
        var anim = new GifAnimation("ordner", 10, 10);
        Assert.Equal(2, anim.FrameAt(2.25));

        var layer = new OverlayLayer("g_%04d.png", new PixelRect(0, 0, 50, 50), 1, 9, 0, 10, 10);
        var (frames, shift) = ExportCommand.GifSkip(layer, S(3.25));
        Assert.Equal(2, frames); // 22 Bilder, nach 2 Runden bleibt Bild 2
        Assert.Equal(0.05, shift, 6);

        var filter = ExportCommand.BuildFilter(
            new[] { R(3.25, 6) }, S(3.25), Array.Empty<TrackEdit>(), Exporter.FullQualityPlan(1080, 60), 1080, 60, new[] { layer });
        Assert.Contains("[1:v]trim=start_frame=2,setpts='max(0,PTS-STARTPTS-0.05/TB)'[g0]", filter);

        // Quelle um die übersprungenen Bilder länger
        var args = ExportCommand.OverlayInputArgs(new[] { layer }, S(3.25), 2.75, 60).ToList();
        Assert.Equal("3.95", args[args.IndexOf("-t") + 1]);

        // Startet das GIF erst im Export: wie bisher ab dem ersten Bild
        Assert.Equal(((long)0, 0.0), ExportCommand.GifSkip(layer, S(0.5)));
        var later = ExportCommand.BuildFilter(
            new[] { R(0.5, 6) }, S(0.5), Array.Empty<TrackEdit>(), Exporter.FullQualityPlan(1080, 60), 1080, 60, new[] { layer });
        Assert.Contains("[1:v]setpts=PTS-STARTPTS+0.5/TB[g0]", later);
    }

    [Fact]
    public void OutputPath_TakesTheExtension()
    {
        using var dir = new TempDir();
        var first = ExportCommand.OutputPath(dir.Path, "Replay 1.mp4", "GIF", ".gif");
        Assert.Equal("Replay 1 (GIF).gif", Path.GetFileName(first));
        File.WriteAllBytes(first, new byte[1]);
        Assert.Equal("Replay 1 (GIF 2).gif", Path.GetFileName(ExportCommand.OutputPath(dir.Path, "Replay 1.mp4", "GIF", ".gif")));
        Assert.EndsWith(".mp4", ExportCommand.OutputPath(dir.Path, "Replay 1.mp4", "Discord"));
    }

    [Fact]
    public void ExportTemp_RemovesOldFilesAndLeftOverWorkFolders()
    {
        using var dir = new TempDir();
        var now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        dir.File("alt.gif", now.AddDays(-3));
        dir.File("neu.png", now.AddHours(-1));
        dir.File("gif-1234/zwischen.mkv", now.AddDays(-3));
        Directory.SetLastWriteTimeUtc(Path.Combine(dir.Path, "gif-1234"), now.AddDays(-3));
        dir.File("objekte-5678/objekt0.png", now.AddHours(-2));
        Directory.SetLastWriteTimeUtc(Path.Combine(dir.Path, "objekte-5678"), now.AddDays(-5));

        Assert.Equal(2, ExportTemp.Cleanup(dir.Path, ExportTemp.MaxAge, now));
        Assert.False(File.Exists(Path.Combine(dir.Path, "alt.gif")));
        Assert.True(File.Exists(Path.Combine(dir.Path, "neu.png")));
        Assert.False(Directory.Exists(Path.Combine(dir.Path, "gif-1234")));
        Assert.True(Directory.Exists(Path.Combine(dir.Path, "objekte-5678"))); // Inhalt noch neu
        Assert.Equal(0, ExportTemp.Cleanup(Path.Combine(dir.Path, "fehlt"), ExportTemp.MaxAge, now));
    }

    [Fact]
    public void SnapshotSettings_DefaultsSurviveOldFilesAndOddValues()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "settings.json");

        // Alte Einstellungen ohne Eintrag: Standardwerte
        File.WriteAllText(path, "{\"Version\":1,\"Snapshots\":null}");
        var settings = new SettingsStore(path).Load();
        Assert.NotNull(settings.Snapshots);
        Assert.Equal(new GifOptions(480, 15, AnimationFormat.Gif, false), settings.Snapshots.ToOptions());
        Assert.Equal(".png", settings.Snapshots.StillExtension);

        // Gespeichert als Texte, unbekannte Werte fallen zurück
        settings.Snapshots.GifFormat = "webp";
        settings.Snapshots.StillFormat = "jpg";
        settings.Snapshots.GifFps = 500;
        new SettingsStore(path).Save(settings);
        var json = File.ReadAllText(path);
        Assert.Contains("\"GifFormat\": \"webp\"", json);
        var again = new SettingsStore(path).Load();
        Assert.Equal(AnimationFormat.WebP, again.Snapshots.Format);
        Assert.Equal(".webp", again.Snapshots.GifExtension);
        Assert.Equal(".jpg", again.Snapshots.StillExtension);
        Assert.Equal(15, again.Snapshots.ToOptions().Fps);

        again.Snapshots.GifFormat = "irgendwas";
        Assert.Equal(AnimationFormat.Gif, again.Snapshots.Format);
        Assert.NotNull(JsonSerializer.Deserialize<AppSettings>("{}")!.Snapshots);
    }

    private sealed record Args(IReadOnlyList<string> All)
    {
        public string Filter => Value("-filter_complex");

        public string Value(string key) => All[All.ToList().IndexOf(key) + 1];
    }

    private static Args GifArgs(IReadOnlyList<string> args) => new(args);
}

/// <summary>
/// GIF und Standbild mit echtem FFmpeg (nur wenn eins gefunden wird, siehe <see cref="RealFfmpegTests"/>).
/// Die Testvideos tragen in jedem Bild seine Nummer: links Nummer mod 16, rechts Nummer / 16 (je 16 Graustufen).
/// </summary>
public class GifAndStillRealFfmpegTests
{
    private static FfmpegPaths? Find() =>
        FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));

    private static string Inv(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static async Task Run(FfmpegPaths ffmpeg, params string[] args)
    {
        var r = await new ProcessRunner().RunAsync(ffmpeg.Ffmpeg, args, TimeSpan.FromSeconds(120));
        Assert.True(r.ExitCode == 0, r.StdErr);
    }

    /// <summary>Video, in dem jedes Bild seine Nummer trägt (bis 255).</summary>
    private static async Task<string> IndexVideo(FfmpegPaths ffmpeg, string dir, string rate, double seconds, string codec = "mpeg4")
    {
        var path = Path.Combine(dir, $"nummern-{rate.Replace('/', '_')}-{codec}.mp4");
        var encoder = codec == "x264"
            ? new[] { "-c:v", "libx264", "-preset", "veryfast", "-crf", "8", "-bf", "3", "-g", "90", "-pix_fmt", "yuv420p" }
            : new[] { "-c:v", "mpeg4", "-q:v", "2" };
        await Run(ffmpeg, new[]
        {
            "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i",
            $"color=c=black:s=320x180:r={rate}:d={Inv(seconds)},format=gray,geq=lum='if(lt(X\\,W/2)\\,mod(N\\,16)*16+8\\,floor(N/16)*16+8)'",
        }.Concat(encoder).Concat(new[] { "-y", path }).ToArray());
        return path;
    }

    /// <summary>Bildnummern aller Bilder einer Datei (PNG, GIF, WebP …), gelesen aus der Mitte beider Hälften.</summary>
    private static async Task<List<int>> FrameNumbers(FfmpegPaths ffmpeg, string file, string dir, int width, int height)
    {
        var raw = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".gray");
        await Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-i", file, "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "gray", "-y", raw);
        var bytes = File.ReadAllBytes(raw);
        var size = width * height;
        var result = new List<int>();
        for (var offset = 0; offset + size <= bytes.Length; offset += size)
        {
            var row = offset + (height / 2) * width;
            int Level(int x) => bytes[row + x] / 16;
            result.Add(Level(width * 3 / 4) * 16 + Level(width / 4));
        }

        return result;
    }

    [Theory]
    [InlineData("30", 30.0, "mpeg4")]
    [InlineData("60", 60.0, "mpeg4")]
    [InlineData("60000/1001", 60000 / 1001.0, "x264")]
    public async Task Still_IsExactlyTheFrameTheEditorShows(string rate, double fps, string codec)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await IndexVideo(ffmpeg, dir.Path, rate, 4, codec);
        var duration = TimeSpan.FromSeconds(4);
        var exporter = new StillExporter(new ProcessRunner());

        // Wie im Editor: Bild für Bild springen (landet 0,1 Bild hinter dem Bildanfang), aber auch beliebige Stellen
        var positions = new List<TimeSpan> { TimeSpan.Zero };
        var p = TimeSpan.Zero;
        for (var i = 0; i < 3; i++)
        {
            p = FrameStep.Next(p, fps, +1, duration);
            positions.Add(p);
        }

        positions.Add(FrameStep.Next(TimeSpan.FromSeconds(2), fps, 0, duration));
        positions.Add(TimeSpan.FromSeconds((Math.Floor(fps * 1.7) + 0.5) / fps));
        positions.Add(TimeSpan.FromSeconds((Math.Floor(fps * 2.5) + 0.97) / fps));
        positions.Add(TimeSpan.FromSeconds(3.99));

        foreach (var position in positions)
        {
            var output = Path.Combine(dir.Path, $"bild-{position.TotalMilliseconds:0}.png");
            var result = await exporter.RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, output, position, fps, 320, 180), CancellationToken.None);
            Assert.True(result.Success, result.Error);
            Assert.Equal(StillMethod.LastFrame, result.Method);
            Assert.False(File.Exists(Path.Combine(dir.Path, $"bild-{position.TotalMilliseconds:0}.part.png")));
            var expected = (int)FrameStep.Index(position, fps);
            Assert.Equal(new List<int> { expected }, await FrameNumbers(ffmpeg, output, dir.Path, 320, 180));
        }

        // JPG geht auch
        var jpg = Path.Combine(dir.Path, "bild.jpg");
        var jpgResult = await exporter.RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, jpg, positions[2], fps, 320, 180), CancellationToken.None);
        Assert.True(jpgResult.Success, jpgResult.Error);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, File.ReadAllBytes(jpg)[..2]);
    }

    [Fact]
    public async Task Still_HasTheObjectsOfThatMoment()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await IndexVideo(ffmpeg, dir.Path, "30", 3);
        var red = Path.Combine(dir.Path, "rot.png");
        await Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=red:s=40x40", "-frames:v", "1", "-y", red);
        var output = Path.Combine(dir.Path, "bild.png");
        var overlays = new[] { new OverlayLayer(red, new PixelRect(20, 20, 40, 40), 1, 2) };

        async Task<byte[]> PixelAt(TimeSpan position)
        {
            var result = await new StillExporter(new ProcessRunner()).RunAsync(
                new StillRequest(ffmpeg.Ffmpeg, video, output, position, 30, 320, 180, overlays), CancellationToken.None);
            Assert.True(result.Success, result.Error);
            var raw = Path.Combine(dir.Path, "p.rgb");
            await Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-i", output, "-vf", "crop=2:2:39:39", "-f", "rawvideo", "-pix_fmt", "rgb24", "-y", raw);
            return File.ReadAllBytes(raw)[..3];
        }

        var inside = await PixelAt(TimeSpan.FromSeconds(1.5));
        Assert.True(inside[0] > 200 && inside[1] < 60 && inside[2] < 60, string.Join(",", inside));
        var outside = await PixelAt(TimeSpan.FromSeconds(2.5));
        Assert.True(Math.Abs(outside[0] - outside[1]) < 12 && Math.Abs(outside[1] - outside[2]) < 12, "grau = kein Objekt: " + string.Join(",", outside));
    }

    [Fact]
    public async Task Gif_LoopsForever_LeavesOutCutParts_AndHasTheRightLength()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await IndexVideo(ffmpeg, dir.Path, "30", 4);

        // Stelle 1–3 s, davon 1,5–2 s rausgeschnitten → 1,5 s GIF mit 10 fps = 15 Bilder
        var kept = ClipSelection.KeptWithin(new[] { new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(1.5)), new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)) }, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        var output = Path.Combine(dir.Path, "stelle.gif");
        var steps = new List<ExportProgress>();
        var result = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, output, kept, 320, 180, 30, new GifOptions(320, 10), 20),
            new SyncProgress(steps),
            CancellationToken.None);
        Assert.True(result.Success, result.Error);
        Assert.Equal(1, result.Attempts);
        Assert.Equal(output, result.OutputPath);

        var bytes = File.ReadAllBytes(output);
        Assert.Equal("GIF89a", System.Text.Encoding.ASCII.GetString(bytes, 0, 6));
        var netscape = IndexOf(bytes, System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        Assert.True(netscape > 0, "Schleife fehlt");
        Assert.Equal(0, bytes[netscape + 13] | (bytes[netscape + 14] << 8)); // 0 = endlos

        // Bildverzögerungen (Hundertstelsekunden) ergeben die Länge
        var delays = Delays(bytes);
        Assert.Equal(15, delays.Count);
        Assert.Equal(150, delays.Sum());

        // Nur Bilder aus 1–1,5 s und 2–3 s (Nummern 30–44 und 60–89 bei 30 fps), nichts aus dem Schnitt
        var numbers = await FrameNumbers(ffmpeg, output, dir.Path, 320, 180);
        Assert.Equal(15, numbers.Count);
        Assert.All(numbers, n => Assert.True(n is >= 30 and < 45 or >= 60 and < 90, $"Bild {n}"));
        Assert.Equal(numbers.OrderBy(n => n), numbers);
        Assert.Contains(numbers, n => n >= 60);

        // Fortschritt läuft bis 100 %, Zwischendateien sind weg
        Assert.Equal(1, steps[^1].Fraction, 3);
        Assert.Empty(Directory.GetDirectories(dir.Path, "gif-*"));
    }

    [Fact]
    public async Task Gif_TooBig_GetsSmallerUntilItFits()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        // Rauschen lässt sich kaum packen: 640 px, 20 fps, 2 s wären mehrere MB
        var video = Path.Combine(dir.Path, "rauschen.mp4");
        await Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "nullsrc=s=640x360:r=30:d=2,geq=random(1)*255:128:128", "-c:v", "mpeg4", "-q:v", "3", "-y", video);
        var output = Path.Combine(dir.Path, "klein.gif");
        var limitMb = 0.6; // Ziel ≈ 0,57 MB
        var result = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, output, new[] { new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(2)) }, 640, 360, 30, new GifOptions(640, 20), limitMb),
            null,
            CancellationToken.None);

        Assert.True(File.Exists(output));
        Assert.True(result.Attempts > 1, $"Versuche {result.Attempts}");
        Assert.True(result.Attempt!.Fps < 20 || result.Attempt.Width < 640);
        if (result.Success)
        {
            Assert.True(new FileInfo(output).Length <= GifPlanner.TargetBytes(limitMb));
        }
        else
        {
            Assert.True(result.TooBig, result.Error);
        }
    }

    [Fact]
    public async Task WebP_IsAnimated_LoopsForever_Boomerang()
    {
        var ffmpeg = Find();
        if (ffmpeg == null || !await HasEncoder(ffmpeg, "libwebp_anim"))
        {
            return;
        }

        using var dir = new TempDir();
        var video = await IndexVideo(ffmpeg, dir.Path, "30", 2);
        var output = Path.Combine(dir.Path, "hin-und-zurueck.webp");
        var result = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, output, new[] { new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(1)) }, 320, 180, 30, new GifOptions(320, 10, AnimationFormat.WebP, Boomerang: true), 20),
            null,
            CancellationToken.None);
        Assert.True(result.Success, result.Error);

        var bytes = File.ReadAllBytes(output);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
        var anim = IndexOf(bytes, System.Text.Encoding.ASCII.GetBytes("ANIM"));
        Assert.True(anim > 0);
        Assert.Equal(0, bytes[anim + 12] | (bytes[anim + 13] << 8)); // endlos

        // 10 Bilder hin, 8 zurück (ohne die Wenden): 18
        Assert.Equal(18, CountOf(bytes, System.Text.Encoding.ASCII.GetBytes("ANMF")));
    }

    [Fact]
    public async Task GifBoomerang_PlaysBackWithoutDoubleFrames()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await IndexVideo(ffmpeg, dir.Path, "30", 2);
        var output = Path.Combine(dir.Path, "bumerang.gif");
        var result = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, output, new[] { new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(0.5)) }, 320, 180, 30, new GifOptions(320, 10, Boomerang: true), null),
            null,
            CancellationToken.None);
        Assert.True(result.Success, result.Error);

        // 5 Bilder (0, 3, 6, 9, 12), zurück ohne die Wenden: 9, 6, 3
        Assert.Equal(new List<int> { 0, 3, 6, 9, 12, 9, 6, 3 }, await FrameNumbers(ffmpeg, output, dir.Path, 320, 180));
    }

    [Fact]
    public async Task GifObject_StartedBeforeTheExport_ShowsTheSameFrameAsThePreview()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        // Objekt-GIF: 4 Bilder mit eigener Farbe (Grau 40, 100, 160, 220), 5 fps, Objekt ab 0,5 s
        var levels = new[] { 40, 100, 160, 220 };
        for (var i = 0; i < levels.Length; i++)
        {
            await Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", $"color=c=0x{levels[i]:x2}{levels[i]:x2}{levels[i]:x2}:s=60x60", "-frames:v", "1", "-y", Path.Combine(dir.Path, $"g_{i + 1:0000}.png"));
        }

        var anim = new GifAnimation(dir.Path, 5, 4);
        var layer = new OverlayLayer(Path.Combine(dir.Path, "g_%04d.png"), new PixelRect(100, 60, 60, 60), 0.5, 3.5, 0, 5, 4);
        var video = Path.Combine(dir.Path, "schwarz.mp4");
        await Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=320x180:r=30:d=4", "-c:v", "mpeg4", "-q:v", "2", "-y", video);

        // Export ab 1,9 s: Objekt läuft schon 1,4 s → Vorschau zeigt Bild FrameAt(1,4) = 3 (220), nicht wieder Bild 0
        var output = Path.Combine(dir.Path, "ab-mitte.mp4");
        var export = await new Exporter().RunAsync(
            new ExportRequest(ffmpeg.Ffmpeg, video, output, new[] { new TimeRange(TimeSpan.FromSeconds(1.9), TimeSpan.FromSeconds(3.5)) }, Array.Empty<TrackEdit>(), 180, 30, VideoEncoder.Cpu, null, new[] { layer }),
            null,
            CancellationToken.None);
        Assert.True(export.Success, export.Error);

        async Task<int> Gray(double t)
        {
            var raw = Path.Combine(dir.Path, $"p{t:0.00}.rgb");
            await Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-ss", Inv(t), "-i", output, "-vf", "crop=2:2:129:89", "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "-y", raw);
            return File.ReadAllBytes(raw)[0];
        }

        foreach (var t in new[] { 0.02, 0.15, 0.45, 0.85 })
        {
            var expected = levels[anim.FrameAt(1.9 + t - 0.5)];
            Assert.InRange(await Gray(t), expected - 12, expected + 12);
        }
    }

    private static async Task<bool> HasEncoder(FfmpegPaths ffmpeg, string name)
    {
        var r = await new ProcessRunner().RunAsync(ffmpeg.Ffmpeg, new[] { "-hide_banner", "-encoders" }, TimeSpan.FromSeconds(30));
        return r.StdOut.Contains(" " + name + " ", StringComparison.Ordinal);
    }

    private static List<int> Delays(byte[] gif)
    {
        var result = new List<int>();
        for (var i = 0; i + 5 < gif.Length; i++)
        {
            // Graphic Control Extension: 21 F9 04, dann Flags, Verzögerung (2 Bytes)
            if (gif[i] == 0x21 && gif[i + 1] == 0xF9 && gif[i + 2] == 0x04)
            {
                result.Add(gif[i + 4] | (gif[i + 5] << 8));
            }
        }

        return result;
    }

    private static int IndexOf(byte[] data, byte[] pattern)
    {
        for (var i = 0; i + pattern.Length <= data.Length; i++)
        {
            if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern))
            {
                return i;
            }
        }

        return -1;
    }

    private static int CountOf(byte[] data, byte[] pattern)
    {
        var count = 0;
        for (var i = 0; i + pattern.Length <= data.Length; i++)
        {
            if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Fortschritt sofort mitschreiben (Progress&lt;T&gt; meldet sich erst später auf einem anderen Thread).</summary>
    private sealed class SyncProgress(List<ExportProgress> steps) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => steps.Add(value);
    }
}

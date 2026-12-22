using System.ComponentModel;
using System.Globalization;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;
using ClipManager.Core.Media;
using ClipManager.Core.Settings;
using static ClipManager.Core.Tests.NumberedVideo;

namespace ClipManager.Core.Tests;

/// <summary>GIF und Standbild: Grenzen und Fehlerwege, ohne echtes FFmpeg.</summary>
public class GifAndStillEdgeTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static TimeRange R(double a, double b) => new(S(a), S(b));

    [Theory]
    [InlineData(30, 30.2)] // 10 s rausgeschnitten, Abspielkopf kurz dahinter
    [InlineData(60, 60.2)] // 40 s rausgeschnitten: länger als die Höchstlänge von 30 s
    [InlineData(60, 19.9)] // … und Abspielkopf kurz davor
    public void GifRange_NextToACut_IsStillFourSecondsAroundThePlayhead(double cutEnd, double playhead)
    {
        // Wie EditorView.OpenGif: Vorschlag rund um den Abspielkopf, dann an den Clip angepasst.
        var timeline = new EditTimeline(S(120));
        timeline.RemoveRange(S(20), S(cutEnd));
        var range = ClipSelection.Fit(
            ClipSelection.DefaultRange(S(playhead), timeline.KeptRanges, timeline.Speeds), timeline.In, timeline.Out, timeline.KeptRanges, timeline.Speeds);

        // Egal, wie lang der Schnitt daneben ist: der Abspielkopf liegt drin, und das GIF wird 4 s lang.
        var kept = ClipSelection.KeptWithin(timeline.KeptRanges, range.Start, range.End);
        Assert.InRange(S(playhead), range.Start, range.End);
        Assert.Equal(4, ClipSelection.OutputLength(kept, timeline.Speeds).TotalSeconds, 1);
    }

    [Fact]
    public async Task Gif_NothingLeftOrTooLong_IsRefusedBeforeAnythingIsWritten()
    {
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "Export");

        // Dieses FFmpeg gibt es nicht: Würde Clippy es doch starten, käme eine Ausnahme statt der Meldung.
        Task<GifResult> Try(IReadOnlyList<TimeRange> ranges, params SpeedRange[] speeds) => new GifExporter().RunAsync(
            new GifRequest(Path.Combine(dir.Path, "kein-ffmpeg"), "clip.mp4", Path.Combine(folder, "a.gif"), ranges, 320, 180, 60, new GifOptions(), 20, Speeds: speeds),
            null,
            CancellationToken.None);

        async Task Refused(string message, Task<GifResult> run)
        {
            var result = await run;
            Assert.False(result.Success);
            Assert.False(result.TooBig);
            Assert.Null(result.OutputPath);
            Assert.Contains(message, result.Error);
            Assert.False(Directory.Exists(folder));
        }

        await Refused("nichts übrig", Try(Array.Empty<TimeRange>()));
        await Refused("höchstens 30 Sekunden", Try(new[] { R(0, 20), R(30, 41) }));

        // Es zählt das fertige GIF: 10 s in Zeitlupe (0,25×) sind 40 s …
        await Refused("höchstens 30 Sekunden", Try(new[] { R(0, 10) }, SpeedRange.Create(R(0, 10), 0.25, 0, 0)));

        // … und 60 s im Zeitraffer (4×) nur 15 s, das geht los. Auch wenn FFmpeg nicht startet, bleibt nichts liegen.
        await Assert.ThrowsAsync<Win32Exception>(() => Try(new[] { R(0, 60) }, SpeedRange.Create(R(0, 60), 4, 0, 0)));
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    [Theory]
    [InlineData(1)] // Zwischenvideo
    [InlineData(2)] // Farbpalette
    [InlineData(3)] // GIF
    public async Task Gif_WhenFfmpegFailsHalfway_IsNeverCalledFinished(int step)
    {
        if (OperatingSystem.IsWindows())
        {
            return; // braucht ein kleines Shell-Skript als Ersatz für FFmpeg
        }

        // Platte voll beim 1., 2. oder 3. Schritt: FFmpeg hat dann schon eine halbe Datei geschrieben und meldet einen Fehler.
        using var dir = new TempDir();
        var fake = Path.Combine(dir.Path, "ffmpeg");
        File.WriteAllText(fake, $$"""
            #!/bin/sh
            for last; do :; done
            echo halb > "$last"
            echo x >> "$0.zaehler"
            n=0
            while read -r _; do n=$((n + 1)); done < "$0.zaehler"
            [ $n -lt {{step}} ] && exit 0
            echo 'No space left on device' >&2
            exit 1

            """);
        File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var output = Path.Combine(dir.Path, "Export", "a.gif");
        using var stop = new CancellationTokenSource(Patience);
        var result = await new GifExporter().RunAsync(
            new GifRequest(fake, "clip.mp4", output, new[] { R(0, 2) }, 320, 180, 60, new GifOptions(), 20), null, stop.Token);
        Assert.False(result.Success);
        Assert.False(result.TooBig);
        Assert.Equal("No space left on device", result.Error);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(output)!));
        Assert.Equal(step, File.ReadAllLines(fake + ".zaehler").Length); // danach ist Schluss
    }

    [Fact]
    public async Task Still_TriesOneWayAfterTheOther_AndNeverLeavesHalfAPicture()
    {
        using var dir = new TempDir();
        var output = Path.Combine(dir.Path, "neu", "bild.png");
        var request = new StillRequest("ffmpeg", "clip.mp4", output, S(10), 60, 320, 180);
        var seeks = new List<double>();
        var exporter = new StillExporter(new CallbackRunner(args =>
        {
            seeks.Add(double.Parse(args[args.ToList().IndexOf("-ss") + 1], CultureInfo.InvariantCulture));
            switch (seeks.Count)
            {
                case 1:
                    return new ProcessResult(0, "", ""); // meldet Erfolg, schreibt aber nichts
                case 2:
                    File.WriteAllText(args[^1], "halb");
                    return new ProcessResult(1, "", "kaputt");
                default:
                    File.WriteAllText(args[^1], "bild");
                    return new ProcessResult(0, "", "");
            }
        }));

        // Erst ganz kurz vor der Stelle lesen, dann jedes Mal weiter davor
        var result = await exporter.RunAsync(request, CancellationToken.None);
        Assert.Equal(3, seeks.Count);
        Assert.InRange(seeks[0], 9.8, 9.99);
        Assert.True(seeks[1] < seeks[0] && seeks[2] < seeks[1], string.Join(" ", seeks));
        Assert.Equal(new StillResult(true, output, null, StillMethod.Tail), result);
        Assert.Equal("bild", File.ReadAllText(output));

        // Klappt keiner: verständliche Meldung, und das Bild von vorher bleibt, wie es war
        var failed = await new StillExporter(new CallbackRunner(_ => new ProcessResult(0, "", ""))).RunAsync(request, CancellationToken.None);
        Assert.False(failed.Success);
        Assert.Equal("An dieser Stelle ist kein Bild im Video.", failed.Error);
        Assert.Equal("bild", File.ReadAllText(output));
        Assert.Equal(new[] { output }, Directory.GetFiles(Path.Combine(dir.Path, "neu")));
    }

    [Fact]
    public async Task Still_Cancelled_StopsAtOnce_ButAHangingFfmpegOnlyCostsOneWay()
    {
        using var dir = new TempDir();
        var request = new StillRequest("ffmpeg", "clip.mp4", Path.Combine(dir.Path, "bild.png"), S(10), 60, 320, 180);
        using var user = new CancellationTokenSource();
        var calls = 0;
        StillExporter Exporter(Action onCall) => new(new CallbackRunner(args =>
        {
            calls++;
            File.WriteAllText(args[^1], "halb");
            onCall();
            throw new OperationCanceledException(); // so meldet sich der ProcessRunner beim Abbrechen und nach der Zeitgrenze
        }));

        // Clip geschlossen: kein zweiter Weg, kein halbes Bild
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Exporter(user.Cancel).RunAsync(request, user.Token));
        Assert.Equal(1, calls);
        Assert.Empty(Directory.GetFiles(dir.Path));

        // Zeitgrenze: die anderen Wege kommen noch dran, dann eine Meldung statt einer Ausnahme
        calls = 0;
        var result = await Exporter(() => { }).RunAsync(request, CancellationToken.None);
        Assert.Equal(Enum.GetValues<StillMethod>().Length, calls);
        Assert.False(result.Success);
        Assert.Equal("FFmpeg hat zu lange gebraucht.", result.Error);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task ProcessRunner_Stop_ReturnsOnlyWhenTheProgramIsReallyGone()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // braucht "sleep", der Weg ist derselbe
        }

        // Nur beenden reicht nicht: bis das Programm weg ist, vergeht ein winziger Moment, in dem Windows seine Dateien
        // noch sperrt. Mehrmals, weil es einmal zufällig schnell genug sein könnte.
        for (var i = 0; i < 20; i++)
        {
            using var process = System.Diagnostics.Process.Start("/bin/sleep", "30");
            await ProcessRunner.StopAsync(process);
            Assert.True(process.HasExited, $"Durchgang {i + 1}: läuft noch");
        }
    }

    [Fact]
    public void Commands_AreTheSameOnAGermanWindows()
    {
        // Auf einem deutschen Windows heißt es "0,05". Rutscht so eine Zahl in die Befehlszeile, geht es nur dort schief
        // und nicht auf dem (englischen) Rechner, der die Tests laufen lässt.
        static List<string> Everything()
        {
            var ranges = new[] { R(1.25, 2.5), R(3.125, 4.75) };
            var speeds = new[] { SpeedRange.Create(R(1.5, 2.25), 0.35, 0.3, 0.15) };
            var zooms = new[] { new ZoomKey { Time = 1.6, Zoom = 1.75, X = 0.35, Y = 0.65, Transition = 0.45 } };
            var layers = new[]
            {
                new OverlayLayer("kreis.png", new PixelRect(10, 10, 50, 50), 1.35, 4.2, 12),
                new OverlayLayer("g_%04d.png", new PixelRect(60, 10, 50, 50), 0.45, 4.2, 0, 12.5, 7),
            };
            var gif = new GifRequest("ffmpeg", "clip.mp4", "a.gif", ranges, 1080, 1920, 59.94, new GifOptions(480, 12.5, Boomerang: true), 9.5, layers, zooms, speeds, "bt709");
            var size = GifPlanner.Initial(gif.Options, 1080, 1920, 59.94);
            var smaller = size with { Width = 320, Height = 568, Fps = 10.5 };
            var still = new StillRequest("ffmpeg", "clip.mp4", "a.png", S(1.7345), 59.94, 1080, 1920, layers, zooms, "bt709");
            return Enum.GetValues<StillMethod>().Select(m => StillCommand.Build(still, m, "a.png"))
                .Append(GifCommand.Intermediate(gif, size, "z.mkv"))
                .Append(GifCommand.Palette("z.mkv", smaller, size, "p.png"))
                .Append(GifCommand.Encode("z.mkv", "p.png", smaller, size, AnimationFormat.Gif, "a.gif"))
                .Append(GifCommand.Encode("z.mkv", null, smaller, size, AnimationFormat.WebP, "a.webp"))
                .Append(ExportCommand.Build(
                    "clip.mp4", "a.mp4", ranges, new[] { new TrackEdit(0, true, 0.85, Array.Empty<TimeRange>()) }, new ExportPlan(1500, 128, 720, 29.97, 1000, false),
                    VideoEncoder.Cpu, 1920, 59.94, layers, zooms, 1080, speeds))
                .Select(args => string.Join('\n', args))
                .Append(size.Describe())
                .ToList();
        }

        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var expected = Everything();
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("1,5", 1.5.ToString()); // sonst würde der Test nichts prüfen
            Assert.Equal(expected, Everything());
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("{}", 480, 15)]
    [InlineData("{\"GifWidth\":-5,\"GifFps\":0}", 480, 15)]
    [InlineData("{\"GifWidth\":100000,\"GifFps\":-1,\"GifFormat\":null,\"StillFormat\":null}", 480, 15)]
    [InlineData("{\"GifWidth\":0,\"GifFps\":50,\"KenntNurEineNeuereVersion\":{\"a\":1}}", 0, 50)]
    [InlineData("{\"GifWidth\":1,\"GifFps\":0.2}", 1, 0.2)]
    public void SnapshotSettings_OddEntries_StillGiveAGifFfmpegCanMake(string snapshots, int width, double fps)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(path, "{\"Version\":1,\"Snapshots\":" + snapshots + "}");
        var settings = new SettingsStore(path).Load().Snapshots;
        Assert.Equal(new GifOptions(width, fps, AnimationFormat.Gif, false), settings.ToOptions());
        Assert.Equal((".gif", ".png"), (settings.GifExtension, settings.StillExtension));

        // Hochkant-Video mit krummer Größe: immer gerade Zahlen, nie 0, nie größer oder schneller als das Video
        var size = GifPlanner.Initial(settings.ToOptions(), 1079, 1921, 30);
        Assert.Equal((0, 0), (size.Width % 2, size.Height % 2));
        Assert.InRange(size.Width, 2, 1079);
        Assert.InRange(size.Height, size.Width == 2 ? 2 : size.Width + 1, 1921);
        Assert.InRange(size.Fps, 1, 30);
    }
}

/// <summary>GIFs mit echtem FFmpeg (nur wenn eins gefunden wird).</summary>
public class GifEdgeRealFfmpegTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static TimeRange R(double a, double b) => new(S(a), S(b));

    /// <summary>Welches Videobild der Editor zeigt, wenn das GIF bei Bild 0, 1, 2 … ist.</summary>
    private static List<int> Shown(IReadOnlyList<TimeRange> kept, IReadOnlyList<SpeedRange> speeds, double gifFps, double sourceFps, int count)
    {
        // Ein Zehntel Millisekunde dazu: 1,0666… s ist als Zeitangabe schon gerundet und läge sonst knapp vor dem Bildanfang.
        var pieces = SpeedMap.Pieces(kept, speeds);
        var rounding = TimeSpan.FromMilliseconds(0.1);
        return Enumerable.Range(0, count).Select(k => (int)FrameStep.Index(ClipSelection.FromOutput(pieces, k / gifFps, false) + rounding, sourceFps)).ToList();
    }

    [Theory]
    [InlineData("nichts", "mp4")]
    [InlineData("Schnitt", "mp4")]
    [InlineData("Zoom", "mp4")]
    [InlineData("Zeitlupe", "mp4")]
    [InlineData("nichts", "mkv")]
    public async Task Gif_RunsSmoothly_EachFrameIsTheOneTheEditorShowsAtThatMoment(string edit, string container)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // 15 Bilder pro Sekunde (Standard) aus 60: jedes GIF-Bild muss genau 4 Videobilder weiter sein. 3, 5, 4 ruckelt.
        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "60", 3.5, container);
        var timeline = new EditTimeline(S(3.5));
        if (edit == "Schnitt")
        {
            timeline.RemoveRange(S(1.5), S(1.8));
        }
        else if (edit == "Zeitlupe")
        {
            timeline.SetSpeedRange(S(2), S(3), 0.5, 0, 0);
        }

        var kept = ClipSelection.KeptWithin(timeline.KeptRanges, S(1), S(3));
        var zooms = edit == "Zoom" ? new[] { new ZoomKey { Time = 1.2, Zoom = 1.5, Transition = 0.4 } } : null;
        var output = Path.Combine(dir.Path, "a.gif");
        using var stop = new CancellationTokenSource(Patience);
        var result = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, output, kept, 320, 180, 60, new GifOptions(320, 15), 20, null, zooms, timeline.Speeds), null, stop.Token);
        Assert.True(result.Success, result.Error);

        var numbers = await Numbers(ffmpeg, output, 320, 180);
        var planned = GifPlanner.FrameCount(ClipSelection.OutputLength(kept, timeline.Speeds).TotalSeconds, 15, false);
        Assert.InRange(numbers.Count, planned - 1, planned + 1);
        Assert.Equal(Shown(kept, timeline.Speeds, 15, 60, numbers.Count), numbers);
    }

    [Fact]
    public async Task Gif_WithEverythingAtOnce_HasTheRightFramesAndTheObjectWhereItBelongs()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Stelle 1–3,4 s mit Schnitt (1,5–1,8), Zeitlupe (2,2–3), Zoom auf 1,6 (ab 1,2) und einem grünen Kasten (1,9–2,8).
        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "60", 4);
        var green = Path.Combine(dir.Path, "grün.png");
        await Run(ffmpeg, "-f", "lavfi", "-i", "color=c=0x28C828:s=20x20,format=rgba", "-frames:v", "1", "-y", green);
        var timeline = new EditTimeline(S(4));
        timeline.RemoveRange(S(1.5), S(1.8));
        timeline.SetSpeedRange(S(2.2), S(3), 0.5, 0.2, 0.2);
        var kept = ClipSelection.KeptWithin(timeline.KeptRanges, S(1), S(3.4));
        var output = Path.Combine(dir.Path, "alles.gif");
        using var stop = new CancellationTokenSource(Patience);
        var request = new GifRequest(
            ffmpeg.Ffmpeg, video, output, kept, 320, 180, 60, new GifOptions(320, 10), 20,
            new[] { new OverlayLayer(green, new PixelRect(150, 60, 20, 20), 1.9, 2.8) },
            new[] { new ZoomKey { Time = 1.2, Zoom = 1.6, Transition = 0.4 } },
            timeline.Speeds);
        var result = await new GifExporter().RunAsync(request, null, stop.Token);
        Assert.True(result.Success, result.Error);

        // Anzahl: die Zeitlupe macht das GIF länger als die 2,1 s im Original
        var planned = GifPlanner.FrameCount(request.Duration.TotalSeconds, 10, false);
        Assert.True(planned > 26, $"{planned}");
        var frames = await Frames(ffmpeg, output, 320, 180, "rgb24");
        Assert.InRange(frames.Count, planned - 1, planned + 1);

        var pieces = SpeedMap.Pieces(kept, timeline.Speeds);
        var shown = Shown(kept, timeline.Speeds, 10, 60, frames.Count);
        for (var k = 0; k < frames.Count; k++)
        {
            var number = NumberOf(frames[k], 320, 180);
            Assert.True(Math.Abs(number - shown[k]) <= 1, $"GIF-Bild {k}: Videobild {number} statt {shown[k]}");

            // Kasten: nur in seiner Zeit (Original), und mit 1,6-fachem Zoom weiter oben als ohne (Zeile 60 → 42)
            var t = ClipSelection.FromOutput(pieces, k / 10.0, false).TotalSeconds;
            if (Math.Abs(t - 1.9) > 0.04 && Math.Abs(t - 2.8) > 0.04)
            {
                var (r, g, b) = Pixel(frames[k], 320, 160, 47);
                Assert.True((g > 150 && r < 110 && b < 110) == (t is > 1.9 and < 2.8), $"GIF-Bild {k} ({t:0.00} s): Farbe {r},{g},{b}");
            }
        }
    }

    [Theory]
    [InlineData(5, 0.4, 0)] // Objekt beginnt genau auf einem GIF-Bild
    [InlineData(10, 0.25, 0)] // … und genau dazwischen
    [InlineData(5, 0.5, 1.85)] // Export beginnt mitten im Objekt und mitten in einem GIF-Bild
    public async Task GifObject_ShowsAlwaysTheSameFrameAsThePreview(double gifFps, double start, double from)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // GIF-Objekt mit 5 Graustufen (30, 80 … 230) auf schwarzem Video. Jedes Bild im Export wird mit der Vorschau verglichen.
        using var dir = new TempDir();
        await Run(ffmpeg, "-f", "lavfi", "-i", "color=c=black:s=60x60:r=5:d=1,format=gray,geq=lum='30+50*N'", "-start_number", "1", "-y", Path.Combine(dir.Path, "g_%04d.png"));
        var video = Path.Combine(dir.Path, "schwarz.mp4");
        await Run(ffmpeg, "-f", "lavfi", "-i", "color=c=black:s=320x180:r=60:d=4", "-c:v", "mpeg4", "-q:v", "2", "-y", video);
        var layer = new OverlayLayer(Path.Combine(dir.Path, "g_%04d.png"), new PixelRect(100, 60, 60, 60), start, 5, 0, gifFps, 5);
        var output = Path.Combine(dir.Path, "a.mp4");
        using var stop = new CancellationTokenSource(Patience);
        var export = await new Exporter().RunAsync(
            new ExportRequest(ffmpeg.Ffmpeg, video, output, new[] { R(from, 3.9) }, Array.Empty<TrackEdit>(), 180, 60, VideoEncoder.Cpu, null, new[] { layer }), null, stop.Token);
        Assert.True(export.Success, export.Error);

        var preview = new GifAnimation(dir.Path, gifFps, 5);
        var frames = await Frames(ffmpeg, output, 320, 180, "gray");
        Assert.InRange(frames.Count, (3.9 - from) * 60 - 2, (3.9 - from) * 60 + 2);
        var wrong = new List<string>();
        for (var i = 0; i < frames.Count; i++)
        {
            // Direkt am Bildwechsel (ein Videobild davor und danach) darf es das eine oder das andere sein.
            var t = from + i / 60.0 - start;
            var (before, now, after) = (preview.FrameAt(t - 1 / 60.0), preview.FrameAt(t), preview.FrameAt(t + 1 / 60.0));
            if (t < 0.02 || before != now || now != after)
            {
                continue;
            }

            var shown = (int)Math.Round((frames[i][90 * 320 + 130] - 30) / 50.0);
            if (shown != now)
            {
                wrong.Add($"{t:0.00} s: {shown} statt {now}");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} Bilder falsch, z.B. {string.Join("; ", wrong.Take(5))}");
    }

    [Theory]
    [InlineData(272, 480, 480, 272, 480)] // hochkant, "Breite 480" ist breiter als das Video
    [InlineData(271, 481, 160, 160, 284)] // hochkant mit krummer Größe
    [InlineData(271, 481, 0, 270, 480)]
    public async Task Gif_PortraitAndOddSizes_WithAndWithoutZoom(int width, int height, int gifWidth, int expectedWidth, int expectedHeight)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "30", 1.5, size: $"{width}x{height}");
        using var stop = new CancellationTokenSource(Patience);
        foreach (var zooms in new[] { null, new[] { new ZoomKey { Time = 0, Zoom = 1.5, Transition = 0 } } })
        {
            var output = Path.Combine(dir.Path, "a.gif");
            var result = await new GifExporter().RunAsync(
                new GifRequest(ffmpeg.Ffmpeg, video, output, new[] { R(0.5, 1) }, width, height, 30, new GifOptions(gifWidth, 10), 20, null, zooms), null, stop.Token);
            Assert.True(result.Success, result.Error);

            // Breite und Höhe stehen im Kopf der Datei
            var head = File.ReadAllBytes(output);
            Assert.Equal((expectedWidth, expectedHeight), (head[6] | (head[7] << 8), head[8] | (head[9] << 8)));
            Assert.Equal(new List<int> { 15, 18, 21, 24, 27 }, await Numbers(ffmpeg, output, expectedWidth, expectedHeight));
        }
    }

    [Fact]
    public async Task Gif_TinyPiecesAndTheVeryEndOfTheClip()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "30", 4); // Bilder 0–119, das letzte beginnt bei 3,967 s
        using var stop = new CancellationTokenSource(Patience);
        async Task<GifResult> Make(string name, params TimeRange[] kept) => await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, Path.Combine(dir.Path, name), kept, 320, 180, 30, new GifOptions(320, 10), 20), null, stop.Token);
        async Task<List<int>> Content(params TimeRange[] kept)
        {
            var result = await Make("a.gif", kept);
            Assert.True(result.Success, result.Error);
            return await Numbers(ffmpeg, result.OutputPath!, 320, 180);
        }

        // Nur ein einziges Bild
        Assert.Equal(new List<int> { 30 }, await Content(R(1, 1.034)));

        // Ganz am Ende, auch etwas darüber hinaus (Ton länger als Bild): bis zum letzten Bild
        Assert.Equal(new List<int> { 105, 108, 111, 114, 117 }, await Content(R(3.5, 4)));
        Assert.Equal(new List<int> { 111, 114, 117 }, await Content(R(3.7, 4.2)));

        // Winziger Rest zwischen zwei Schnitten, in dem gar kein Bild beginnt: fällt einfach weg
        Assert.Equal(new List<int> { 30, 33, 36, 90, 93, 96 }, await Content(R(1, 1.3), R(2.005, 2.02), R(3, 3.3)));

        // Hinter dem letzten Bild: sauber gescheitert, keine leere Datei und keine Reste
        var behind = await Make("leer.gif", R(3.98, 4.5));
        Assert.False(behind.Success);
        Assert.False(behind.TooBig);
        Assert.Equal("An dieser Stelle ist kein Bild im Video.", behind.Error);
        Assert.False(File.Exists(Path.Combine(dir.Path, "leer.gif")));
        Assert.Empty(Directory.GetDirectories(dir.Path));
    }

    [Theory]
    [InlineData(0)] // beim Zwischenvideo
    [InlineData(0.75)] // beim GIF selbst
    public async Task Gif_Cancelled_CleansUp_AndCanBeRepeatedAtOnce(double after)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await Colorful(ffmpeg, dir.Path);
        var output = Path.Combine(dir.Path, "a.gif");
        var request = new GifRequest(ffmpeg.Ffmpeg, video, output, new[] { R(0, 4) }, 640, 360, 60, new GifOptions(480, 20), 20);
        await CancelAsync<GifProgress>(dir.Path, p => p.Fraction > after, (progress, ct) => new GifExporter().RunAsync(request, progress, ct));
        Assert.Equal(new[] { video }, Directory.GetFileSystemEntries(dir.Path));

        // Gleich nochmal unter demselben Namen: läuft durch
        using var stop = new CancellationTokenSource(Patience);
        var again = await new GifExporter().RunAsync(request with { Ranges = new[] { R(0, 0.5) } }, null, stop.Token);
        Assert.True(again.Success, again.Error);
        Assert.Equal(new[] { output, video }, Directory.GetFileSystemEntries(dir.Path).Order());
    }

    [Fact]
    public async Task Gif_ThatCanNeverFit_StopsWithAMessage_AndKeepsTheFile()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Rauschen lässt sich nicht packen: selbst die kleinste Größe (160 px, 10 fps, 128 Farben) liegt weit über 20 KB.
        using var dir = new TempDir();
        var video = Path.Combine(dir.Path, "rauschen.mp4");
        await Run(ffmpeg, "-f", "lavfi", "-i", "nullsrc=s=320x180:r=30:d=1,geq=random(1)*255:128:128", "-c:v", "mpeg4", "-q:v", "3", "-y", video);
        var output = Path.Combine(dir.Path, "a.gif");
        using var stop = new CancellationTokenSource(Patience);
        var result = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, output, new[] { R(0, 1) }, 320, 180, 30, new GifOptions(320, 20), 0.02), null, stop.Token);

        Assert.False(result.Success);
        Assert.True(result.TooBig);
        Assert.InRange(result.Attempts, 1, GifPlanner.MaxAttempts);
        Assert.Contains("kürzere Stelle", result.Error);

        // Speichern geht trotzdem: die Datei liegt da, so klein wie möglich
        Assert.Equal(output, result.OutputPath);
        Assert.Equal(result.Bytes, new FileInfo(output).Length);
        Assert.True(result.Bytes > GifPlanner.TargetBytes(0.02));
        Assert.Equal((GifPlanner.MinWidth, GifPlanner.MinFps, 128), (result.Attempt!.Width, result.Attempt.Fps, result.Attempt.Colors));
        Assert.Empty(Directory.GetDirectories(dir.Path));
    }
}

/// <summary>Standbild und Video-Export mit echtem FFmpeg (nur wenn eins gefunden wird).</summary>
public class StillAndExportEdgeRealFfmpegTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static TimeRange R(double a, double b) => new(S(a), S(b));

    [Theory]
    [InlineData("60", 60)]
    [InlineData("144", 144)]
    public async Task Still_FromAnMkv_IsTheFrameTheEditorShows(string rate, double fps)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // MKV (Standard bei OBS) merkt sich Zeiten nur auf Tausendstel genau, der Bildanfang liegt also etwas daneben.
        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, rate, 0.9, "mkv");
        var exporter = new StillExporter(new ProcessRunner());
        using var stop = new CancellationTokenSource(Patience);
        var shown = new List<int>();
        var expected = new[] { 0, 1, 2, 23, 24, 26, 41, 44, 50, 52 };
        foreach (var number in expected)
        {
            // Wie beim Bild-für-Bild-Springen: ein Zehntel Bild hinter dem Bildanfang
            var position = FrameStep.Next(S((number + 0.5) / fps), fps, 0, S(0.9));
            var output = Path.Combine(dir.Path, $"bild{number}.png");
            var result = await exporter.RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, output, position, fps, 320, 180), stop.Token);
            Assert.True(result.Success, result.Error);
            shown.AddRange(await Numbers(ffmpeg, output, 320, 180));
        }

        Assert.Equal(expected, shown);
    }

    [Fact]
    public async Task Still_WhereThePictureStandsStillForAWhile_IsTheOneOnScreen()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Schwankende Bildrate: Bild 30 (ab 1,0 s) bleibt stehen, bis bei 3,1 s Bild 93 kommt.
        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "30", 4, select: "lte(n,30)+gte(n,93)");
        var exporter = new StillExporter(new ProcessRunner());
        using var stop = new CancellationTokenSource(Patience);
        async Task<int> At(double position)
        {
            var output = Path.Combine(dir.Path, "bild.png");
            var result = await exporter.RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, output, S(position), 20, 320, 180), stop.Token);
            Assert.True(result.Success, result.Error);
            return (await Numbers(ffmpeg, output, 320, 180)).Single();
        }

        Assert.Equal(30, await At(1.02));
        Assert.Equal(30, await At(2));
        Assert.Equal(93, await At(3.12));
        Assert.Equal(30, await At(2.9)); // gleich kommt das nächste, zu sehen ist aber noch das alte

        // Auch wenn das Stück davor erst mitten in einer Lücke anfängt
        var gaps = await Create(ffmpeg, dir.Path, "30", 8, select: "lte(n,20)+eq(n,120)+gte(n,220)");
        var still = Path.Combine(dir.Path, "luecke.png");
        Assert.True((await exporter.RunAsync(new StillRequest(ffmpeg.Ffmpeg, gaps, still, S(7.2), 20, 320, 180), stop.Token)).Success);
        Assert.Equal(120, (await Numbers(ffmpeg, still, 320, 180)).Single());
    }

    [Fact]
    public async Task Still_AtTheVeryStart_WhenTheSoundBeginsFirst_IsTheFirstFrame()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Manche Programme lassen das Bild etwas nach dem Ton beginnen (hier 0,15 s). Am Clip-Anfang ist trotzdem schon
        // das erste Bild zu sehen, nicht "kein Bild im Video".
        using var dir = new TempDir();
        var numbers = await Create(ffmpeg, dir.Path, "30", 1);
        var video = Path.Combine(dir.Path, "spät.mp4");
        await Run(ffmpeg, "-itsoffset", "0.15", "-i", numbers, "-f", "lavfi", "-i", "sine=d=1.15", "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", "aac", "-y", video);
        using var stop = new CancellationTokenSource(Patience);
        foreach (var (position, expected) in new[] { (0.0, 0), (0.1, 0), (0.21, 1) })
        {
            var output = Path.Combine(dir.Path, "bild.png");
            var result = await new StillExporter(new ProcessRunner()).RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, output, S(position), 30, 320, 180), stop.Token);
            Assert.True(result.Success, result.Error);
            Assert.Equal(new List<int> { expected }, await Numbers(ffmpeg, output, 320, 180));
        }
    }

    [Fact]
    public async Task Zoom_ShowsTheSamePartOfThePicture_InStillGifAndVideo()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Verlauf nach rechts und nach unten heller: an vier Punkten lässt sich ablesen, welcher Ausschnitt zu sehen ist.
        using var dir = new TempDir();
        var video = Path.Combine(dir.Path, "verlauf.mp4");
        await Run(ffmpeg, "-f", "lavfi", "-i", "color=c=black:s=640x360:r=30:d=4,format=gray,geq=lum='10+160*X/W+75*Y/H'", "-c:v", "libx264", "-preset", "ultrafast", "-qp", "0", "-pix_fmt", "yuv420p", "-y", video);
        var zooms = new[]
        {
            new ZoomKey { Time = 1, Zoom = 2.5, X = 0.7, Y = 0.3, Transition = 1 },
            new ZoomKey { Time = 2.5, Zoom = 1.5, X = 0.3, Y = 0.7, Transition = 0.6, Motion = ZoomMotion.Linear },
        };

        void Check(byte[] frame, double t, string what)
        {
            var view = ZoomPath.At(zooms, t);
            var (left, top) = view.Corner;
            foreach (var (x, y) in new[] { (80, 45), (560, 45), (80, 315), (560, 315) })
            {
                var expected = 10 + 160 * (left + view.Size * (x + 0.5) / 640) + 75 * (top + view.Size * (y + 0.5) / 360);
                var actual = frame[y * 640 + x];
                Assert.True(Math.Abs(actual - expected) <= 4, $"{what} bei {t:0.000} s, Punkt {x},{y}: {actual} statt {expected:0.0}");
            }
        }

        // Standbild: erstes Bild, in beiden Fahrten, dazwischen und letztes Bild
        var exporter = new StillExporter(new ProcessRunner());
        using var stop = new CancellationTokenSource(Patience);
        foreach (var number in new[] { 0, 33, 45, 50, 66, 80, 119 })
        {
            var png = Path.Combine(dir.Path, $"{number}.png");
            var position = FrameStep.Next(S((number + 0.5) / 30), 30, 0, S(4));
            var still = await exporter.RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, png, position, 30, 640, 360, null, zooms), stop.Token);
            Assert.True(still.Success, still.Error);
            Assert.Equal(StillMethod.LastFrame, still.Method);
            Check((await Frames(ffmpeg, png, 640, 360, "gray"))[0], number / 30.0, "Standbild");
        }

        // Video und GIF beginnen erst bei 0,7 s: die Fahrten müssen trotzdem zur selben Zeit kommen
        var mp4 = Path.Combine(dir.Path, "a.mp4");
        var export = await new Exporter().RunAsync(
            new ExportRequest(ffmpeg.Ffmpeg, video, mp4, new[] { R(0.7, 3.7) }, Array.Empty<TrackEdit>(), 360, 30, VideoEncoder.Cpu, null, null, zooms, 640), null, stop.Token);
        Assert.True(export.Success, export.Error);
        var frames = await Frames(ffmpeg, mp4, 640, 360, "gray");
        Assert.InRange(frames.Count, 89, 91);
        for (var i = 0; i < frames.Count; i++)
        {
            Check(frames[i], 0.7 + i / 30.0, "Video");
        }

        var gif = Path.Combine(dir.Path, "a.gif");
        var made = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, gif, new[] { R(0.7, 3.7) }, 640, 360, 30, new GifOptions(640, 10), 20, null, zooms), null, stop.Token);
        Assert.True(made.Success, made.Error);
        frames = await Frames(ffmpeg, gif, 640, 360, "gray");
        Assert.InRange(frames.Count, 29, 31);
        for (var i = 0; i < frames.Count; i++)
        {
            Check(frames[i], 0.7 + i / 10.0, "GIF");
        }
    }

    [Theory]
    [InlineData("nichts", "mp4")]
    [InlineData("Schnitt", "mp4")]
    [InlineData("Zoom", "mp4")]
    [InlineData("nichts", "mkv")]
    [InlineData("Zeitraffer", "mp4")]
    public async Task Export_ThatLeavesOutEveryOtherFrame_RunsSmoothly(string edit, string container)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Knappes Discord-Limit: Clippy macht aus 60 Bildern pro Sekunde 30. Zeitraffer (2×, ab 1,5 s): 60 bleiben, laufen
        // aber doppelt so schnell. Beide Male muss genau jedes zweite Bild übrig bleiben, immer im selben Abstand. 1, 2, 3 ruckelt.
        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "60", 3.5, container);
        var kept = edit == "Schnitt" ? new[] { R(1, 1.5), R(1.8, 3.2) } : new[] { R(1, 3.2) };
        var zooms = edit == "Zoom" ? new[] { new ZoomKey { Time = 1.2, Zoom = 1.5, Transition = 0.4 } } : null;
        var fast = edit == "Zeitraffer" ? new[] { SpeedRange.Create(R(1.5, 3.2), 2, 0, 0) } : null;
        var output = Path.Combine(dir.Path, "a.mp4");
        using var stop = new CancellationTokenSource(Patience);
        var request = new ExportRequest(
            ffmpeg.Ffmpeg, video, output, kept, Array.Empty<TrackEdit>(), 180, 60, VideoEncoder.Cpu, fast == null ? 0.3 : null, null, zooms, 320, fast);
        var export = await new Exporter().RunAsync(request, null, stop.Token);
        Assert.True(export.Success, export.Error);
        Assert.Equal(fast == null ? 30 : 60, export.Plan!.Fps);

        var numbers = await Numbers(ffmpeg, output, 320, 180);
        var planned = request.OutputDuration.TotalSeconds * export.Plan.Fps;
        Assert.InRange(numbers.Count, planned - 1.5, planned + 1.5);
        var steps = numbers.Zip(numbers.Skip(1), (first, second) => second - first).ToList();
        if (edit == "Schnitt")
        {
            Assert.Single(steps, step => step > 15); // der Sprung über den Schnitt (18 Bilder)
            steps.RemoveAll(step => step > 15);
        }
        else if (fast != null)
        {
            steps.RemoveRange(0, 31); // die halbe Sekunde davor läuft normal
        }

        Assert.True(steps.All(step => step == 2), string.Join(" ", steps));
    }

    [Theory]
    [InlineData(0.998)] // genau zwischen zwei Bildern
    [InlineData(1.007)]
    public async Task Export_WithZoom_FromAnMkv_StartingBetweenTwoFrames_ShowsEveryFrameOnce(double start)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Volle Qualität, 60 Bilder pro Sekunde rein und raus: kein Bild doppelt, keins fehlt. MKV rundet die Bildzeiten,
        // und mit AAC-Ton beginnen Bild und Ton wie bei echten Aufnahmen nicht genau zugleich.
        using var dir = new TempDir();
        var numbered = await Create(ffmpeg, dir.Path, "60", 3.2);
        var video = Path.Combine(dir.Path, "ton.mkv");
        await Run(ffmpeg, "-i", numbered, "-f", "lavfi", "-i", "sine=d=3.2", "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", "aac", "-y", video);
        var output = Path.Combine(dir.Path, "a.mp4");
        using var stop = new CancellationTokenSource(Patience);
        var export = await new Exporter().RunAsync(
            new ExportRequest(
                ffmpeg.Ffmpeg, video, output, new[] { R(start, 3) }, Array.Empty<TrackEdit>(), 180, 60, VideoEncoder.Cpu, null,
                null, new[] { new ZoomKey { Time = 1.2, Zoom = 1.5, Transition = 0.4 } }, 320),
            null,
            stop.Token);
        Assert.True(export.Success, export.Error);
        var numbers = await Numbers(ffmpeg, output, 320, 180);
        Assert.InRange(numbers.Count, 118, 122);

        // Das allererste Bild darf kurz stehen (der Clip beginnt ja mittendrin)
        var steps = numbers.Zip(numbers.Skip(1), (first, second) => second - first).Skip(1).ToList();
        Assert.True(steps.All(step => step == 1), string.Join(" ", steps));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.6)] // Discord: zusätzlich nur 30 Bilder pro Sekunde
    public async Task Export_WithCutsZoomSlowAndFast_KeepsSoundAndPictureTogether(double? limitMb)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        // Jede Sekunde (0,5 / 1,5 … 5,5) ein Blitz und gleichzeitig ein Piep, je 0,1 s
        using var dir = new TempDir();
        var video = Path.Combine(dir.Path, "blitz.mp4");
        await Run(
            ffmpeg,
            "-f", "lavfi", "-i", "color=c=black:s=320x180:r=60:d=6,format=gray,geq=lum='if(lt(mod(T+0.5\\,1)\\,0.0999)\\,235\\,16)'",
            "-f", "lavfi", "-i", "aevalsrc='if(lt(mod(t+0.5\\,1)\\,0.1)\\,0.8*sin(2*PI*1000*t)\\,0)':s=48000:d=6",
            "-c:v", "mpeg4", "-q:v", "2", "-c:a", "aac", "-b:a", "192k", "-y", video);

        // Drei Schnitte, eine Zeitlupe (0,25×), ein Zeitraffer (2×), beide mit weichem Übergang, und ein Zoom
        var timeline = new EditTimeline(S(6));
        timeline.RemoveRange(S(0.8), S(1.1));
        timeline.RemoveRange(S(2.1), S(2.3));
        timeline.RemoveRange(S(4.7), S(5.1));
        timeline.SetSpeedRange(S(2.65), S(3.4), 0.25);
        timeline.SetSpeedRange(S(3.65), S(4.4), 2);
        var output = Path.Combine(dir.Path, "a.mp4");
        var request = new ExportRequest(
            ffmpeg.Ffmpeg, video, output, timeline.KeptRanges, new[] { new TrackEdit(0, true, 1, Array.Empty<TimeRange>()) }, 180, 60, VideoEncoder.Cpu, limitMb,
            null, new[] { new ZoomKey { Time = 1.2, Zoom = 2, Transition = 0.4 } }, 320, timeline.Speeds);
        using var stop = new CancellationTokenSource(Patience);
        var export = await new Exporter().RunAsync(request, null, stop.Token);
        Assert.True(export.Success, export.Error);
        var fps = export.Plan!.Fps;
        Assert.Equal(limitMb == null ? 60 : 30, fps);

        var picture = (await Frames(ffmpeg, output, 320, 180, "gray")).Select(f => f[90 * 320 + 160] > 128).ToList();
        var raw = Path.Combine(dir.Path, "ton.raw");
        await Run(ffmpeg, "-i", output, "-map", "0:a:0", "-ac", "1", "-ar", "8000", "-f", "s16le", "-y", raw);
        var bytes = File.ReadAllBytes(raw);
        var sound = Enumerable.Range(0, bytes.Length / 2).Select(i => Math.Abs((int)BitConverter.ToInt16(bytes, i * 2)) > 4000).ToList();

        // Bild und Ton sind genauso lang, wie Clippy anzeigt (auch keine Minuten hinten dran)
        var length = request.OutputDuration.TotalSeconds;
        Assert.InRange(picture.Count / fps, length - 0.06, length + 0.06);
        Assert.InRange(sound.Count / 8000.0, length - 0.06, length + 0.06);

        // Und jeder Blitz und jeder Piep kommt da, wo die Zeitleiste ihn hinrechnet
        var pieces = SpeedMap.Pieces(timeline.KeptRanges, timeline.Speeds);
        var expected = Enumerable.Range(0, 6).Select(i => SpeedMap.ToOutput(pieces, S(i + 0.5)).TotalSeconds).ToList();
        void Same(string what, List<double> starts)
        {
            Assert.True(
                starts.Count == 6 && starts.Zip(expected).All(p => Math.Abs(p.First - p.Second) < 0.05),
                $"{what}: {string.Join(" ", starts.Select(Inv))}, soll {string.Join(" ", expected.Select(Inv))}");
        }

        Same("Blitz", Starts(picture, fps, 1));
        Same("Piep", Starts(sound, 8000, 1600)); // 0,2 s Stille davor, ein Ton schwingt ja ständig durch 0

        static List<double> Starts(List<bool> on, double perSecond, int quiet)
        {
            var result = new List<double>();
            var since = quiet;
            for (var i = 0; i < on.Count; i++)
            {
                if (on[i] && since >= quiet)
                {
                    result.Add(i / perSecond);
                }

                since = on[i] ? 0 : since + 1;
            }

            return result;
        }
    }

    [Fact]
    public async Task Export_WithZoom_FromAVideoWithChangingFrameRate_StaysInTime()
    {
        var ffmpeg = Find();
        if (ffmpeg?.Ffprobe == null)
        {
            return;
        }

        // 1 s mit 60 Bildern pro Sekunde, danach nur noch jedes 4. Bild: im Schnitt 27 pro Sekunde. Der Zoom zählt Bilder,
        // nicht Zeit. Ohne feste Bildrate davor liefe das Video erst zu langsam und dann zu schnell.
        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "60", 4, select: "lt(n,60)+not(mod(n,4))");
        var info = await new MediaInfoReader(new ProcessRunner()).ReadAsync(ffmpeg.Ffprobe, video);
        Assert.InRange(info!.Fps, 20, 40);

        var output = Path.Combine(dir.Path, "a.mp4");
        using var stop = new CancellationTokenSource(Patience);
        var export = await new Exporter().RunAsync(
            new ExportRequest(
                ffmpeg.Ffmpeg, video, output, new[] { R(0.2, 3.8) }, Array.Empty<TrackEdit>(), 180, info.Fps, VideoEncoder.Cpu, null,
                null, new[] { new ZoomKey { Time = 0.5, Zoom = 1.3, Transition = 0.4 } }, 320),
            null,
            stop.Token);
        Assert.True(export.Success, export.Error);

        // Jedes Bild kommt höchstens etwa ein Bild zu früh oder zu spät
        var numbers = await Numbers(ffmpeg, output, 320, 180);
        Assert.InRange(numbers.Count / info.Fps, 3.6 - 0.08, 3.6 + 0.08);
        for (var i = 0; i < numbers.Count; i++)
        {
            Assert.InRange(numbers[i] / 60.0, 0.2 + i / info.Fps - 0.07, 0.2 + i / info.Fps + 0.07);
        }
    }

    [Fact]
    public async Task Export_Cancelled_RemovesTheHalfVideo()
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await Colorful(ffmpeg, dir.Path);
        var output = Path.Combine(dir.Path, "a.mp4");
        var request = new ExportRequest(ffmpeg.Ffmpeg, video, output, new[] { R(0, 4) }, Array.Empty<TrackEdit>(), 360, 60, VideoEncoder.Cpu, null);

        // Mehrmals: Windows hält die halbe Datei nur manchmal noch einen Moment fest, dann blieb sie liegen
        for (var i = 0; i < 5; i++)
        {
            await CancelAsync<ExportProgress>(dir.Path, p => p.Fraction > 0, (progress, ct) => new Exporter().RunAsync(request, progress, ct));
            Assert.Equal(new[] { video }, Directory.GetFileSystemEntries(dir.Path));
        }
    }

    [Theory]
    [InlineData(272, 480)] // hochkant
    [InlineData(271, 481)] // krumm: mit Zoom ein Pixel weniger (FFmpeg braucht dort gerade Zahlen)
    public async Task Still_PortraitAndOddSizes_WithAndWithoutZoom(int width, int height)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = await Create(ffmpeg, dir.Path, "30", 1, size: $"{width}x{height}");
        using var stop = new CancellationTokenSource(Patience);
        foreach (var zooms in new[] { null, new[] { new ZoomKey { Time = 0, Zoom = 1.5, Transition = 0 } } })
        {
            var output = Path.Combine(dir.Path, zooms == null ? "ganz.png" : "zoom.png");
            var result = await new StillExporter(new ProcessRunner()).RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, output, S(0.51), 30, width, height, null, zooms), stop.Token);
            Assert.True(result.Success, result.Error);

            // Breite und Höhe stehen am Anfang der PNG-Datei
            var head = File.ReadAllBytes(output);
            var (w, h) = (head[18] << 8 | head[19], head[22] << 8 | head[23]);
            Assert.Equal(zooms == null ? (width, height) : (width - width % 2, height - height % 2), (w, h));
            Assert.Equal(new List<int> { 15 }, await Numbers(ffmpeg, output, w, h));
        }
    }

    [Theory]
    [InlineData("Größe übel 50% 'süß' & [2]")]
    [InlineData("Runde 100%der Beste")] // "%d" ist für FFmpeg sonst ein Platzhalter für Bildnummern
    public async Task OddFileNames_WorkForStillJpgGifAndPreview(string name)
    {
        var ffmpeg = Find();
        if (ffmpeg == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = Path.Combine(dir.Path, name + ".mp4");
        File.Move(await Create(ffmpeg, dir.Path, "30", 1.5), video);
        string Named(string extension) => Path.Combine(dir.Path, name + extension);

        using var stop = new CancellationTokenSource(Patience);
        var exporter = new StillExporter(new ProcessRunner());
        var still = await exporter.RunAsync(new StillRequest(ffmpeg.Ffmpeg, video, Named(".png"), S(1), 30, 320, 180), stop.Token);
        Assert.True(still.Success, still.Error);
        Assert.Null(await exporter.SaveAsync(ffmpeg.Ffmpeg, Named(".png"), Named(".jpg"), stop.Token));

        var gif = await new GifExporter().RunAsync(
            new GifRequest(ffmpeg.Ffmpeg, video, Named(".gif"), new[] { R(1, 1.4) }, 320, 180, 30, new GifOptions(320, 10), 20), null, stop.Token);
        Assert.True(gif.Success, gif.Error);
        var preview = await GifPreview.LoadAsync(new ProcessRunner(), ffmpeg.Ffmpeg, Named(".gif"), 10, 160, stop.Token);
        Assert.Equal(4, preview?.Frames.Count);
        Assert.Equal(new[] { Named(".gif"), Named(".jpg"), Named(".mp4"), Named(".png") }, Directory.GetFileSystemEntries(dir.Path).Order(StringComparer.Ordinal));
    }
}

/// <summary>
/// Testvideos mit einer Nummer in jedem Bild (links Nummer mod 16, rechts Nummer / 16, je 16 Graustufen) und Helfer,
/// um fertige Videos, GIFs und Bilder wieder auszulesen.
/// </summary>
internal static class NumberedVideo
{
    /// <summary>Spätestens dann bricht ein Test ab, damit nie etwas ewig hängt.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>FFmpeg zum Testen: Ordner in CLIPMANAGER_FFMPEG_DIR, sonst aus PATH. Null = keins da, Test überspringen.</summary>
    public static FfmpegPaths? Find() =>
        FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));

    public static string Inv(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static async Task Run(FfmpegPaths ffmpeg, params string[] args)
    {
        var r = await new ProcessRunner().RunAsync(ffmpeg.Ffmpeg, new[] { "-hide_banner", "-nostdin", "-loglevel", "error" }.Concat(args).ToArray(), Patience);
        Assert.True(r.ExitCode == 0, r.StdErr);
    }

    /// <summary>Video, in dem jedes Bild seine Nummer trägt (bis 255). <paramref name="select"/> = nur diese Bilder behalten (schwankende Bildrate).</summary>
    public static async Task<string> Create(FfmpegPaths ffmpeg, string dir, string rate, double seconds, string extension = "mp4", string size = "320x180", string? select = null)
    {
        var path = Path.Combine(dir, "nummern." + extension);
        await Run(
            ffmpeg,
            "-f", "lavfi", "-i",
            $"color=c=black:s={size}:r={rate}:d={Inv(seconds)},format=gray,geq=lum='if(lt(X\\,W/2)\\,mod(N\\,16)*16+8\\,floor(N/16)*16+8)'" + (select != null ? $",select='{select}'" : ""),
            "-fps_mode", select != null ? "vfr" : "auto", "-c:v", "mpeg4", "-q:v", "2", "-y", path);
        return path;
    }

    /// <summary>Buntes Video mit Bewegung (640×360, 60 fps, 4 s): daran hat FFmpeg kurz zu tun.</summary>
    public static async Task<string> Colorful(FfmpegPaths ffmpeg, string dir)
    {
        var path = Path.Combine(dir, "bunt.mp4");
        await Run(ffmpeg, "-f", "lavfi", "-i", "testsrc2=s=640x360:r=60:d=4", "-c:v", "mpeg4", "-q:v", "3", "-y", path);
        return path;
    }

    /// <summary>
    /// Startet <paramref name="run"/> und bricht ab, sobald <paramref name="when"/> beim Fortschritt zutrifft. Das muss
    /// sofort wirken, und danach darf kein FFmpeg mehr laufen, das mit <paramref name="folder"/> arbeitet.
    /// </summary>
    public static async Task CancelAsync<T>(string folder, Func<T, bool> when, Func<IProgress<T>, CancellationToken, Task> run)
    {
        using var user = new CancellationTokenSource(Patience);
        var watch = new System.Diagnostics.Stopwatch();
        var progress = new Reaction<T>(p =>
        {
            if (when(p) && !watch.IsRunning)
            {
                watch.Start();
                user.Cancel();
            }
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run(progress, user.Token));
        Assert.True(watch.IsRunning, "Der Fortschritt kam nie so weit.");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
        Assert.Empty(RunningWith(folder));
    }

    /// <summary>
    /// Laufende Programme, in deren Befehlszeile <paramref name="text"/> steht. Nur unter Linux nötig: Windows ließe die
    /// Dateien eines noch laufenden FFmpeg gar nicht erst löschen.
    /// </summary>
    private static List<string> RunningWith(string text)
    {
        static string CommandLine(string process)
        {
            try
            {
                return File.ReadAllText(Path.Combine(process, "cmdline")).Replace('\0', ' ');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return ""; // gerade beendet oder fremd
            }
        }

        return Directory.Exists("/proc") ? Directory.GetDirectories("/proc").Select(CommandLine).Where(c => c.Contains(text)).ToList() : new List<string>();
    }

    /// <summary>Alle Bilder einer Datei (Video, GIF, PNG), <paramref name="format"/> = "gray" oder "rgb24".</summary>
    public static async Task<List<byte[]>> Frames(FfmpegPaths ffmpeg, string file, int width, int height, string format)
    {
        var raw = Path.Combine(Path.GetTempPath(), $"clipmgr-tests-{Guid.NewGuid():N}.raw");
        try
        {
            await Run(ffmpeg, "-i", file, "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", format, "-y", raw);
            var bytes = File.ReadAllBytes(raw);
            var size = width * height * (format == "gray" ? 1 : 3);
            Assert.Equal(0, bytes.Length % size); // sonst hat die Datei eine andere Größe
            return Enumerable.Range(0, bytes.Length / size).Select(i => bytes[(i * size)..((i + 1) * size)]).ToList();
        }
        finally
        {
            File.Delete(raw);
        }
    }

    /// <summary>Nummern aller Bilder einer Datei.</summary>
    public static async Task<List<int>> Numbers(FfmpegPaths ffmpeg, string file, int width, int height) =>
        (await Frames(ffmpeg, file, width, height, "rgb24")).Select(f => NumberOf(f, width, height)).ToList();

    /// <summary>Nummer eines Bilds (rgb24), gelesen in der Mitte beider Hälften. Geht auch gezoomt, solange die Mitte bleibt.</summary>
    public static int NumberOf(byte[] frame, int width, int height)
    {
        int Level(int x) => Pixel(frame, width, x, height / 2).G / 16;
        return Level(width * 3 / 4) * 16 + Level(width / 4);
    }

    public static (int R, int G, int B) Pixel(byte[] frame, int width, int x, int y)
    {
        var i = (y * width + x) * 3;
        return (frame[i], frame[i + 1], frame[i + 2]);
    }

    /// <summary>Ruft bei jeder Meldung sofort zurück (Progress&lt;T&gt; täte das erst später auf einem anderen Thread).</summary>
    private sealed class Reaction<T>(Action<T> react) : IProgress<T>
    {
        public void Report(T value) => react(value);
    }
}

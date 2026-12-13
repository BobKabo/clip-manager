using System.Globalization;
using System.Text.Json;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;
using ClipManager.Core.Media;

namespace ClipManager.Core.Tests;

/// <summary>Erweiterter Zoom: Pfad aus Punkten, Glätten, Rein/Raus, Export-Filter, Verfolgen.</summary>
public class ZoomAdvancedTests
{
    private static ZoomKey PathKey(params ZoomPoint[] pts)
    {
        var key = new ZoomKey { Advanced = true, Points = pts.ToList(), Smooth = 0, Transition = 0.5, RampOut = 0.5, Motion = ZoomMotion.Linear, Zoom = 2 };
        key.Normalize(30);
        return key;
    }

    private static readonly ZoomPoint[] Ball =
    {
        new(2, 0.30, 0.60, 2),
        new(3, 0.45, 0.40, 2),
        new(4, 0.60, 0.50, 2.5),
        new(5, 0.70, 0.45, 2.5),
    };

    [Fact]
    public void Path_HitsEveryPoint_AtItsTime()
    {
        var key = PathKey(Ball);
        foreach (var p in Ball)
        {
            var v = ZoomPath.At(new[] { key }, p.Time);
            var expected = new ZoomView(p.Zoom, p.X, p.Y).Clamped();
            Assert.Equal(expected.X, v.X, 6);
            Assert.Equal(expected.Y, v.Y, 6);
            Assert.Equal(p.Zoom, v.Zoom, 6);
        }
    }

    [Fact]
    public void Start_IsFirstPointMinusTransition_AndRampsIn()
    {
        var key = PathKey(Ball);
        Assert.Equal(1.5, key.Time, 6);
        Assert.Equal(ZoomView.Full, ZoomPath.At(new[] { key }, 1.4));
        Assert.True(ZoomPath.At(new[] { key }, 1.75).Zoom is > 1 and < 2);
    }

    [Fact]
    public void RampOut_GoesBackToFullPicture()
    {
        var key = PathKey(Ball);
        Assert.True(ZoomPath.At(new[] { key }, 5.25).Zoom is > 1 and < 2.5);
        Assert.Equal(1, ZoomPath.At(new[] { key }, 5.6).Zoom, 6);

        key.RampOut = 0;
        Assert.Equal(2.5, ZoomPath.At(new[] { key }, 9).Zoom, 6);
    }

    [Fact]
    public void Curve_IsContinuousBetweenPoints()
    {
        var key = PathKey(Ball);
        var prev = ZoomPath.At(new[] { key }, 2);
        for (var t = 2.01; t <= 5; t += 0.01)
        {
            var v = ZoomPath.At(new[] { key }, t);
            Assert.True(Math.Abs(v.X - prev.X) < 0.01 && Math.Abs(v.Y - prev.Y) < 0.01, $"Sprung bei {t}");
            prev = v;
        }
    }

    [Fact]
    public void Smoothing_CalmsAZigZag()
    {
        var zig = Enumerable.Range(0, 11).Select(i => new ZoomPoint(2 + i * 0.2, 0.5, i % 2 == 0 ? 0.45 : 0.55, 2)).ToArray();
        var raw = PathKey(zig);
        var calm = PathKey(zig);
        calm.Smooth = 0.6;
        double Spread(ZoomKey k) => Enumerable.Range(0, 200).Select(i => ZoomPath.At(new[] { k }, 2.5 + i * 0.01).Y).Max()
            - Enumerable.Range(0, 200).Select(i => ZoomPath.At(new[] { k }, 2.5 + i * 0.01).Y).Min();
        Assert.True(Spread(calm) < Spread(raw) / 3);
    }

    [Fact]
    public void Normalize_SortsAndReplacesPointsAtTheSameTime()
    {
        var key = PathKey(new(3, 0.5, 0.5, 2), new(2, 0.2, 0.2, 2), new(3.01, 0.7, 0.7, 2));
        Assert.Equal(2, key.Points.Count);
        Assert.Equal(0.7, key.Points[1].X, 6);
        Assert.Equal(2, key.Points[0].Time, 6);
    }

    [Fact]
    public void MoveTo_ShiftsAllPoints()
    {
        var key = PathKey(Ball);
        key.MoveTo(key.Time + 1);
        key.Normalize(30);
        Assert.Equal(3, key.Points[0].Time, 6);
        Assert.Equal(6, key.Points[^1].Time, 6);
        Assert.Equal(2.5, key.Time, 6);
    }

    [Fact]
    public void Clone_CopiesPoints()
    {
        var key = PathKey(Ball);
        var copy = key.Clone();
        copy.Points.Clear();
        Assert.Equal(4, key.Points.Count);
    }

    [Fact]
    public void Timeline_SavesAndLoadsPath()
    {
        var tl = new EditTimeline(TimeSpan.FromSeconds(30));
        var added = tl.AddZoom(PathKey(Ball));
        var json = JsonSerializer.Serialize(tl.ToState());
        var back = new EditTimeline(TimeSpan.FromSeconds(30));
        back.Load(JsonSerializer.Deserialize<ClipEditState>(json)!);
        var key = Assert.Single(back.Zooms);
        Assert.True(key.Advanced);
        Assert.Equal(4, key.Points.Count);
        Assert.Equal(added.Time, key.Time, 6);
    }

    [Fact]
    public void ExportFilter_MatchesPreview()
    {
        // Normaler Zoom vorher, dann Pfad, danach wieder normaler Zoom: Export-Ausdruck = Vorschau-Kurve.
        var path = PathKey(Ball);
        path.Smooth = 0.3;
        path.Motion = ZoomMotion.Smooth;
        var keys = new List<ZoomKey>
        {
            new() { Time = 0.2, Zoom = 1.5, X = 0.4, Y = 0.5, Transition = 0.6 },
            path,
            new() { Time = 7, Zoom = 3, X = 0.2, Y = 0.8, Transition = 1, Motion = ZoomMotion.Linear },
        };
        const double offset = 0.5;
        var filter = ZoomPath.Filter(keys, offset, 1920, 1080, 60)!;
        string Part(string name)
        {
            var start = filter.IndexOf($"{name}='", StringComparison.Ordinal) + name.Length + 2;
            return filter[start..filter.IndexOf('\'', start)];
        }

        var z = Part("z");
        var x = Part(":x");
        var y = Part(":y");
        for (var t = 0.0; t < 10; t += 0.037)
        {
            var view = ZoomPath.At(keys, t);
            var zoom = Expr.Eval(z, t - offset, 0, 0, 0);
            Assert.Equal(view.Zoom, zoom, 4);
            var left = Expr.Eval(x, t - offset, zoom, 1920, 1080);
            var top = Expr.Eval(y, t - offset, zoom, 1920, 1080);
            Assert.Equal(view.Corner.Left * 1920, left, 1);
            Assert.Equal(view.Corner.Top * 1080, top, 1);
        }
    }

    [Fact]
    public async Task RealExport_WithPath_Works()
    {
        var ffmpeg = FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));
        if (ffmpeg?.Ffprobe == null)
        {
            return;
        }

        using var dir = new TempDir();
        var runner = new ProcessRunner();
        var video = Path.Combine(dir.Path, "ball.mp4");
        var make = await runner.RunAsync(
            ffmpeg.Ffmpeg,
            new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=6", "-c:v", "mpeg4", "-y", video },
            TimeSpan.FromSeconds(60));
        Assert.True(make.ExitCode == 0, make.StdErr);

        var output = Path.Combine(dir.Path, "out.mp4");
        var request = new ExportRequest(
            ffmpeg.Ffmpeg,
            video,
            output,
            new[] { new TimeRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5.5)) },
            Array.Empty<TrackEdit>(),
            360,
            30,
            VideoEncoder.Cpu,
            null,
            null,
            new[] { PathKey(Ball) },
            640);
        var result = await new Exporter().RunAsync(request, null, CancellationToken.None);
        Assert.True(result.Success, result.Error);
    }

    [Fact]
    public void Tracker_FollowsAMovingSquare()
    {
        // Weißes Quadrat mit Muster fliegt auf verrauschtem Grund nach rechts unten.
        var rnd = new Random(1);
        var noise = Enumerable.Range(0, 320 * 180).Select(_ => (byte)rnd.Next(40, 90)).ToArray();
        GrayFrame Frame(int i)
        {
            var px = (byte[])noise.Clone();
            var cx = 40 + i * 4;
            var cy = 50 + i * 2;
            for (var y = -8; y < 8; y++)
            {
                for (var x = -8; x < 8; x++)
                {
                    px[(cy + y) * 320 + cx + x] = (byte)((x < 0) ^ (y < 0) ? 250 : 160);
                }
            }

            return new GrayFrame(i / 30.0, 320, 180, px);
        }

        var tracker = new ObjectTracker(Frame(0), (32, 42, 16, 16));
        TrackSample last = default;
        for (var i = 1; i < 50; i++)
        {
            last = tracker.Next(Frame(i));
            Assert.False(tracker.Lost);
        }

        Assert.Equal((40 + 49 * 4) / 320.0, last.X, 2);
        Assert.Equal((50 + 49 * 2) / 180.0, last.Y, 2);
        Assert.True(last.Score > 0.9);
    }

    [Fact]
    public void ToPoints_ThinsAStraightLine()
    {
        var samples = Enumerable.Range(0, 91).Select(i => new TrackSample(i / 30.0, 0.1 + i * 0.005, 0.5, 0.95)).ToList();
        var points = ObjectTracker.ToPoints(samples, 2.5);
        Assert.Equal(2, points.Count); // Gerade: nur Anfang und Ende
        Assert.All(points, p => Assert.Equal(2.5, p.Zoom));
    }

    [Fact]
    public async Task TrackAsync_FollowsBoxInRealVideo()
    {
        var ffmpeg = FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));
        if (ffmpeg?.Ffprobe == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = Path.Combine(dir.Path, "box.mp4");
        // Gelbe Box fliegt von x=40 nach rechts (100 px/s) über ein Testbild
        var make = await new ProcessRunner().RunAsync(
            ffmpeg.Ffmpeg,
            new[]
            {
                "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "smptebars=s=640x360:r=30:d=4",
                "-f", "lavfi", "-i", "color=yellow:s=40x40:r=30:d=4",
                "-filter_complex", "[1]drawbox=x=10:y=10:w=20:h=20:color=black:t=fill[b];[0][b]overlay=x='40+100*t':y=150",
                "-c:v", "mpeg4", "-q:v", "3", "-y", video,
            },
            TimeSpan.FromSeconds(60));
        Assert.True(make.ExitCode == 0, make.StdErr);

        var samples = await GrayFrameReader.TrackAsync(ffmpeg.Ffmpeg, video, 0.5, 2, 640, 360, ((90 - 6) / 640.0, (150 - 6) / 360.0, 52 / 640.0, 52 / 360.0));
        Assert.True(samples.Count > 40, $"nur {samples.Count} Bilder: " + string.Join(" ", samples.Select(s => $"{s.Time:0.00}:{s.X:0.000},{s.Y:0.000},{s.Score:0.00}")));
        var end = samples[^1];
        var expectedX = (60 + 100 * end.Time) / 640.0;
        Assert.InRange(end.X, expectedX - 0.02, expectedX + 0.02);
        Assert.InRange(end.Y, 170 / 360.0 - 0.02, 170 / 360.0 + 0.02);
    }

    [Fact]
    public void WidthFor_GrowsForSmallObjects()
    {
        Assert.Equal(480, GrayFrameReader.WidthFor(1920, 1080, 0.2, 0.3)); // großes Objekt: wie bisher
        var small = GrayFrameReader.WidthFor(2560, 1440, 0.01, 0.018);  // ~26 px im Original
        Assert.InRange(small, 1500, 1600);
        Assert.Equal(1280, GrayFrameReader.WidthFor(1280, 720, 0.005, 0.009)); // nie größer als das Original
        Assert.Equal(0, GrayFrameReader.WidthFor(1920, 1080, 0.05, 0.05) % 2);
    }

    [Fact]
    public async Task TrackAsync_FollowsSmallFastObject()
    {
        var ffmpeg = FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));
        if (ffmpeg?.Ffprobe == null)
        {
            return;
        }

        using var dir = new TempDir();
        var video = Path.Combine(dir.Path, "ball.mp4");
        // Kleiner „Ball“ (24 px in 1920 breit, Kev 12.12.: kleine Objekte gingen schlecht) fliegt schnell (600 px/s) und schräg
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

        // Rahmen bei t=0,5 um den Ball (Mitte 512/387), etwas größer als der Ball
        var cx = 200 + 600 * 0.5 + 12;
        var cy = 300 + 150 * 0.5 + 12;
        var samples = await GrayFrameReader.TrackAsync(ffmpeg.Ffmpeg, video, 0.5, 2.5, 1920, 1080, ((cx - 18) / 1920, (cy - 18) / 1080, 36 / 1920.0, 36 / 1080.0));
        Assert.True(samples.Count > 60, $"nur {samples.Count} Bilder: " + string.Join(" ", samples.Select(s => $"{s.Time:0.00}:{s.X * 1920:0},{s.Y * 1080:0},{s.Score:0.00}")));
        foreach (var s in samples)
        {
            var ex = (212 + 600 * s.Time) / 1920;
            var ey = (312 + 150 * s.Time) / 1080;
            Assert.True(Math.Abs(s.X - ex) < 0.006 && Math.Abs(s.Y - ey) < 0.01, $"bei {s.Time:0.00}: {s.X * 1920:0},{s.Y * 1080:0} statt {ex * 1920:0},{ey * 1080:0}");
        }
    }

    /// <summary>Winziger Rechner für die FFmpeg-Ausdrücke, die ZoomPath erzeugt (if, lt, clip, exp, pow, + - * /).</summary>
    private sealed class Expr
    {
        private readonly string _s;
        private readonly Dictionary<string, double> _vars;
        private int _i;

        private Expr(string s, Dictionary<string, double> vars)
        {
            _s = s;
            _vars = vars;
        }

        public static double Eval(string s, double it, double zoom, double iw, double ih) =>
            new Expr(s, new() { ["it"] = it, ["zoom"] = zoom, ["iw"] = iw, ["ih"] = ih }).Sum();

        private double Sum()
        {
            var v = Product();
            while (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-'))
            {
                var op = _s[_i++];
                var r = Product();
                v = op == '+' ? v + r : v - r;
            }

            return v;
        }

        private double Product()
        {
            var v = Unary();
            while (_i < _s.Length && (_s[_i] == '*' || _s[_i] == '/'))
            {
                var op = _s[_i++];
                var r = Unary();
                v = op == '*' ? v * r : v / r;
            }

            return v;
        }

        private double Unary()
        {
            if (_s[_i] == '-')
            {
                _i++;
                return -Unary();
            }

            return Atom();
        }

        private double Atom()
        {
            if (_s[_i] == '(')
            {
                _i++;
                var v = Sum();
                _i++; // )
                return v;
            }

            var start = _i;
            if (char.IsDigit(_s[_i]) || _s[_i] == '.')
            {
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == 'E' || _s[_i] == 'e' && _i + 1 < _s.Length && (_s[_i + 1] == '-' || char.IsDigit(_s[_i + 1])) || (_s[_i] == '-' && (_s[_i - 1] == 'E' || _s[_i - 1] == 'e'))))
                {
                    _i++;
                }

                return double.Parse(_s[start.._i], CultureInfo.InvariantCulture);
            }

            while (_i < _s.Length && char.IsLetter(_s[_i]))
            {
                _i++;
            }

            var name = _s[start.._i];
            if (_i < _s.Length && _s[_i] == '(')
            {
                _i++;
                var args = new List<double>();
                if (name == "if")
                {
                    var cond = Sum();
                    _i++;
                    // beide Zweige auswerten (keine Seiteneffekte), dann wählen
                    var a = Sum();
                    _i++;
                    var b = Sum();
                    _i++;
                    return cond != 0 ? a : b;
                }

                args.Add(Sum());
                while (_s[_i] == ',')
                {
                    _i++;
                    args.Add(Sum());
                }

                _i++;
                return name switch
                {
                    "lt" => args[0] < args[1] ? 1 : 0,
                    "clip" => Math.Clamp(args[0], args[1], args[2]),
                    "exp" => Math.Exp(args[0]),
                    "pow" => Math.Pow(args[0], args[1]),
                    _ => throw new InvalidOperationException(name),
                };
            }

            return _vars[name];
        }
    }
}

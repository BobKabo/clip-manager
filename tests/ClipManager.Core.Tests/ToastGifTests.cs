using ClipManager.Core.Media;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Tests;

/// <summary>Eigene GIFs als Clip-Einblendung.</summary>
public class ToastGifTests
{
    private static ToastGif Gif(double fps, int count, int width = 400, int height = 300, bool transparent = false) =>
        new("gif:abc", "Katze", "x", fps, count, width, height, transparent, 0);

    [Theory]
    [InlineData("gif:0123abcdef", true)]
    [InlineData("gif:", false)]
    [InlineData("neon", false)]
    [InlineData(null, false)]
    [InlineData(@"gif:..\..\Windows", false)]
    [InlineData("gif:../x", false)]
    [InlineData("gif:ABC", false)]
    [InlineData("GIF:abc", false)]
    public void Ids_NeverLeadOutOfTheFolder(string? id, bool ok) => Assert.Equal(ok, ToastGifs.IsGifId(id));

    [Fact]
    public void Config_KeepsGif_EvenIfItCannotBeReadRightNow()
    {
        var c = ToastConfig.Parse("design=gif:0123456789abcdef");
        Assert.Equal("gif:0123456789abcdef", c.Design);
        Assert.Contains("design=gif:0123456789abcdef\n", c.Clamped().Serialize());
        // Gelöscht: es kommt das erste eingebaute Design statt gar nichts
        Assert.Equal("neon", ToastDesigns.Find(c.Design).Id);
    }

    [Theory]
    [InlineData(20, 10, 2.8, 1, 3)] // 0,5 s lang: 5,6 Durchläufe → 6
    [InlineData(10, 10, 2.8, 1, 3)]
    [InlineData(10, 10, 2.4, 1, 2)]
    [InlineData(10, 28, 2.8, 1, 2.8)]
    [InlineData(100, 283, 2.8, 1, 2.83)] // Regler geht nur in 0,1-Schritten
    [InlineData(10, 50, 2.8, 1, 2.8)] // länger als eingestellt: abgeschnitten
    [InlineData(10, 50, 2.8, 2, 2.5)] // doppelt so schnell passt es ganz rein
    [InlineData(25, 1, 2.8, 1, 2.8)] // Standbild
    public void Seconds_WholeRuns(double fps, int count, double duration, double tempo, double expected)
    {
        var design = ToastGifs.Design(Gif(fps, count));
        Assert.Equal(expected, design.Seconds(new ToastConfig { Duration = duration, Tempo = tempo }), 6);
    }

    [Fact]
    public void Seconds_BuiltInDesigns_AsSet() =>
        Assert.All(ToastDesigns.All, d => Assert.Equal(4.3, d.Seconds(new ToastConfig { Duration = 4.3, Tempo = 1.5 })));

    [Theory]
    [InlineData(400, 300, 320, 240)]
    [InlineData(640, 200, 320, 100)]
    [InlineData(200, 640, 75, 240)]
    [InlineData(200, 150, 200, 150)] // klein bleibt klein (sonst matschig) …
    [InlineData(32, 32, 120, 120)] // … Emotes aber nicht winzig
    [InlineData(640, 2, 320, 8)]
    public void Size_FitsIntoCorner(int w, int h, double width, double height)
    {
        var d = ToastGifs.Design(Gif(10, 10, w, h));
        Assert.Equal((width, height), (d.Width, d.Height));
    }

    [Fact]
    public void DrawTime_NewPictureOnlyWhenTheGifChanges()
    {
        var d = ToastGifs.Design(Gif(10, 20));
        // Beim Ein- und Ausblenden flüssig
        Assert.Equal(0.123, ToastRenderer.DrawTime(d, 0.123, 2));
        Assert.Equal(1.9, ToastRenderer.DrawTime(d, 1.9, 2));
        // Dazwischen nur, wenn das nächste Bild dran ist
        Assert.Equal(0.3, ToastRenderer.DrawTime(d, 0.34, 2), 9);
        Assert.Equal(0.3, ToastRenderer.DrawTime(d, 0.39, 2), 9);
        Assert.Equal(0.4, ToastRenderer.DrawTime(d, 0.4, 2), 9);
        for (var t = 0.0; t < 2; t += 0.0071)
        {
            Assert.Equal(d.Gif!.FrameAt(t), d.Gif.FrameAt(ToastRenderer.DrawTime(d, t, 2)));
        }
    }

    [Fact]
    public async Task Import_RealFfmpeg()
    {
        var ffmpeg = FfmpegLocator.Locate(null, Environment.GetEnvironmentVariable("CLIPMANAGER_FFMPEG_DIR") ?? "-", Environment.GetEnvironmentVariable("PATH"));
        if (ffmpeg == null)
        {
            return; // Kein ffmpeg auf diesem Rechner.
        }

        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "GIFs");
        var runner = new ProcessRunner();
        async Task<string> Make(string name, params string[] args)
        {
            var path = Path.Combine(dir.Path, name);
            var r = await runner.RunAsync(ffmpeg.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", .. args, path], TimeSpan.FromSeconds(60));
            Assert.True(r.ExitCode == 0, r.StdErr);
            return path;
        }

        // Undurchsichtig, 1 s lang, größer als nötig
        var full = await Make("Katze = süß.gif", "-f", "lavfi", "-i", "testsrc=s=800x400:r=10:d=1");
        var a = await ToastGifImport.AddAsync(runner, ffmpeg, full, root);
        Assert.Equal(("Katze = süß", 10, 640, 320, false), (a.Name, a.Count, a.Width, a.Height, a.Transparent));
        Assert.Equal(1, a.Length, 2);
        Assert.Equal(a, ToastGifs.Load(a.Id, root));

        // Kreis auf durchsichtigem Grund
        var round = await Make("rund.gif", "-f", "lavfi", "-i",
            "color=red:s=100x100:r=10:d=0.5,format=rgba,geq=r=255:g=0:b=0:a='if(lt(hypot(X-50\\,Y-50)\\,40)\\,255\\,0)',split[a][b];[a]palettegen[p];[b][p]paletteuse");
        var b = await ToastGifImport.AddAsync(runner, ffmpeg, round, root);
        Assert.True(b.Transparent);
        Assert.Equal((100, 100), (b.Width, b.Height));

        // Standbild geht auch, ein langes Video wird gekürzt
        var still = await ToastGifImport.AddAsync(runner, ffmpeg, await Make("bild.png", "-f", "lavfi", "-i", "color=blue:s=64x64", "-frames:v", "1"), root);
        Assert.Equal((1, 0), (still.Count, still.Length));
        var video = await ToastGifImport.AddAsync(runner, ffmpeg, await Make("lang.mp4", "-f", "lavfi", "-i", "testsrc=s=160x90:r=60:d=10", "-c:v", "mpeg4"), root);
        Assert.Equal((ToastGifImport.MaxFrames, 30), (video.Count, video.Fps));

        // Nochmal dasselbe = kein zweites
        Assert.Equal(a, await ToastGifImport.AddAsync(runner, ffmpeg, full, root));
        Assert.Equal([a.Id, b.Id, still.Id, video.Id], ToastGifs.All(root).Select(g => g.Id));

        // Kein Bild: verständliche Meldung, nichts bleibt liegen
        var text = Path.Combine(dir.Path, "notiz.gif");
        File.WriteAllText(text, "kein GIF");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ToastGifImport.AddAsync(runner, ffmpeg, text, root));
        Assert.Contains("notiz.gif", error.Message);
        Assert.Equal(4, Directory.GetDirectories(root).Length);

        // Löschen nimmt nur die Kopie
        ToastGifs.Delete(a.Id, root);
        Assert.Null(ToastGifs.Load(a.Id, root));
        Assert.True(File.Exists(full));
        Assert.Equal(3, ToastGifs.All(root).Count);
    }
}

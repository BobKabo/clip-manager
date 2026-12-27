using ClipManager.Core.Obs;
using ClipManager.Core.Settings;
using ClipManager.Core.Toast;
using ClipManager.Core.Updates;

namespace ClipManager.Core.Tests;

/// <summary>Clip-Einblendung: Einstellungen, Platz auf dem Monitor, Nachrichten, Designs, Eintrag in OBS.</summary>
public class ToastTests
{
    private static readonly ToastRect FullHd = new(0, 0, 1920, 1080);

    [Fact]
    public void Config_RoundTrip()
    {
        var c = new ToastConfig
        {
            Enabled = true, Paused = true, Autostart = false, Design = "klappe", X = 0.25, Y = 0.7155, Duration = 4.5, Size = 135, Tempo = 1.3,
            Opacity = 80, Margin = 12, Color = "#12AB34", Accent = "#010203", Accent2 = "", Text = "Größe = äöü ✓", ShowGame = false, ShowTime = false,
            Monitor = @"\\.\DISPLAY2", HideFromCapture = true, Ffmpeg = @"C:\Mein Ordner\ffmpeg.exe",
        };
        var d = ToastConfig.Parse(c.Serialize());
        Assert.Equal(c.Serialize(), d.Serialize());
        Assert.Equal("Größe = äöü ✓", d.Text);
        Assert.Equal(@"\\.\DISPLAY2", d.Monitor);
    }

    [Fact]
    public void Config_GermanCulture_WritesPoint()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var c = new ToastConfig { Duration = 3.5 };
            Assert.Contains("dauer=3.5\n", c.Serialize());
            Assert.Equal(3.5, ToastConfig.Parse(c.Serialize()).Duration);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("quatsch\n=\n==\nx=abc\ndauer=\ndesign=gibtsnicht\nfarbe=rot")]
    [InlineData("groesse=NaN\ntempo=Infinity\nx=-Infinity")]
    public void Config_Garbage_GivesDefaults(string? text) =>
        Assert.Equal(new ToastConfig().Serialize(), ToastConfig.Parse(text).Serialize());

    [Fact]
    public void Config_LimitsValues()
    {
        var c = ToastConfig.Parse("dauer=900\ngroesse=1\ntempo=50\ndeckkraft=0\nrand=-5\nx=7\ny=-3");
        Assert.Equal((8, 50, 2, 20, 0, 1, 0), (c.Duration, c.Size, c.Tempo, c.Opacity, c.Margin, c.X, c.Y));
    }

    [Fact]
    public void Config_IsOffByDefault_AndMissingFileWorks()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "unter", ToastConfig.FileName);
        Assert.False(ToastConfig.Load(path).Enabled);
        new ToastConfig { Enabled = true, Text = "Hallo\nWelt" }.Save(path);
        var c = ToastConfig.Load(path);
        Assert.True(c.Enabled);
        Assert.Equal("Hallo Welt", c.Text);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void Config_ColorsAndTexts()
    {
        var c = new ToastConfig { Accent = "#102030", Accent2 = "#405060" };
        Assert.Equal((0xFF102030u, 0xFF405060u), c.Colors());
        c.Color = "#000000";
        Assert.Equal((0xFF000000u, 0xFF666666u), c.Colors());
        c.Text = "  ";
        Assert.Equal("Clip gespeichert", c.DisplayText);

        var at = new DateTime(2026, 12, 22, 8, 5, 0);
        Assert.Equal("Valorant · 08:05", c.SubLine("Valorant", at));
        Assert.Equal("08:05", c.SubLine("", at));
        c.ShowTime = false;
        Assert.Equal("Valorant", c.SubLine("Valorant", at));
        c.ShowGame = false;
        Assert.Equal("", c.SubLine("Valorant", at));
    }

    [Fact]
    public void Signal_RoundTrip_AndRejectsOthers()
    {
        var s = new ToastSignal(ToastSignal.Clip, "Größe", "Spiel – Menü", @"F:\OBS Clips\a=b.mp4");
        Assert.Equal(s, ToastSignal.Parse(System.Text.Encoding.UTF8.GetString(s.ToBytes())));
        Assert.Null(ToastSignal.Parse("event=loeschen\npath=x"));
        Assert.Null(ToastSignal.Parse(""));
        Assert.Null(ToastSignal.Parse(null));
    }

    [Theory]
    [InlineData(1, 0, 1920 - 32 - 350, 32, 1, -1)]
    [InlineData(0, 1, 32, 1080 - 32 - 82, -1, 1)]
    [InlineData(0.5, 0.5, 785, 499, 0, 1)]
    public void Layout_Corners(double x, double y, double left, double top, int sideX, int sideY)
    {
        var l = ToastLayout.Compute(new ToastConfig { X = x, Y = y }, ToastDesigns.Find("neon"), FullHd);
        Assert.Equal((left, top, sideX, sideY), (l.Box.X, l.Box.Y, l.SideX, l.SideY));
        Assert.Equal(1, l.Scale);
    }

    [Fact]
    public void Layout_TabSticksToEdge()
    {
        var d = ToastDesigns.Find("lade");
        Assert.Equal(1920, ToastLayout.Compute(new ToastConfig { X = 1, Y = 0.5 }, d, FullHd).Box.Right);
        Assert.Equal(0, ToastLayout.Compute(new ToastConfig { X = 0, Y = 0.5 }, d, FullHd).Box.X);
        Assert.Equal(1080, ToastLayout.Compute(new ToastConfig { X = 0.5, Y = 0.8 }, d, FullHd).Box.Bottom);
        Assert.Equal(0, ToastLayout.Compute(new ToastConfig { X = 0.5, Y = 0.1 }, d, FullHd).Box.Y);
    }

    /// <summary>Nie über den Monitor hinaus (sonst blitzt etwas auf dem Nachbar-Monitor auf), auch links vom Hauptmonitor und Ultrawide.</summary>
    [Fact]
    public void Layout_StaysOnMonitor()
    {
        var monitors = new[] { FullHd, new ToastRect(-2560, -200, 2560, 1440), new ToastRect(1920, 0, 5120, 1440), new ToastRect(0, 0, 1080, 1920), new ToastRect(0, 0, 640, 360) };
        foreach (var m in monitors)
        foreach (var d in ToastDesigns.All)
        foreach (var size in new[] { 50.0, 100, 250 })
        foreach (var (x, y) in new[] { (0.0, 0.0), (1, 0), (0.5, 1), (1, 1), (0.2, 0.6) })
        {
            var l = ToastLayout.Compute(new ToastConfig { X = x, Y = y, Size = size, Margin = 200 }, d, m);
            Assert.True(l.Window.X >= m.X && l.Window.Y >= m.Y && l.Window.Right <= m.Right && l.Window.Bottom <= m.Bottom, $"{d.Id} {size} {m}");
            Assert.True(l.Box.X >= m.X - 1 && l.Box.Right <= m.Right + 1 && l.Box.Y >= m.Y - 1 && l.Box.Bottom <= m.Bottom + 1, $"{d.Id} {size} {m} {l.Box}");
            Assert.True(l.Window.W >= 1 && l.Window.H >= 1);
        }
    }

    [Fact]
    public void Layout_ScalesWithMonitor()
    {
        Assert.Equal(2, ToastLayout.Compute(new ToastConfig(), ToastDesigns.Find("neon"), new ToastRect(0, 0, 3840, 2160)).Scale);
        // Ultrawide: nach der Höhe, nicht nach der Breite
        Assert.Equal(1440 / 1080.0, ToastLayout.Compute(new ToastConfig(), ToastDesigns.Find("neon"), new ToastRect(0, 0, 3440, 1440)).Scale, 6);
    }

    [Fact]
    public void Layout_DraggingGivesSamePlaceBack()
    {
        var d = ToastDesigns.Find("bild");
        var c = new ToastConfig { X = 0.3, Y = 0.7 };
        var box = ToastLayout.Compute(c, d, FullHd).Box;
        var (x, y) = ToastLayout.FromPosition(c, d, FullHd, box.X, box.Y);
        Assert.Equal(0.3, x, 2);
        Assert.Equal(0.7, y, 2);
        Assert.Equal((0.0, 0.0), ToastLayout.FromPosition(c, d, FullHd, -500, -500));
        Assert.Equal((1.0, 1.0), ToastLayout.FromPosition(c, d, FullHd, 5000, 5000));
        // Kurz neben der Mitte rastet es ein
        var mid = ToastLayout.Compute(new ToastConfig { X = 0.5, Y = 0.5 }, d, FullHd).Box;
        Assert.Equal((0.5, 0.5), ToastLayout.FromPosition(c, d, FullHd, mid.X + 20, mid.Y - 15));
    }

    [Fact]
    public void Designs_AreTheOnesKevPicked()
    {
        Assert.Equal(["bild", "blende", "blendeclippy", "glitch", "klammer", "klappe", "lade", "miniwolf", "neon"], ToastDesigns.All.Select(d => d.Id).Order());
        Assert.Equal("neon", ToastDesigns.Find(null).Id);
    }

    [Fact]
    public void Renderer_DoesNotRedrawWhileNothingMoves()
    {
        var neon = ToastDesigns.Find("neon");
        Assert.Equal(ToastRenderer.DrawTime(neon, 1.6, 2.8), ToastRenderer.DrawTime(neon, 2.2, 2.8));
        Assert.NotEqual(ToastRenderer.DrawTime(neon, 2.5, 2.8), ToastRenderer.DrawTime(neon, 2.6, 2.8));
        // Der Balken beim Vorschaubild läuft die ganze Zeit
        var picture = ToastDesigns.Find("bild");
        Assert.NotEqual(ToastRenderer.DrawTime(picture, 1.6, 2.8), ToastRenderer.DrawTime(picture, 1.7, 2.8));
    }

    /// <summary>Zeichnet jedes Design mit echtem GDI+ (nur Windows, auf GitHub laufen die Tests dort).</summary>
    [Fact]
    public void Designs_DrawAndVanish()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var graphics = new ToastGraphics();
        using var stream = typeof(ToastDesigns).Assembly.GetManifestResourceStream("wolf.png")!;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        using var wolf = new ToastImage(data);
        foreach (var design in ToastDesigns.All)
        foreach (var x in new[] { 0, 0.5, 1 })
        {
            var config = new ToastConfig { Design = design.Id, X = x };
            var scene = new ToastScene(0xFFF0203A, 0xFFB41FD6, "Clip gespeichert mit viel zu langem Text", "Valorant · 18:52", wolf, null, "0:30", 0, 0);
            using var r = new ToastRenderer(config, ToastLayout.Compute(config, design, FullHd), scene);
            int Visible()
            {
                var pixels = new byte[r.Canvas.Stride * r.Canvas.Height];
                System.Runtime.InteropServices.Marshal.Copy(r.Canvas.Pixels, pixels, 0, pixels.Length);
                var count = 0;
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    // vormultipliziert: Farbe nie heller als die Deckkraft
                    Assert.True(pixels[i] <= pixels[i + 3] && pixels[i + 1] <= pixels[i + 3] && pixels[i + 2] <= pixels[i + 3], design.Id);
                    count += pixels[i + 3] > 40 ? 1 : 0;
                }

                return count;
            }

            Assert.True(r.Draw(1.5));
            Assert.True(Visible() > 1200, $"{design.Id}: {Visible()}");
            r.Draw(2.8);
            Assert.True(Visible() < 60, $"{design.Id} am Ende noch da: {Visible()}");
        }
    }

    [Fact]
    public void Blur_KeepsBrightnessAndSpreads()
    {
        var data = new byte[41 * 31];
        data[15 * 41 + 20] = 255;
        for (var y = 13; y < 18; y++) for (var x = 18; x < 23; x++) data[y * 41 + x] = 255;
        ToastCanvas.Blur(data, new byte[data.Length], 41, 31, 2);
        Assert.InRange(data.Sum(b => b), 25 * 255 * 0.85, 25 * 255 * 1.15);
        Assert.True(data[15 * 41 + 20] > data[15 * 41 + 24] && data[15 * 41 + 24] > 0);
        Assert.Equal(data[15 * 41 + 16], data[15 * 41 + 24]);
        Assert.Equal(data[11 * 41 + 20], data[19 * 41 + 20]);
    }

    [Fact]
    public void ToastColors_FromTheme()
    {
        var (first, second) = AccentColors.ToastColors(["#200122", "#6F0000"]);
        Assert.Matches("^#[0-9A-F]{6}$", first);
        Assert.Matches("^#[0-9A-F]{6}$", second);
        Assert.NotEqual(first, second);
        Assert.True(Convert.ToInt32(first.Substring(1, 2), 16) > 150, first); // dunkles Rot wird sichtbar rot
        Assert.Equal("", AccentColors.ToastColors(["#3DA5FF"]).Second);
    }

    // ---------- OBS ----------

    private static string Collection(TempDir dir, string json)
    {
        var folder = Path.Combine(dir.Path, "basic", "scenes");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "Meine.json");
        File.WriteAllText(file, json);
        return file;
    }

    [Theory]
    [InlineData("""{"name":"Meine","sources":[{"id":"x"}]}""")]
    [InlineData("""{"name":"Meine","sources":[{"id":"x"}],"modules":{"scripts-tool":[]}}""")]
    [InlineData("""{"name":"Meine","sources":[{"id":"x"}],"modules":{"scripts-tool":[{"path":"C:/x/clip-ton.lua","settings":{"volume":40}}]}}""")]
    public void ObsScript_IsAdded(string json)
    {
        using var dir = new TempDir();
        var file = Collection(dir, json);
        Assert.Equal(ObsScriptState.Missing, ObsConfigWriter.GetScriptState(dir.Path, "spiel-erfassung.lua", @"C:\Clippy\obs", "Meine"));
        Assert.True(ObsConfigWriter.EnsureScript(dir.Path, "spiel-erfassung.lua", @"C:\Clippy\obs\", "Meine"));
        Assert.Equal(ObsScriptState.Ready, ObsConfigWriter.GetScriptState(dir.Path, "spiel-erfassung.lua", @"C:\Clippy\obs", "Meine"));
        var after = File.ReadAllText(file);
        Assert.Contains("C:/Clippy/obs/spiel-erfassung.lua", after);
        Assert.Contains("\"id\": \"x\"", after);
        Assert.Equal(json.Contains("clip-ton"), after.Contains("\"volume\": 40"));
        Assert.Equal(json, File.ReadAllText(file + ".vor-clippy"));

        // Nochmal: nichts doppelt
        Assert.True(ObsConfigWriter.EnsureScript(dir.Path, "spiel-erfassung.lua", @"C:\Clippy\obs", "Meine"));
        Assert.Equal(after, File.ReadAllText(file));
    }

    [Fact]
    public void ObsScript_OtherCopy_IsRedirected_KeepsSettings()
    {
        using var dir = new TempDir();
        var file = Collection(dir, """{"modules":{"scripts-tool":[{"path":"D:\\Downloads\\spiel-erfassung.lua","settings":{"warn_sound":false}}]}}""");
        Assert.Equal(ObsScriptState.OtherCopy, ObsConfigWriter.GetScriptState(dir.Path, "spiel-erfassung.lua", "C:/Clippy/obs", "Meine"));
        Assert.True(ObsConfigWriter.EnsureScript(dir.Path, "spiel-erfassung.lua", "C:/Clippy/obs", "Meine"));
        var after = File.ReadAllText(file);
        Assert.DoesNotContain("Downloads", after);
        Assert.Contains("\"warn_sound\": false", after);
    }

    [Fact]
    public void ObsScript_BrokenOrMissingFile_DoesNotThrow()
    {
        using var dir = new TempDir();
        Assert.Equal(ObsScriptState.NoCollection, ObsConfigWriter.GetScriptState(dir.Path, "a.lua", "C:/x", "Meine"));
        Assert.False(ObsConfigWriter.EnsureScript(dir.Path, "a.lua", "C:/x", "Meine"));
        Collection(dir, "{kaputt");
        Assert.Equal(ObsScriptState.NoCollection, ObsConfigWriter.GetScriptState(dir.Path, "a.lua", "C:/x", "Meine"));
    }

    [Fact]
    public void GameAudioStatus_KnowsIfScriptCanSignal()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1000);
        Assert.True(GameAudioStatus.Parse("state=idle\nsignal=1\ntime=1000", now).CanSignal);
        Assert.True(GameAudioStatus.Parse("state=capturing\nexe=a.exe\nsignal=1\ntime=1000", now).CanSignal);
        Assert.False(GameAudioStatus.Parse("state=idle\ntime=1000", now).CanSignal);
        Assert.False(GameAudioStatus.Parse("state=idle\nsignal=1\ntime=100", now).CanSignal);
    }

    [Fact]
    public void UpdateScript_ClosesMiniBeforeCopying()
    {
        var script = UpdateScript.Build(1, @"C:\t\files", @"C:\Mein Clippy\", "ClipManager.exe");
        var close = script.IndexOf(@"if exist ""C:\Mein Clippy\ClippyMini.exe"" start """" /wait ""C:\Mein Clippy\ClippyMini.exe"" --beenden", StringComparison.Ordinal);
        Assert.True(close > 0 && close < script.IndexOf("robocopy", StringComparison.Ordinal));
    }
}

/// <summary>Clip-Ton leiser und die neuen Meldungen der eigenen Aufnahme.</summary>
public class ToastRecordingTests
{
    private static byte[] Wav(int bits, int format, params byte[] samples)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36 + samples.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)format); w.Write((short)1); w.Write(48000); w.Write(48000 * bits / 8); w.Write((short)(bits / 8)); w.Write((short)bits);
        w.Write("data"u8); w.Write(samples.Length); w.Write(samples);
        return stream.ToArray();
    }

    [Fact]
    public void Sound_HalfAsLoud()
    {
        var wav = Wav(16, 1, [.. BitConverter.GetBytes((short)10000), .. BitConverter.GetBytes((short)-20000)]);
        var quiet = ToastSound.Scale(wav, 0.5)!;
        Assert.Equal((5000, -10000), (BitConverter.ToInt16(quiet, 44), BitConverter.ToInt16(quiet, 46)));
        Assert.Equal(10000, BitConverter.ToInt16(wav, 44));

        var floats = ToastSound.Scale(Wav(32, 3, BitConverter.GetBytes(0.8f)), 0.5)!;
        Assert.Equal(0.4f, BitConverter.ToSingle(floats, 44), 4);
    }

    [Fact]
    public void Sound_UnknownFormat_IsNull()
    {
        Assert.Null(ToastSound.Scale(new byte[100], 0.5));
        Assert.Null(ToastSound.Scale([1, 2], 0.5));
        Assert.Null(ToastSound.Scale(Wav(4, 17, 1, 2, 3, 4), 0.5)); // ADPCM
    }

    [Fact]
    public void Config_KeepsRecording_AndRunsMini()
    {
        var config = new ToastConfig { Recording = true, ClipSound = @"C:\Töne\0 Clippy.wav", ClipSoundVolume = 35 };
        var again = ToastConfig.Parse(config.Serialize());
        Assert.True(again.Recording);
        Assert.True(again.Active);
        Assert.Equal((@"C:\Töne\0 Clippy.wav", 35), (again.ClipSound, again.ClipSoundVolume));
        Assert.False(ToastConfig.Parse("aufnahme=0").Active);
    }

    [Theory]
    [InlineData(ToastSignal.ClipError)]
    [InlineData(ToastSignal.Problem)]
    [InlineData(ToastSignal.State)]
    [InlineData(ToastSignal.Config)]
    public void Signals_OfTheRecorder(string name)
    {
        var signal = ToastSignal.Parse($"event={name}\ntext=Kein Platz = voll\nsource=clippy\n")!;
        Assert.Equal((name, "Kein Platz = voll", true), (signal.Event, signal.Text, signal.FromRecorder));
        Assert.False(ToastSignal.Parse("event=clip")!.FromRecorder);
    }
}

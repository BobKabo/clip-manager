using ClipManager.Core.Recording;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Tests;

/// <summary>Mikro-Warnung: Einstellungen und Designs.</summary>
public partial class ToastEdgeTests
{
    [Fact]
    public void Mic_Config_DefaultsAndRoundTrip()
    {
        var c = ToastConfig.Parse("an=1");
        Assert.Equal((false, "mikro", 5.0, true), (c.MicEnabled, c.MicDesign, c.MicMinutes, c.MicSymbol));

        var back = ToastConfig.Parse(new ToastConfig { MicEnabled = true, MicDesign = "mikrowolf", MicMinutes = 12, MicSymbol = false }.Serialize());
        Assert.Equal((true, "mikrowolf", 12.0, false), (back.MicEnabled, back.MicDesign, back.MicMinutes, back.MicSymbol));
        Assert.True(back.Active && !back.Enabled);
        Assert.False(new ToastConfig().Active);

        var odd = ToastConfig.Parse("mikrodesign=neon\nmikrominuten=0");
        Assert.Equal(("mikro", 1.0), (odd.MicDesign, odd.MicMinutes));
        Assert.Equal(30, ToastConfig.Parse("mikrominuten=999").MicMinutes);
    }

    [Fact]
    public void Mic_HasOwnSettings_IndependentOfClip()
    {
        var c = new ToastConfig { X = 0.2, Size = 150, Color = "#00FF00", Duration = 1, Design = "lade", Monitor = "DISPLAY1" };
        var look = c.MicLook();
        Assert.Equal((1.0, 100.0, 3.6, 0xFFFFB020), (look.X, look.Size, look.Duration, look.Colors().A));

        (look.Design, look.X, look.Y, look.Margin, look.Monitor) = ("mikroklammer", 0.5, 1, 10, "DISPLAY2");
        (look.Duration, look.Size, look.Tempo, look.Opacity, look.Color) = (6, 200, 1.5, 70, "#112233");
        c.SetMicLook(look);
        c = ToastConfig.Parse(c.Serialize());

        Assert.Equal((0.2, 150.0, 1.0, "lade", "#00FF00", "DISPLAY1"), (c.X, c.Size, c.Duration, c.Design, c.Color, c.Monitor));
        var mic = c.ForMic(c.MicDesign);
        Assert.Equal(("mikroklammer", 0.5, 1.0, 10.0, "DISPLAY2"), (mic.Design, mic.X, mic.Y, mic.Margin, mic.Monitor));
        Assert.Equal((6.0, 200.0, 1.5, 70.0, 0xFF112233), (mic.Duration, mic.Size, mic.Tempo, mic.Opacity, mic.Colors().A));

        // Symbol und „geht wieder“ sitzen genauso, laufen aber immer gleich
        var back = c.ForMic(ToastDesigns.MicBackId);
        Assert.Equal((0.5, 200.0, 1.7, 1.0, 0xFF112233), (back.X, back.Size, back.Duration, back.Tempo, back.Colors().A));
    }

    [Fact]
    public void Mic_NeverSet_StartsWhereClipIs()
    {
        var c = ToastConfig.Parse("x=0\ny=1\ngroesse=150\nrand=10\nmonitor=alle\nfarbe=#00FF00\ndauer=1\ntempo=2");
        Assert.Equal((0.0, 1.0, 150.0, 10.0, "alle"), (c.MicX, c.MicY, c.MicSize, c.MicMargin, c.MicMonitor));
        Assert.Equal(("auto", 3.6, 1.0), (c.MicColor, c.MicDuration, c.MicTempo));
    }

    /// <summary>Kurz und langsam zugleich: Der Strich durchs Mikro kommt trotzdem noch.</summary>
    [Fact]
    public void Mic_ShortAndSlow_StillShowsStrike()
    {
        var c = ToastConfig.Parse("mikrodauer=0.1\nmikrotempo=0.5");
        Assert.Equal(2, c.MicDuration);
        Assert.Equal(4, c.ForMic("mikro").Duration);
    }

    [Fact]
    public void Mic_Designs_AreTheOnesKevPicked_AndNotInClipList()
    {
        Assert.Equal(["mikro", "mikrowolf", "mikroklammer"], ToastDesigns.Mic.Select(d => d.Id));
        Assert.DoesNotContain(ToastDesigns.All, d => d.Id.StartsWith("mikro", StringComparison.Ordinal));
        // Das Symbol steht still: nie neu zeichnen
        var symbol = ToastDesigns.Find(ToastDesigns.MicSymbolId);
        Assert.Equal(ToastRenderer.DrawTime(symbol, 0, 2), ToastRenderer.DrawTime(symbol, 1.9, 2));
    }

    /// <summary>Echtes GDI+ gibt es nur unter Windows.</summary>
    [Fact]
    public void Mic_Designs_DrawAndVanish()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var graphics = new ToastGraphics();
        foreach (var id in ToastDesigns.Mic.Select(d => d.Id).Concat([ToastDesigns.MicSymbolId, ToastDesigns.MicBackId]))
        {
            var config = new ToastConfig().ForMic(id);
            var (a, b) = config.Colors();
            using var r = new ToastRenderer(config, ToastLayout.Compute(config, ToastDesigns.Find(id), new ToastRect(0, 0, 1920, 1080)),
                new ToastScene(a, b, "", "", null, null, "", 0, 0));
            int Visible()
            {
                var pixels = new byte[r.Canvas.Stride * r.Canvas.Height];
                System.Runtime.InteropServices.Marshal.Copy(r.Canvas.Pixels, pixels, 0, pixels.Length);
                return Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[i * 4 + 3] > 40);
            }

            Assert.True(r.Draw(0) || id != ToastDesigns.MicSymbolId);
            r.Draw(config.Duration / 2);
            Assert.True(Visible() > 1000, $"{id}: {Visible()}");
            r.Draw(config.Duration);
            Assert.True(Visible() < 60 || id == ToastDesigns.MicSymbolId, $"{id} am Ende noch da: {Visible()}");
        }
    }

    [Theory]
    [InlineData("event=mic\nseconds=300\ntitle=Rust", "mic", 300)]
    [InlineData("event=micok\nseconds=-5", "micok", 0)]
    [InlineData("event=micoff", "micoff", 0)]
    [InlineData("event=mictest\nseconds=x", "mictest", 0)]
    public void Mic_Signal_IsRead(string text, string name, int seconds)
    {
        var s = ToastSignal.Parse(text)!;
        Assert.Equal((name, seconds), (s.Event, s.Seconds));
    }

    // ---------- Grenzwerte und Kombinationen ----------

    private static readonly ToastRect[] MicMonitors =
    [
        FullHd, new(-2560, -200, 2560, 1440), new(1920, 0, 5120, 1440), new(0, 0, 1080, 1920), new(0, 0, 640, 360), new(0, -2160, 3840, 2160),
    ];

    private static IEnumerable<ToastDesign> AllMicDesigns =>
        ToastDesigns.Mic.Concat([ToastDesigns.Find(ToastDesigns.MicSymbolId), ToastDesigns.Find(ToastDesigns.MicBackId)]);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("30", 30)]
    [InlineData("0.9", 1)]
    [InlineData("30.4", 30)]
    [InlineData("-3", 1)]
    [InlineData("7.6", 8)]
    [InlineData("NaN", 5)]
    [InlineData("abc", 5)]
    [InlineData("", 5)]
    public void Mic_Minutes_Limits(string text, double expected) =>
        Assert.Equal(expected, ToastConfig.Parse("mikrominuten=" + text).MicMinutes);

    /// <summary>Clip-Einblendung und Mikro-Warnung sind unabhängig, das Mini-Programm läuft bei einem von beiden.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void Mic_Config_Active(bool clip, bool mic, bool active)
    {
        var c = ToastConfig.Parse(new ToastConfig { Enabled = clip, MicEnabled = mic }.Serialize());
        Assert.Equal((clip, mic, active), (c.Enabled, c.MicEnabled, c.Active));
    }

    /// <summary>Eine Mikro-Kennung ist kein Clip-Design: Die Einstellungen finden sonst keine Kachel dazu und stürzen ab.</summary>
    [Theory]
    [InlineData("mikro")]
    [InlineData("mikrosymbol")]
    [InlineData("mikrook")]
    public void Mic_Id_IsNoClipDesign(string id) =>
        Assert.Contains(ToastConfig.Parse("design=" + id).Design, ToastDesigns.All.Select(d => d.Id));

    /// <summary>Nur das Aussehen ist eigen. Verstecken gilt weiter, die Dauer übersteht das Aufräumen.</summary>
    [Fact]
    public void Mic_ForMic_KeepsRest_AndIsValid()
    {
        var clip = new ToastConfig { MicMonitor = "DISPLAY2", HideFromCapture = true, MicOpacity = 60, MicMargin = 0, MicSize = 9999, Design = "gif:weg", Duration = 8, Tempo = 0.5, Accent2 = "#0000FF" };
        foreach (var d in AllMicDesigns)
        {
            var mic = clip.ForMic(d.Id);
            Assert.Equal(("DISPLAY2", true, 60.0, 0.0, 250.0), (mic.Monitor, mic.HideFromCapture, mic.Opacity, mic.Margin, mic.Size));
            Assert.Equal(new ToastConfig().ForMic(d.Id).Colors(), mic.Colors());
            Assert.Equal(ToastDesigns.MicSeconds(d.Id) ?? 3.6, d.Seconds(mic));
            Assert.Equal(mic.Duration, mic.Clamped().Duration);
            Assert.Equal(d.Id, ToastDesigns.Find(mic.Design).Id);
        }

        Assert.Equal(9999, clip.MicSize);
    }

    /// <summary>Wie beim Clip: nie über den Monitor hinaus, und Warnung, Symbol und „geht wieder“ sitzen in derselben Ecke.</summary>
    [Fact]
    public void Mic_Layout_StaysOnEveryMonitor_InSameCorner()
    {
        foreach (var m in MicMonitors)
        foreach (var d in AllMicDesigns)
        foreach (var size in new[] { 50.0, 100, 250 })
        foreach (var margin in new[] { 0.0, 32, 200 })
        foreach (var (x, y) in new[] { (0.0, 0.0), (1, 0), (0, 1), (1, 1), (0.5, 0.5), (0.2, 0.6) })
        {
            // Die Clip-Einblendung klebt als Lasche am Rand, das darf die Mikro-Warnung nicht übernehmen
            var c = new ToastConfig { MicX = x, MicY = y, MicSize = size, MicMargin = margin, Design = "lade" }.ForMic(d.Id);
            var l = ToastLayout.Compute(c, d, m);
            var where = $"{d.Id} {size} {margin} {x}/{y} {m}: {l}";
            Assert.True(l.Window.X >= m.X && l.Window.Y >= m.Y && l.Window.Right <= m.Right && l.Window.Bottom <= m.Bottom, where);
            Assert.True(l.Box.X >= m.X - 1 && l.Box.Right <= m.Right + 1 && l.Box.Y >= m.Y - 1 && l.Box.Bottom <= m.Bottom + 1, where);
            Assert.True(l.Window.W >= 1 && l.Window.H >= 1, where);
            Assert.Equal(d.Width / d.Height, l.Box.W / l.Box.H, 6);

            var symbol = ToastLayout.Compute(c, ToastDesigns.Find(ToastDesigns.MicSymbolId), m).Box;
            var back = ToastLayout.Compute(c, ToastDesigns.Find(ToastDesigns.MicBackId), m).Box;
            Assert.Equal(symbol, back);
            if (margin < 200)
            {
                Assert.True(x != 0 || Math.Abs(symbol.X - l.Box.X) <= 1, where);
                Assert.True(x != 1 || Math.Abs(symbol.Right - l.Box.Right) <= 1, where);
                Assert.True(y != 0 || Math.Abs(symbol.Y - l.Box.Y) <= 1, where);
                Assert.True(y != 1 || Math.Abs(symbol.Bottom - l.Box.Bottom) <= 1, where);
            }
        }
    }

    /// <summary>Rein- und Rausbewegung laufen, dazwischen steht das Bild. „Geht wieder“ läuft ganz durch, das Symbol gar nicht.</summary>
    [Fact]
    public void Mic_DrawTime_AnimatesStartAndEnd()
    {
        foreach (var d in AllMicDesigns)
        {
            var duration = ToastDesigns.MicSeconds(d.Id) ?? 3.6;
            var last = 0.0;
            for (var t = 0.0; t <= duration; t += 1 / 240.0)
            {
                var drawn = ToastRenderer.DrawTime(d, t, duration);
                Assert.True(drawn >= last && drawn <= t, $"{d.Id} {t}: {drawn}");
                Assert.True(d.Id == ToastDesigns.MicSymbolId || (t > d.StillFrom && t < duration - d.StillTail) || drawn == t, $"{d.Id} {t}: {drawn}");
                last = drawn;
            }

            Assert.True(d.Id == ToastDesigns.MicBackId || d.StillFrom < duration - d.StillTail, $"{d.Id} steht nie still");
        }
    }

    [Fact]
    public void Mic_Signal_RoundTrip_AndUnknownEvents()
    {
        foreach (var name in new[] { ToastSignal.MicSilent, ToastSignal.MicBack, ToastSignal.MicOff, ToastSignal.MicTest })
        {
            var s = new ToastSignal(name, Title: "Jötunn: Größe", Seconds: 1800);
            Assert.Equal(s, ToastSignal.Parse(System.Text.Encoding.UTF8.GetString(s.ToBytes())));
        }

        Assert.Null(ToastSignal.Parse("event=mikro\nseconds=300"));
        Assert.Null(ToastSignal.Parse("event=MIC"));
        Assert.Null(ToastSignal.Parse("seconds=300"));
        Assert.Equal(0, ToastSignal.Parse("event=mic\nseconds=99999999999")!.Seconds);
        Assert.Equal(300, ToastSignal.Parse("event=mic\r\nseconds=300\r\n")!.Seconds);
    }

}

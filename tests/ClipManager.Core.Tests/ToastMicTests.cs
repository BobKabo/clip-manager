using ClipManager.Core.Obs;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Tests;

/// <summary>Mikro-Warnung: Einstellungen, Designs und der Teil des OBS-Skripts, der das Mikro prüft.</summary>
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
    public void Mic_UsesPlaceOfClip_ButOwnLook()
    {
        var clip = new ToastConfig { X = 0.2, Y = 1, Size = 150, Color = "#00FF00", Duration = 1, Tempo = 2, Design = "lade" };
        var mic = clip.ForMic("mikroklammer");
        Assert.Equal((0.2, 1.0, 150.0), (mic.X, mic.Y, mic.Size));
        Assert.Equal((0xFFFFB020, 3.6, 1.0), (mic.Colors().A, mic.Duration, mic.Tempo));
        Assert.Equal("mikroklammer", ToastDesigns.Find(mic.Design).Id);
        Assert.Equal("lade", clip.Design);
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

    [Fact]
    public void Lua_Mic_ReportsEveryTenSeconds_UntilSoundIsBack()
    {
        if (RunLua("""
            captures = { { hooked = true, audio = true, exe = "RustClient.exe", title = "Rust" } }
            timers[1]()
            mics = { { name = "Mikro ü", level = 0 } }
            seconds(29)
            mics[1].level = 0.0005
            seconds(1)
            mics[1].level = 0
            seconds(9)
            """) is not { } r)
        {
            return;
        }

        Assert.Equal([("mic", 10), ("mic", 20), ("micok", 29)], r.Signals.Select(s => (s.Event, s.Seconds)));
        Assert.All(r.Signals, s => Assert.Equal("Rust", s.Title));
    }

    /// <summary>Alles, was in der Aufnahme keinen Ton ergibt, zählt; alles, was normal still ist, nicht.</summary>
    [Theory]
    [InlineData("{ name = 'M', level = 0.5 }", MicState.Ok)]
    [InlineData("{ name = 'M', level = 0.00003 }", MicState.Silent)] // nur digitale Null
    [InlineData("{ name = 'M', level = 0.5, muted = true }", MicState.Silent)]
    [InlineData("{ name = 'M', level = 0.5, pending = true }", MicState.Silent)] // abgesteckt
    [InlineData("{ name = 'M', level = 0.5, off = true }", MicState.Silent)] // nicht in der Szene
    [InlineData("{ name = 'M', level = 0.5, mixers = 0 }", MicState.Silent)]
    [InlineData("{ name = 'M', level = 0.5, on = 2, mixers = 5 }", MicState.Ok)] // Spur 1 wird nicht aufgenommen, Spur 3 schon
    [InlineData("{ name = 'M', level = 0.5, on = 2, mixers = 1 }", MicState.Silent)]
    [InlineData("{ name = 'M', ptt = true }", MicState.Ok)] // Sprechtaste
    [InlineData("{ name = 'M', ptt = true, muted = true }", MicState.Silent)]
    [InlineData("{ name = 'M' }, { name = 'N', level = 0.5 }", MicState.Ok)] // eins von zweien reicht
    [InlineData("{ name = 'M', level = 0.5 }, { name = 'N' }", MicState.Ok)]
    [InlineData("{ name = 'M' }, { name = 'N' }", MicState.Silent)]
    [InlineData("{ name = 'Desktop', id = 'wasapi_output_capture' }", MicState.None)]
    [InlineData("", MicState.None)]
    [InlineData("{ name = 'M', broken = true }", MicState.Unknown)] // neue OBS-Version ohne diese Funktion
    public void Lua_Mic_KnowsWhatIsSilent(string mics, MicState expected)
    {
        if (RunLua($$"""
            mics = { {{mics}} }
            seconds(12)
            timers[1]()
            """) is not { } r)
        {
            return;
        }

        Assert.Equal(expected, GameAudioStatus.Parse(r.Status, DateTimeOffset.FromUnixTimeSeconds(1800000000)).Mic);
        Assert.Equal(expected == MicState.Silent ? ["mic"] : [], r.Signals.Select(s => s.Event));
    }

    [Fact]
    public void Lua_Mic_OnlyWhileRecording_StartsAtZero_EndsQuietly()
    {
        if (RunLua("""
            mics = { { name = "M" } }
            recording = false
            seconds(60)
            recording = true
            seconds(12)
            recording = false
            seconds(60)
            recording = true
            seconds(10)
            script_unload()
            """) is not { } r)
        {
            return;
        }

        Assert.Equal([("mic", 10), ("micoff", 12), ("mic", 10), ("micoff", 10)], r.Signals.Select(s => (s.Event, s.Seconds)));
    }
}

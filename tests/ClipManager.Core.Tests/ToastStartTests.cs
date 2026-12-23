using ClipManager.Core.Obs;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Tests;

/// <summary>„Recording: Spiel“ beim Spielstart: Einstellungen, Designs und der Teil des OBS-Skripts, der den Start erkennt.</summary>
public partial class ToastEdgeTests
{
    private const string Valorant = """captures = { { hooked = true, audio = true, exe = "VALORANT-Win64-Shipping.exe", title = "VALORANT  " } }""";

    private static void StartsAre(string scenario, params string[] games)
    {
        if (RunLua(Valorant + "\n" + scenario) is { } r)
        {
            Assert.Equal(games, r.Signals.Where(s => s.Event == ToastSignal.Start).Select(s => s.Game));
        }
    }

    [Fact]
    public void Lua_Start_ComesOnce_WithNameAndExactTitle()
    {
        if (RunLua(Valorant + "\nwatch(60)") is not { } r)
        {
            return;
        }

        Assert.Equal([new ToastSignal(ToastSignal.Start, "Valorant", "VALORANT  ")], r.Signals);
        Assert.True(GameAudioStatus.Parse(r.Status, DateTimeOffset.FromUnixTimeSeconds(1800000060)).CanSignalStart);
    }

    [Fact]
    public void Lua_Start_WaitsAMoment() => StartsAre("watch(3)");

    [Fact]
    public void Lua_Start_TabbingOutAndIn_IsQuiet() => StartsAre("""
        watch(10)
        for _ = 1, 3 do
            captures[1].hooked = false
            watch(20)
            captures[1].hooked = true
            watch(10)
        end
        """, "Valorant");

    /// <summary>„Beliebige Vollbildanwendung“ springt beim Tabben auf ein anderes Programm und zurück.</summary>
    [Fact]
    public void Lua_Start_SwitchingBetweenTwoGames_EachOnce() => StartsAre("""
        local a = captures
        local b = { { hooked = true, audio = true, exe = "RustClient.exe", title = "Rust" } }
        watch(10)
        captures, pid = b, 200
        watch(10)
        captures, pid = a, 100
        watch(10)
        captures, pid = b, 200
        watch(10)
        """, "Valorant", "Rust");

    [Fact]
    public void Lua_Start_GameRestarted_ComesAgain_ClosingIsQuiet() => StartsAre("""
        watch(10)
        captures = {}
        watch(10)
        captures, pid = { { hooked = true, audio = true, exe = "VALORANT-Win64-Shipping.exe", title = "VALORANT  " } }, 101
        watch(10)
        captures = {}
        watch(60)
        """, "Valorant", "Valorant");

    [Fact]
    public void Lua_Start_OnlyWhileRecording() => StartsAre("recording = false watch(60)");

    [Fact]
    public void Lua_Start_RecordingBeginsLater_ComesThen() => StartsAre("recording = false watch(60) recording = true watch(1)", "Valorant");

    /// <summary>Aufnahme zwischendurch aus und an: Man ist nicht neu ins Spiel gegangen.</summary>
    [Fact]
    public void Lua_Start_RecordingToggled_SameGame_IsQuiet() => StartsAre("watch(5) recording = false watch(5) recording = true watch(5)", "Valorant");

    /// <summary>Fenster nicht zu finden: kurze Pause = Tabben, lange Pause = neu gestartet.</summary>
    [Theory]
    [InlineData(100, 1)]
    [InlineData(700, 2)]
    public void Lua_Start_ProcessUnknown(int pause, int times) => StartsAre($$"""
        pid = 0
        watch(10)
        captures[1].hooked = false
        watch({{pause}})
        captures[1].hooked = true
        watch(10)
        """, Enumerable.Repeat("Valorant", times).ToArray());

    /// <summary>OBS kennt nur den Titel vom Einhaken. Ändert das Spiel ihn, bevor aufgenommen wird, muss ein Neustart trotzdem auffallen.</summary>
    [Fact]
    public void Lua_Start_TitleChangesLater_RestartIsSeen() => StartsAre("""
        recording = false
        watch(1)
        window_title = "VALORANT 60 FPS"
        watch(20)
        recording = true
        watch(10)
        captures[1].hooked = false
        watch(20)
        captures[1].hooked, pid, window_title = true, 200, nil
        watch(10)
        """, "Valorant", "Valorant");

    [Fact]
    public void Lua_Start_ClippyItself_IsNoGame() => StartsAre("""captures[1].exe = "ClipManager.exe" watch(10)""");

    /// <summary>Wechselt das Spiel in der Wartezeit (Starter, dann das Spiel), zählen die 3 s für das neue von vorn.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4, "Rust")]
    public void Lua_Start_GameChangesWhileWaiting(int seconds, params string[] games) => StartsAre($$"""
        watch(3)
        captures, pid = { { hooked = true, audio = true, exe = "RustClient.exe", title = "Rust" } }, 200
        watch({{seconds}})
        """, games);

    /// <summary>OBS bekommt das Spiel nie länger als 2 s zu fassen: Die Zeiten zählen nicht zusammen.</summary>
    [Fact]
    public void Lua_Start_FlickeringCapture_IsQuiet() => StartsAre("""
        for _ = 1, 10 do
            captures[1].hooked = true
            watch(3)
            captures[1].hooked = false
            watch(1)
        end
        """);

    /// <summary>Mini-Programm kommt erst mitten im Spiel dazu: nicht verspätet melden, das nächste Spiel aber schon.</summary>
    [Fact]
    public void Lua_Start_MiniStartsLater_OnlyNextGame() => StartsAre("""
        mini = false
        watch(10)
        mini = true
        watch(60)
        captures, pid = { { hooked = true, audio = true, exe = "RustClient.exe", title = "Rust" } }, 200
        watch(10)
        """, "Rust");

    [Fact]
    public void Lua_Start_UnloadWhileWaiting_IsQuiet() => StartsAre("""
        watch(3)
        script_unload()
        assert(#timers == 0, "Takt läuft weiter")
        """);

    /// <summary>Clip in der Wartezeit und danach: Der Start kommt trotzdem genau einmal, mit demselben Namen (Umlaute, gekürzt ohne halbes Zeichen).</summary>
    [Fact]
    public void Lua_Start_AndClips_SameNameWithUmlauts()
    {
        const string title = "Größenwahn™: Üble Mächte über Köln Überall";
        if (RunLua($$"""
            captures = { { hooked = true, audio = true, exe = "Größe.exe", title = "{{title}}" } }
            watch(3)
            save("F:/Replay 2026-12-22 18-52-03.mp4")
            watch(5)
            save("F:/Replay 2026-12-22 18-52-08.mp4")
            """) is not { } r)
        {
            return;
        }

        Assert.Equal([ToastSignal.Clip, ToastSignal.Start, ToastSignal.Clip], r.Signals.Select(s => s.Event));
        Assert.All(r.Signals, s => Assert.Equal(("Größenwahn Üble Mächte über Köln", title), (s.Game, s.Title)));
    }

    /// <summary>Beide Prüfungen laufen nebeneinander, wie in OBS: Spielstart stört das Zählen beim stillen Mikro nicht.</summary>
    [Fact]
    public void Lua_Start_BesideSilentMic()
    {
        if (RunLua(Valorant + """

            mics = { { name = "M" } }
            for _ = 1, 20 do
                watch(1)
                seconds(1, 0)
            end
            """) is not { } r)
        {
            return;
        }

        Assert.Equal([(ToastSignal.Start, 0), (ToastSignal.MicSilent, 10), (ToastSignal.MicSilent, 20)], r.Signals.Select(s => (s.Event, s.Seconds)));
    }

    // ---------- Einstellungen ----------

    [Fact]
    public void Start_Config_OffByDefault_AndRoundTrip()
    {
        var c = ToastConfig.Parse("an=1");
        Assert.Equal((false, "Recording", "recneon", 3.4), (c.StartEnabled, c.StartText, c.StartLook.Design, c.StartLook.Duration));
        Assert.Equal(ToastBox.Default, c.StartBox());

        var look = new ToastLook("recmodul", 0.25, 1, 10, "DISPLAY2", 5, 150, 1.5, 70, "#112233");
        var back = ToastConfig.Parse(new ToastConfig
        {
            StartEnabled = true, StartText = "Läuft", StartLook = look,
            StartBoxColor = "#000000", StartBoxOpacity = 40, StartTextColor = "#FFD257", StartDot = false,
        }.Serialize());
        Assert.Equal((true, "Läuft", look), (back.StartEnabled, back.StartText, back.StartLook));
        Assert.Equal(new ToastBox(0xFF000000, 0.4, 0xFFFFD257, false), back.StartBox());
        Assert.True(back.Active && !back.Enabled && !back.MicEnabled);
    }

    /// <summary>Clip und Mikro behalten ihre Werte, wenn am Spielstart etwas geändert wird.</summary>
    [Fact]
    public void Start_HasOwnSettings_IndependentOfClipAndMic()
    {
        var c = new ToastConfig { X = 0.2, Size = 150, Color = "#00FF00", Duration = 1, Design = "lade", Text = "Clip!", HideFromCapture = true };
        var look = c.ForStart();
        Assert.Equal(("recneon", "Recording", 1.0, 100.0, 0xFFFF2F3F, 0xFFFF7A4D),
            (look.Design, look.DisplayText, look.X, look.Size, look.Colors().A, look.Colors().B));
        Assert.True(look.HideFromCapture);

        (look.Design, look.X, look.Y, look.Margin, look.Monitor) = ("recpille", 0.5, 1, 10, "DISPLAY2");
        (look.Duration, look.Size, look.Tempo, look.Opacity, look.Color) = (6, 200, 1.5, 70, "#112233");
        c.SetStartLook(look);
        c = ToastConfig.Parse(c.Serialize());
        Assert.Equal((0.2, 150.0, 1.0, "lade", "#00FF00", "Clip!", "mikro", 1.0),
            (c.X, c.Size, c.Duration, c.Design, c.Color, c.Text, c.MicDesign, c.MicX));
        Assert.Equal(new ToastLook("recpille", 0.5, 1, 10, "DISPLAY2", 6, 200, 1.5, 70, "#112233"), c.StartLook);
        Assert.Equal(0xFF112233, c.ForStart().Colors().A);
    }

    [Fact]
    public void Start_NeverSet_StartsWhereClipIs()
    {
        var s = ToastConfig.Parse("x=0\ny=1\ngroesse=150\nrand=10\nmonitor=alle\ndeckkraft=80\nfarbe=#00FF00\ndauer=1\ntempo=2").StartLook;
        Assert.Equal(new ToastLook("recneon", 0, 1, 10, "alle", 3.4, 150, 1, 80, "auto"), s);
    }

    [Theory]
    [InlineData("startkastendeckkraft=0", null, 0.0)]
    [InlineData("startkastendeckkraft=-1", null, null)]
    [InlineData("startkastendeckkraft=250", null, 1.0)]
    [InlineData("startkastendeckkraft=NaN", null, null)]
    [InlineData("startkasten=schwarz", null, null)]
    [InlineData("startkasten=#ffffff\nstartkastendeckkraft=50", 0xFFFFFFFF, 0.5)]
    public void Start_Box_Limits(string text, uint? color, double? opacity)
    {
        var box = ToastConfig.Parse(text).StartBox();
        Assert.Equal((color, opacity), (box.Color, box.BoxOpacity));
    }

    [Theory]
    [InlineData("startdesign=neon", "recneon", 3.4)] // Clip-Design
    [InlineData("startdesign=gif:abc\nstartdauer=0.5", "recneon", 2)]
    [InlineData("startdesign=recwolf\nstartdauer=99", "recwolf", 8)]
    public void Start_Look_Limits(string text, string design, double duration)
    {
        var s = ToastConfig.Parse(text).StartLook;
        Assert.Equal((design, duration), (s.Design, s.Duration));
    }

    [Fact]
    public void Start_EmptyWord_IsRecording() => Assert.Equal("Recording", new ToastConfig { StartText = " " }.ForStart().DisplayText);

    // ---------- Designs ----------

    [Fact]
    public void Start_Designs_AreTheOnesKevPicked_AndNowhereElse()
    {
        Assert.Equal([
            "recneon", "recpille", "reclasche", "recwolf", "recglitch", "recmodul",
            "reclinie", "recring", "reckante", "rectippen", "recwechsel", "reckontur", "recstaub", "reclicht", "recsturm", "recfinale",
        ], ToastDesigns.Start.Select(d => d.Id));
        Assert.DoesNotContain(ToastDesigns.All.Concat(ToastDesigns.Mic), d => d.Id.StartsWith("rec", StringComparison.Ordinal));
        Assert.All(ToastDesigns.Start, d => Assert.Same(d, ToastDesigns.Find(d.Id)));
        Assert.Equal("neon", ToastConfig.Parse("design=recneon").Design);
    }

    [Fact]
    public void Start_Layout_StaysOnEveryMonitor()
    {
        foreach (var m in MicMonitors)
        foreach (var d in ToastDesigns.Start)
        foreach (var size in new[] { 50.0, 100, 250 })
        foreach (var (x, y) in new[] { (0.0, 0.0), (1, 0), (0, 1), (1, 1), (0.5, 0.5), (0.2, 0.6) })
        {
            var c = new ToastConfig { StartLook = new ToastLook(d.Id, x, y, 32, "spiel", 3, size, 1, 100, "auto") }.ForStart();
            var l = ToastLayout.Compute(c, d, m);
            var where = $"{d.Id} {size} {x}/{y} {m}: {l}";
            Assert.True(l.Window.X >= m.X && l.Window.Y >= m.Y && l.Window.Right <= m.Right && l.Window.Bottom <= m.Bottom, where);
            Assert.True(l.Box.X >= m.X - 1 && l.Box.Right <= m.Right + 1 && l.Box.Y >= m.Y - 1 && l.Box.Bottom <= m.Bottom + 1, where);
        }
    }

    /// <summary>
    /// Kürzeste Dauer und langsamstes Tempo zugleich: Die Animation braucht trotzdem ihre Mindestzeit, sonst ist sie schon beim
    /// Verschwinden, bevor der Name da ist („Punkt klappt auf“, „Spielmodul“). Bei der Mikro-Warnung ist es genauso gelöst.
    /// </summary>
    [Fact]
    public void Start_ShortAndSlow_StillShowsName()
    {
        foreach (var d in ToastDesigns.Start)
        {
            var c = ToastConfig.Parse($"startdesign={d.Id}\nstartdauer=2\nstarttempo=0.5").ForStart();
            var played = d.Seconds(c) * c.Tempo;
            Assert.True(played >= ToastDesigns.StartShortest, $"{d.Id}: nur {played} s der Animation");
        }
    }

    /// <summary>Zeichenzeit läuft nie zurück, Anfang und Ende bewegen sich, dazwischen wird nicht neu gezeichnet.</summary>
    [Fact]
    public void Start_DrawTime_StandsStillInTheMiddle()
    {
        foreach (var d in ToastDesigns.Start)
        foreach (var duration in new[] { ToastDesigns.StartShortest, 3.4, 8 })
        {
            var last = 0.0;
            for (var t = 0.0; t <= duration; t += 1 / 240.0)
            {
                var drawn = ToastRenderer.DrawTime(d, t, duration);
                var still = t > d.StillFrom && t < duration - d.StillTail;
                Assert.True(drawn >= last && drawn <= t, $"{d.Id} {duration} {t}: {drawn}");
                Assert.True(still ? drawn == d.StillFrom : t - drawn < 1.001 / d.FrameRate, $"{d.Id} {duration} {t}: {drawn}");
                last = drawn;
            }

            // Beim Ring läuft die Zeit ab, beim Tippen blinkt der Cursor
            var alwaysMoves = d.Id is "recring" or "rectippen";
            Assert.True(alwaysMoves || duration < 3 || d.StillFrom < duration - d.StillTail, $"{d.Id} steht nie still");
        }
    }

    /// <summary>Echtes GDI+ gibt es nur unter Windows. Jedes Design mit und ohne Kasten, kurzer und viel zu langer Name.</summary>
    [Fact]
    public void Start_Designs_DrawAndVanish()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var graphics = new ToastGraphics();
        foreach (var d in ToastDesigns.Start)
        foreach (var box in new[] { "", "startkastendeckkraft=0\nstartpunkt=0", "startkasten=#FFFFFF\nstartkastendeckkraft=50" })
        foreach (var game in new[] { "Rust", "Warhammer 40.000: Space Marine 2 – Ultimate Edition" })
        {
            var config = ToastConfig.Parse($"startdesign={d.Id}\n{box}").ForStart();
            var (a, b) = config.Colors();
            using var r = new ToastRenderer(config, ToastLayout.Compute(config, d, FullHd),
                new ToastScene(a, b, config.DisplayText, game, null, null, "", 0, 0));
            int Visible()
            {
                var pixels = new byte[r.Canvas.Stride * r.Canvas.Height];
                System.Runtime.InteropServices.Marshal.Copy(r.Canvas.Pixels, pixels, 0, pixels.Length);
                return Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[i * 4 + 3] > 40);
            }

            r.Draw(config.Duration / 2);
            Assert.True(Visible() > 500, $"{d.Id} {box} {game}: {Visible()}");
            r.Draw(config.Duration);
            Assert.True(Visible() < 60, $"{d.Id} {box} {game} am Ende noch da: {Visible()}");
        }
    }

    [Fact]
    public void Start_Signal_RoundTrip()
    {
        foreach (var name in new[] { ToastSignal.Start, ToastSignal.StartTest })
        {
            var s = new ToastSignal(name, "Überwatch", "Overwatch  ");
            Assert.Equal(s, ToastSignal.Parse(System.Text.Encoding.UTF8.GetString(s.ToBytes())));
        }
    }

    /// <summary>Namen stehen in Lua und C# doppelt: läuft auch ohne luajit (Windows auf GitHub).</summary>
    [Fact]
    public void Lua_Start_UsesSameNames() => Assert.Contains($"event={ToastSignal.Start}", File.ReadAllText(RepoFile("obs", Script)));
}

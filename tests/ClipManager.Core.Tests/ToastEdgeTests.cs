using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClipManager.Core.Obs;
using ClipManager.Core.Settings;
using ClipManager.Core.Toast;
using ClipManager.Core.Updates;

namespace ClipManager.Core.Tests;

/// <summary>
/// Randfälle der Clip-Einblendung, vor allem die Stellen, an denen zwei Programme zueinander passen müssen:
/// OBS-Skript (Lua) ↔ Mini-Programm, Clippy ↔ Installer, Clippy ↔ Szenensammlung von OBS.
/// </summary>
public partial class ToastEdgeTests
{
    private const string Script = "spiel-erfassung.lua";
    private static readonly ToastRect FullHd = new(0, 0, 1920, 1080);

    // ---------- Einstellungsdatei ----------

    /// <summary>Clippy ändert etwas, während das Tray-Menü offen ist: beides bleibt erhalten.</summary>
    [Fact]
    public void Config_Update_ChangesOnlyOneValue()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ToastConfig.FileName);
        new ToastConfig { Enabled = true, Design = "klappe", X = 0.3 }.Save(path);
        ToastConfig.Update(path, c => c.Paused = true);
        var c = ToastConfig.Load(path);
        Assert.Equal((true, true, "klappe", 0.3), (c.Enabled, c.Paused, c.Design, c.X));
    }

    /// <summary>Datei nicht lesbar: lieber gar nichts speichern als alles mit Standardwerten überschreiben.</summary>
    [Fact]
    public void Config_Update_LockedFile_KeepsEverything()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ToastConfig.FileName);
        new ToastConfig { Enabled = true, Design = "klappe" }.Save(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => ToastConfig.Update(path, c => c.Paused = true));
        }

        Assert.Equal(("klappe", false), (ToastConfig.Load(path).Design, ToastConfig.Load(path).Paused));
    }

    /// <summary>Manche Spiele haben Leerzeichen am Ende des Titels, das Fenster findet man nur mit dem genauen Text.</summary>
    [Fact]
    public void Signal_KeepsSpacesInTitle() =>
        Assert.Equal("VALORANT  ", ToastSignal.Parse("event=clip\ntitle=VALORANT  \r\n")!.Title);

    /// <summary>Von Hand oder per PowerShell geschrieben: BOM, Windows-Zeilenenden, Großschreibung, unbekannte Einträge.</summary>
    [Fact]
    public void Config_ReadsForeignFileFormat()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "Überordner ä", ToastConfig.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "AN=1\r\n design = bild \r\nneu_in_v2=7\r\ntext=Größe\r\ndauer=2\r\ndauer=3\r\n", new UTF8Encoding(true));
        var c = ToastConfig.Load(path);
        Assert.True(c.Enabled);
        Assert.Equal(("bild", "Größe", 3), (c.Design, c.Text, c.Duration));

        // Überschreiben geht, und es bleibt keine Zwischendatei liegen
        c.Text = "Zweiter";
        c.Save(path);
        Assert.Equal("Zweiter", ToastConfig.Load(path).Text);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void Config_LockedFile_GivesDefaults()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ToastConfig.FileName);
        new ToastConfig { Enabled = true }.Save(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(new ToastConfig().Serialize(), ToastConfig.Load(path).Serialize());
        }

        Assert.True(ToastConfig.Load(path).Enabled);
    }

    /// <summary>Genau auf der Grenze bleibt der Wert, Speichern bringt Unsinn in Ordnung, ohne das Original zu ändern.</summary>
    [Fact]
    public void Config_KeepsLimitValues_AndSaveCleansUp()
    {
        foreach (var text in new[] { "dauer=1\ngroesse=50\ntempo=0.5\ndeckkraft=20\nrand=0\nx=0\ny=0", "dauer=8\ngroesse=250\ntempo=2\ndeckkraft=100\nrand=200\nx=1\ny=1" })
        {
            Assert.All(text.Split('\n'), line => Assert.Contains(line + "\n", ToastConfig.Parse(text).Serialize()));
        }

        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ToastConfig.FileName);
        var c = new ToastConfig { X = double.NaN, Size = 9999, Color = "#ab12cd", Monitor = " " };
        c.Save(path);
        var saved = ToastConfig.Load(path);
        Assert.Equal((1, 250, "#AB12CD", ToastConfig.MonitorGame), (saved.X, saved.Size, saved.Color, saved.Monitor));
        Assert.Equal(9999, c.Size);
    }

    [Theory]
    [InlineData("#12345", "#010203", "", 0xFF010203u, 0xFF676768u)]
    [InlineData("auto", "kaputt", "#010203", 0xFFF0203Au, 0xFFB41FD6u)]
    [InlineData("auto", "#FFFFFF", "#+12345", 0xFFFFFFFFu, 0xFFFFFFFFu)]
    [InlineData("#abcdef", "#010203", "#040506", 0xFFABCDEFu, 0xFFCDE1F5u)]
    public void Config_BadColors_FallBack(string color, string accent, string accent2, uint a, uint b) =>
        Assert.Equal((a, b), new ToastConfig { Color = color, Accent = accent, Accent2 = accent2 }.Colors());

    // ---------- Nachricht ----------

    [Fact]
    public void Signal_EdgeCases()
    {
        // Mit Nullzeichen am Ende, Windows-Zeilenenden, fehlenden Angaben
        Assert.Equal(new ToastSignal(ToastSignal.Clip, "Rust"), ToastSignal.Parse("event=clip\r\ngame=Rust\r\n\0"));
        Assert.Equal(new ToastSignal(ToastSignal.Test), ToastSignal.Parse("event=test"));

        // Ein Zeilenumbruch im Fenstertitel darf keine anderen Angaben unterschieben
        var evil = new ToastSignal(ToastSignal.Clip, "a\nevent=test", "b\r\npath=C:/falsch.mp4", "C:/richtig.mp4");
        var read = ToastSignal.Parse(Encoding.UTF8.GetString(evil.ToBytes()))!;
        Assert.Equal((ToastSignal.Clip, "a event=test", "C:/richtig.mp4"), (read.Event, read.Game, read.Path));
    }

    // ---------- Platz auf dem Monitor ----------

    /// <summary>
    /// Die Seiten-Lasche „klebt am Rand“ (Beschreibung in den Einstellungen): ihre Außenseite ist gerade abgeschnitten, frei
    /// im Bild sieht das kaputt aus. Beim Ziehen oder nach dem Wechsel von einem anderen Design kann X aber alles zwischen 0 und 1 sein.
    /// </summary>
    [Theory]
    [InlineData(0.05)]
    [InlineData(0.2)]
    [InlineData(0.33)]
    [InlineData(0.67)]
    [InlineData(0.8)]
    [InlineData(0.95)]
    public void Layout_TabSticksToEdge_FromAnyPlace(double x)
    {
        var box = ToastLayout.Compute(new ToastConfig { X = x, Y = 0.5 }, ToastDesigns.Find("lade"), FullHd).Box;
        if (x < 0.5)
        {
            Assert.Equal(0, box.X, 0);
        }
        else
        {
            Assert.Equal(1920, box.Right, 0);
        }
    }

    /// <summary>Beim Ziehen muss die Einblendung da bleiben, wo die Maus ist (bis auf das Einrasten), auch auf dem Monitor links daneben.</summary>
    [Fact]
    public void Layout_DraggingKeepsPlace_OnEveryMonitor()
    {
        foreach (var m in new[] { FullHd, new ToastRect(-2560, -200, 2560, 1440), new ToastRect(1920, 0, 5120, 1440), new ToastRect(0, 0, 1080, 1920) })
        foreach (var d in ToastDesigns.All.Where(d => !d.Edge))
        foreach (var size in new[] { 50.0, 100, 250 })
        foreach (var margin in new[] { 0.0, 32, 200 })
        foreach (var place in new[] { 0.1, 0.25, 0.4, 0.62, 0.9 })
        {
            var c = new ToastConfig { X = place, Y = place, Size = size, Margin = margin };
            var box = ToastLayout.Compute(c, d, m).Box;
            (c.X, c.Y) = ToastLayout.FromPosition(c, d, m, box.X, box.Y);
            var again = ToastLayout.Compute(c, d, m).Box;
            Assert.True(Math.Abs(again.X - box.X) <= 1 && Math.Abs(again.Y - box.Y) <= 1, $"{d.Id} {size} {margin} {place} {m}: {box} -> {again}");
        }
    }

    /// <summary>
    /// Im stehenden Teil wird nicht gezeichnet, aber Rein- und Rausbewegung müssen bei jeder erlaubten Dauer und jedem Tempo laufen
    /// (auch wenn die Dauer kürzer ist als die Animation), und die Zeit läuft nie rückwärts.
    /// </summary>
    [Fact]
    public void Renderer_TimeNeverRunsBack_AndEndIsAlwaysAnimated()
    {
        foreach (var design in ToastDesigns.All)
        foreach (var duration in new[] { 0.5, 1, 2.8, 16 })
        {
            var last = 0.0;
            for (var t = 0.0; t <= duration; t += 1 / 240.0)
            {
                var drawn = ToastRenderer.DrawTime(design, t, duration);
                Assert.True(drawn >= last && drawn <= t, $"{design.Id} {duration} {t}: {drawn}");
                var moving = t <= design.StillFrom || t >= duration - design.StillTail;
                Assert.True(!moving || t - drawn < 1.0 / design.FrameRate, $"{design.Id} {duration} {t}: {drawn}");
                last = drawn;
            }
        }
    }

    [Fact]
    public void Blur_EdgesAndTinySizes()
    {
        // Schmaler als der Radius, 1 Pixel, Radius 0: nichts darf über den Speicher hinaus
        foreach (var (w, h) in new[] { (1, 1), (3, 200), (200, 3), (1, 50) })
        {
            var data = Enumerable.Repeat((byte)255, w * h).ToArray();
            ToastCanvas.Blur(data, new byte[w * h], w, h, 20);
            Assert.All(data, b => Assert.InRange(b, 0, 254)); // drumherum ist leer, also wird es überall dunkler
        }

        var same = new byte[] { 0, 255, 0, 9 };
        ToastCanvas.Blur(same, new byte[4], 2, 2, 0);
        Assert.Equal(new byte[] { 0, 255, 0, 9 }, same);
    }

    // ---------- Farben ----------

    [Theory]
    [InlineData]
    [InlineData("rot", "#12", "")]
    [InlineData("#808080")]
    [InlineData("#FF0000", "#FF0000")]
    [InlineData("#FF0000", "#F60404")]
    public void ToastColors_OneColor_HasNoSecond(params string[] stops)
    {
        var (first, second) = AccentColors.ToastColors(stops);
        Assert.True(ToastConfig.TryHex(first, out _), first);
        Assert.Equal("", second);
        var (a, b) = new ToastConfig { Accent = first, Accent2 = second }.Colors();
        Assert.NotEqual(a, b);
    }

    /// <summary>Über einem dunklen Spiel muss man beide Farben sehen, und das Mini-Programm muss sie lesen können.</summary>
    [Theory]
    [InlineData("#000000", "#050010")]
    [InlineData("#000000", "#0B0B0B", "#000033")]
    [InlineData("#200122", "#6F0000")]
    [InlineData("#ffffff", "#ff0000", "#0000ff")]
    [InlineData("#0F2027", "#203A43", "#2C5364")]
    public void ToastColors_AreVisible(params string[] stops)
    {
        var (first, second) = AccentColors.ToastColors(stops);
        foreach (var hex in new[] { first, second }.Where(c => c.Length > 0))
        {
            Assert.True(ToastConfig.TryHex(hex, out var argb), hex);
            var parts = new[] { argb >> 16 & 255, argb >> 8 & 255, argb & 255 };
            Assert.True(parts.Max() + parts.Min() >= 2 * 0.41 * 255, $"{hex} zu dunkel");
        }
    }

    [Fact]
    public void ToastColors_TakesFarthestColor()
    {
        var (first, second) = AccentColors.ToastColors(["#FF0000", "#FF5500", "#0000FF"]);
        Assert.StartsWith("#FF", first);
        Assert.EndsWith("FF", second);
    }

    // ---------- Eintrag in OBS ----------

    private static string Collection(TempDir dir, string name, string json)
    {
        var folder = Path.Combine(dir.Path, "basic", "scenes");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name + ".json");
        File.WriteAllText(file, json);
        return file;
    }

    [Theory]
    [InlineData(@"c:\\clippy\\OBS\\Spiel-Erfassung.lua", ObsScriptState.Ready)] // Windows unterscheidet groß/klein nicht
    [InlineData("C:/Clippy/obs/mein-spiel-erfassung.lua", ObsScriptState.Missing)] // anderes Skript, das nur ähnlich heißt
    [InlineData("C:/Clippy/obs/spiel-erfassung.lua.bak", ObsScriptState.Missing)]
    [InlineData("C:/Clippy/obs2/spiel-erfassung.lua", ObsScriptState.OtherCopy)]
    public void ObsScript_ComparesPath(string path, ObsScriptState expected)
    {
        using var dir = new TempDir();
        var json = """{"modules":{"scripts-tool":[null,{},{"path":"PFAD","settings":{"eigenes":1}}]}}""".Replace("PFAD", path);
        var file = Collection(dir, "Meine", json);
        Assert.Equal(expected, ObsConfigWriter.GetScriptState(dir.Path, Script, @"C:\Clippy\obs", "Meine"));

        Assert.True(ObsConfigWriter.EnsureScript(dir.Path, Script, @"C:\Clippy\obs", "Meine"));
        Assert.Equal(ObsScriptState.Ready, ObsConfigWriter.GetScriptState(dir.Path, Script, @"C:\Clippy\obs", "Meine"));
        var scripts = JsonNode.Parse(File.ReadAllText(file))!["modules"]!["scripts-tool"]!.AsArray();
        Assert.Equal(expected == ObsScriptState.Missing ? 4 : 3, scripts.Count);
        Assert.Equal(1, (int)scripts[2]!["settings"]!["eigenes"]!); // Einstellungen bleiben
        if (expected == ObsScriptState.Ready)
        {
            Assert.Equal(json, File.ReadAllText(file)); // nichts zu tun = Datei nicht anfassen
            Assert.False(File.Exists(file + ".vor-clippy"));
        }
    }

    /// <summary>Alte Kopie und Clippys Fassung stehen beide drin: zählt als fertig.</summary>
    [Fact]
    public void ObsScript_OwnBesideOtherCopy_IsReady()
    {
        using var dir = new TempDir();
        Collection(dir, "Meine", """{"modules":{"scripts-tool":[{"path":"D:/alt/spiel-erfassung.lua"},{"path":"C:/Clippy/obs/spiel-erfassung.lua"}]}}""");
        Assert.Equal(ObsScriptState.Ready, ObsConfigWriter.GetScriptState(dir.Path, Script, "C:/Clippy/obs/", "Meine"));
    }

    [Theory]
    [InlineData("""{"name":"Zocken – Größe","modules":null}""")]
    [InlineData("""{"name":"Zocken – Größe","modules":[]}""")]
    [InlineData("""{"name":"Zocken – Größe","modules":{"scripts-tool":null,"auto-scene-switcher":{"interval":300}}}""")]
    public void ObsScript_UmlautCollection_KeepsRest_AndFirstBackup(string json)
    {
        using var dir = new TempDir();
        var file = Collection(dir, "Zocken_Größe", json);
        File.WriteAllText(file + ".vor-clippy", "allererste Fassung");
        Assert.True(ObsConfigWriter.EnsureScript(dir.Path, Script, @"C:\Users\Jörg\obs", "Zocken_Größe"));
        var after = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("Zocken – Größe", (string?)after["name"]);
        Assert.Equal("C:/Users/Jörg/obs/spiel-erfassung.lua", (string?)after["modules"]!["scripts-tool"]![0]!["path"]);
        Assert.Equal(json.Contains("300"), after["modules"]!["auto-scene-switcher"] is not null);
        Assert.Equal("allererste Fassung", File.ReadAllText(file + ".vor-clippy")); // Sicherung nie überschreiben
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(file)!).Length); // keine Zwischendatei
    }

    [Fact]
    public void ObsScript_NoCollectionName_UsesClippysOwn()
    {
        using var dir = new TempDir();
        var file = ObsConfigWriter.SceneCollectionPath(dir.Path, null);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{}");
        Assert.Equal(ObsScriptState.Missing, ObsConfigWriter.GetScriptState(dir.Path, Script, "C:/obs", null));
        Assert.True(ObsConfigWriter.EnsureScript(dir.Path, Script, "C:/obs", null));
        Assert.Equal(ObsScriptState.Ready, ObsConfigWriter.GetScriptState(dir.Path, Script, "C:/obs", null));
    }

    /// <summary>Kaputte Szenensammlung: Fehler ist erlaubt (die Oberfläche zeigt ihn), aber die Datei bleibt, wie sie ist.</summary>
    [Theory]
    [InlineData("{kaputt")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    public void ObsScript_BrokenCollection_IsNotTouched(string json)
    {
        using var dir = new TempDir();
        var file = Collection(dir, "Meine", json);
        var written = false;
        Record.Exception(() => written = ObsConfigWriter.EnsureScript(dir.Path, Script, "C:/obs", "Meine"));
        Assert.False(written);
        Assert.Equal(json, File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));
        Assert.Equal(ObsScriptState.NoCollection, ObsConfigWriter.GetScriptState(dir.Path, Script, "C:/obs", "Meine"));
    }

    [Theory]
    [InlineData("state=idle\nsignal=1\ntime=980", true)] // genau 20 s alt: OBS lebt noch
    [InlineData("state=idle\nsignal=1\ntime=979", false)]
    [InlineData("state=idle\r\nsignal=1\r\ntime=1000\r\n", true)]
    [InlineData("state=idle\nsignal=0\ntime=1000", false)]
    [InlineData("state=idle\nsignal=\ntime=1000", false)]
    [InlineData("state=closed\nsignal=1\ntime=1000", false)] // OBS zu: kann nichts melden
    [InlineData("signal=1\ntime=1000", false)]
    [InlineData("state=capturing\nexe=\nsignal=1\ntime=1000", true)]
    public void GameAudioStatus_Signal_Limits(string text, bool expected) =>
        Assert.Equal(expected, GameAudioStatus.Parse(text, DateTimeOffset.FromUnixTimeSeconds(1000)).CanSignal);

    // ---------- Update und Installer ----------

    /// <summary>Reihenfolge: warten, bis Clippy zu ist → Mini-Programm im alten Ordner beenden → kopieren → Clippy starten.</summary>
    [Fact]
    public void UpdateScript_Order_WithUmlautsAndSpaces()
    {
        var script = UpdateScript.Build(77, @"C:\Temp\Jörg\files\", @"D:\Meine Spiele & Größen\Clippy\", "ClipManager.exe");
        var lines = script.Split("\r\n").ToList();
        Assert.All(lines, l => Assert.DoesNotContain('\n', l));
        var mini = lines.FindIndex(l => l.Contains("ClippyMini.exe"));
        Assert.Equal(@"if exist ""D:\Meine Spiele & Größen\Clippy\ClippyMini.exe"" start """" /wait ""D:\Meine Spiele & Größen\Clippy\ClippyMini.exe"" --beenden", lines[mini]);
        Assert.True(lines.IndexOf(")") < mini && lines.FindIndex(l => l.StartsWith("chcp 65001")) < mini);
        Assert.True(mini < lines.FindIndex(l => l.StartsWith("robocopy")));
        Assert.True(mini < lines.FindIndex(l => l.StartsWith("start ")));
        Assert.Single(lines, l => l.Contains("ClippyMini"));

        // Erst das Mini-Programm, sonst startet es die Aufnahme gleich wieder
        var recorder = lines.FindIndex(l => l.Contains("ClippyRekorder.exe"));
        Assert.Equal(@"if exist ""D:\Meine Spiele & Größen\Clippy\rekorder\ClippyRekorder.exe"" start """" /wait ""D:\Meine Spiele & Größen\Clippy\rekorder\ClippyRekorder.exe"" --beenden", lines[recorder]);
        Assert.True(mini < recorder && recorder < lines.FindIndex(l => l.StartsWith("robocopy")));

        // Installierte Fassung: das macht der Installer selbst (PrepareToInstall)
        Assert.DoesNotContain("ClippyMini", UpdateScript.BuildSetup(77, @"C:\Temp\Clippy-Setup.exe"));
    }

    /// <summary>Der Installer räumt den Autostart-Eintrag weg und beendet das Mini-Programm: Namen müssen übereinstimmen.</summary>
    [Fact]
    public void Installer_KnowsMiniProgram()
    {
        var iss = File.ReadAllText(RepoFile("installer", "Clippy.iss"));
        Assert.Contains($@"RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', '{ToastAutostart.ValueName}')", iss);
        Assert.Contains("#define MiniExe \"ClippyMini.exe\"", iss);
        Assert.Contains("#define RecorderExe \"rekorder\\ClippyRekorder.exe\"", iss);
        Assert.True(iss.IndexOf("Exec(Mini, '--beenden'", StringComparison.Ordinal) is > 0 and var mini && mini < iss.IndexOf("Exec(Recorder, '--beenden'", StringComparison.Ordinal));
    }

    // ---------- OBS-Skript ----------

    /// <summary>Kennungen stehen im Lua-Skript und in C# doppelt: läuft überall, auch ohne luajit.</summary>
    [Fact]
    public void Lua_UsesSameNamesAsMiniProgram()
    {
        var lua = File.ReadAllText(RepoFile("obs", Script));
        Assert.Equal(ToastSignal.WindowClass, Regex.Match(lua, "MINI_CLASS = \"([^\"]+)\"").Groups[1].Value);
        Assert.Equal(ToastSignal.CopyDataId, int.Parse(Regex.Match(lua, "COPYDATA_ID = 0x([0-9A-Fa-f]+)").Groups[1].Value, NumberStyles.HexNumber));
        Assert.Contains("\\\\ClipManager\\\\" + GameAudioStatus.FileName, lua);
    }

    /// <summary>Normalfall: erst umbenennen, dann melden, mit neuem Pfad, damit das Vorschaubild die Datei findet.</summary>
    [Fact]
    public void Lua_RenamesThenSignals()
    {
        if (RunLua("""
            captures = { { hooked = true, audio = true, exe = "Jötunn.exe", title = "Jötunn: Größe" } }
            save("F:/OBS Clips/Replay 2026-12-22 18-52-03.mp4")
            """) is not { } r)
        {
            return; // Kein luajit auf diesem Rechner.
        }

        const string renamed = @"F:\OBS Clips\Jötunn Größe 2026-12-22 18-52-03.mp4";
        Assert.Equal([renamed], r.Files);
        Assert.Equal([new ToastSignal(ToastSignal.Clip, "Jötunn Größe", "Jötunn: Größe", renamed)], r.Signals);
        Assert.Equal(["move", "signal"], r.Order);
    }

    [Fact]
    public void Lua_NoGame_SignalsWithoutName_KeepsFile()
    {
        if (RunLua("""
            save("F:/OBS Clips/Replay 2026-12-22 18-52-03.mp4")
            """) is not { } r)
        {
            return;
        }

        Assert.Equal([new ToastSignal(ToastSignal.Clip, "", "", "F:/OBS Clips/Replay 2026-12-22 18-52-03.mp4")], r.Signals);
        Assert.Equal(["signal"], r.Order);
    }

    /// <summary>Clippy selbst erfasst (Warnliste): nicht als Spiel melden.</summary>
    [Fact]
    public void Lua_ClippyCaptured_IsNoGame()
    {
        if (RunLua("""
            captures = { { hooked = true, audio = true, exe = "ClipManager.exe", title = "Clippy" } }
            save("F:/Replay 2026-12-22 18-52-03.mp4")
            """) is not { } r)
        {
            return;
        }

        Assert.Equal("", Assert.Single(r.Signals).Game);
    }

    /// <summary>Spiel gerade beendet: zählt noch, solange es im Replaypuffer (30 s) stecken kann.</summary>
    [Theory]
    [InlineData(30, "Rust")]
    [InlineData(31, "")]
    public void Lua_GameJustClosed(int seconds, string game)
    {
        if (RunLua($$"""
            captures = { { hooked = true, audio = true, exe = "RustClient.exe", title = "Rust" } }
            timers[1]()
            captures = {}
            now = now + {{seconds}}
            save("F:/Replay 2026-12-22 18-52-03.mp4")
            """) is not { } r)
        {
            return;
        }

        Assert.Equal(game, Assert.Single(r.Signals).Game);
    }

    /// <summary>„Clips nach Spiel benennen“ aus: Einblendung kommt trotzdem, mit Spiel und altem Pfad.</summary>
    [Fact]
    public void Lua_RenameOff_StillSignals()
    {
        if (RunLua("""
            settings.rename_clips = false
            script_update(settings)
            captures = { { hooked = true, audio = true, exe = "cs2.exe", title = "Counter-Strike 2" } }
            save("F:/Replay 2026-12-22 18-52-03.mp4")
            """) is not { } r)
        {
            return;
        }

        Assert.Equal([new ToastSignal(ToastSignal.Clip, "Counter-Strike 2", "Counter-Strike 2", "F:/Replay 2026-12-22 18-52-03.mp4")], r.Signals);
        Assert.Equal(["signal"], r.Order);
    }

    /// <summary>Datei noch gesperrt: sofort einmal melden (alter Pfad), später umbenennen, dabei nicht nochmal melden.</summary>
    [Fact]
    public void Lua_LockedFile_SignalsOnce_RenamesLater()
    {
        if (RunLua("""
            captures = { { hooked = true, audio = true, exe = "cs2.exe", title = "Counter-Strike 2" } }
            locked = true
            save("F:/Replay 2026-12-22 18-52-03.mp4")
            timers[3]()
            locked = false
            timers[3]()
            assert(timers[3] == nil, "Takt läuft weiter")
            """) is not { } r)
        {
            return;
        }

        Assert.Equal("F:/Replay 2026-12-22 18-52-03.mp4", Assert.Single(r.Signals).Path);
        Assert.Equal([@"F:\Counter-Strike 2 2026-12-22 18-52-03.mp4"], r.Files);
        Assert.Equal(["signal", "move"], r.Order);
    }

    /// <summary>Name schon vergeben: „(2)“ steht auch in der Meldung.</summary>
    [Fact]
    public void Lua_NameTaken_SignalsRealPath()
    {
        if (RunLua("""
            captures = { { hooked = true, audio = true, exe = "cs2.exe", title = "" } }
            files["F:\\Counter-Strike 2 2026-12-22 18-52-03.mp4"] = true
            save("F:/Replay 2026-12-22 18-52-03.mp4")
            """) is not { } r)
        {
            return;
        }

        Assert.Equal(@"F:\Counter-Strike 2 2026-12-22 18-52-03 (2).mp4", Assert.Single(r.Signals).Path);
        Assert.Equal(2, r.Files.Count);
    }

    /// <summary>Ohne Mini-Programm, ohne Pfad: nichts geht kaputt, umbenannt wird trotzdem.</summary>
    [Fact]
    public void Lua_MiniNotRunning_OrNoPath()
    {
        if (RunLua("""
            captures = { { hooked = true, audio = true, exe = "cs2.exe", title = "" } }
            mini = false
            save("F:/Replay 2026-12-22 18-52-03.mp4")
            """) is not { } r)
        {
            return;
        }

        Assert.Empty(r.Signals);
        Assert.Equal([@"F:\Counter-Strike 2 2026-12-22 18-52-03.mp4"], r.Files);

        r = RunLua("""
            captures = { { hooked = true, audio = true, exe = "cs2.exe", title = "CS\nevent=test" } }
            save(nil)
            """)!;
        Assert.Equal([new ToastSignal(ToastSignal.Clip, "Counter-Strike 2", "CS event=test")], r.Signals);
    }

    /// <summary>Statusdatei des Skripts, gelesen von Clippy: „kann melden“, und nach dem Beenden „OBS ist zu“.</summary>
    [Fact]
    public void Lua_StatusFile_IsReadByClippy()
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        if (RunLua("""
            captures = { { hooked = true, audio = true, exe = "cs2.exe", title = "Größe" } }
            timers[1]()
            """) is not { } r)
        {
            return;
        }

        Assert.Equal(new GameAudioStatus(GameAudioState.Capturing, "cs2.exe", "Größe") { CanSignal = true, CanSignalStart = true, Mic = MicState.Idle }, GameAudioStatus.Parse(r.Status, at));

        r = RunLua("timers[1]()")!;
        Assert.Equal(new GameAudioStatus(GameAudioState.NotCapturing) { CanSignal = true, CanSignalStart = true, Mic = MicState.Idle }, GameAudioStatus.Parse(r.Status, at));

        r = RunLua("timers[1]() script_unload()")!;
        Assert.Equal(new GameAudioStatus(GameAudioState.ObsClosed), GameAudioStatus.Parse(r.Status, at));
    }

    private sealed record LuaRun(List<ToastSignal> Signals, List<string> Files, List<string> Order, string Status);

    /// <summary>
    /// Lädt das echte OBS-Skript in luajit, mit nachgebautem OBS und Windows (siehe <c>Lua/obs-nachbau.lua</c>), und spielt
    /// <paramref name="scenario"/> ab. null = kein luajit da (auf GitHub unter Windows, wie bei den FFmpeg-Tests).
    /// </summary>
    private static LuaRun? RunLua(string scenario)
    {
        var exe = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(p => p.Length > 0)
            .Select(p => Path.Combine(p, OperatingSystem.IsWindows() ? "luajit.exe" : "luajit"))
            .FirstOrDefault(File.Exists);
        if (exe is null)
        {
            return null;
        }

        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "ablauf.lua");
        File.WriteAllText(file, scenario);
        var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add(RepoFile("tests", "ClipManager.Core.Tests", "Lua", "obs-nachbau.lua"));
        info.ArgumentList.Add(RepoFile("obs", Script));
        info.ArgumentList.Add(file);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error.Result);

        // Eine Zeile pro Ergebnis: Art + Inhalt als Hex
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim().Split(' '))
            .Select(p => (Kind: p[0], Text: Encoding.UTF8.GetString(Convert.FromHexString(p.Length > 1 ? p[1] : ""))))
            .ToList();
        return new LuaRun(
            lines.Where(l => l.Kind == "signal").Select(l => ToastSignal.Parse(l.Text)!).ToList(),
            lines.Where(l => l.Kind == "file").Select(l => l.Text).ToList(),
            lines.Where(l => l.Kind is "signal" or "move").Select(l => l.Kind).ToList(),
            lines.LastOrDefault(l => l.Kind == "status").Text ?? "");
    }

    private static string RepoFile(params string[] parts)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ClipManager.sln")))
        {
            folder = folder.Parent;
        }

        return Path.Combine([folder!.FullName, .. parts]);
    }
}

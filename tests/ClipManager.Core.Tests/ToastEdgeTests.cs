using System.Globalization;
using System.Text;
using ClipManager.Core.Language;
using ClipManager.Core.Recording;
using ClipManager.Core.Settings;
using ClipManager.Core.Toast;
using ClipManager.Core.Updates;

namespace ClipManager.Core.Tests;

/// <summary>
/// Randfälle der Clip-Einblendung, vor allem die Stellen, an denen zwei Programme zueinander passen müssen:
/// Aufnahme ↔ Mini-Programm, Clippy ↔ Installer.
/// </summary>
public partial class ToastEdgeTests
{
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

    // ---------- Aufnahme ----------

    /// <summary>Die Aufnahme teilt keinen Code mit Clippy (GPL), deshalb stehen die Kennungen in beiden.</summary>
    [Fact]
    public void Recorder_UsesSameNamesAsMiniProgram()
    {
        string Source(string file) => File.ReadAllText(RepoFile("src", "ClippyRekorder", file));
        Assert.Contains($"\"{ToastSignal.WindowClass}\"", Source("TrayLink.cs"));
        Assert.Contains($"0x{ToastSignal.CopyDataId:X}", Source("TrayLink.cs"));
        Assert.Contains($"\"{AppIdentity.DataFolder}\"", Source("Files.cs"));
        Assert.Contains($"\"{RecordingStatus.FileName}\"", Source("Files.cs"));
        Assert.Contains($"\"{RecordingConfig.FileName}\"", Source("Files.cs"));
        Assert.Contains($"\"{L.FileName}\"", Source("Files.cs"));
        foreach (var name in new[] { ToastSignal.Clip, ToastSignal.Start, ToastSignal.MicSilent, ToastSignal.MicBack, ToastSignal.MicOff })
        {
            Assert.Contains($"\"{name}\"", Source("Engine.cs") + Source("MicWatch.cs") + Source("GameWatch.cs"));
        }
    }

    /// <summary>Beim Deinstallieren löscht der Installer Ordner: Es müssen die eigenen sein, nie die vom Original.</summary>
    [Fact]
    public void Installer_UsesSameNamesAsProgram()
    {
        var iss = File.ReadAllText(RepoFile("installer", "Clippy.iss"));
        Assert.Contains($"#define DataFolder \"{AppIdentity.DataFolder}\"", iss);
        Assert.Contains($"AppMutex={AppIdentity.InstanceMutex.Replace(@"Local\", "")}", iss);
        Assert.Contains($"'{AppIdentity.MiniAutostart}'", iss);
        Assert.DoesNotContain(@"appdata}\ClipManager", iss);
        Assert.DoesNotContain("7CFDA170", iss);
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

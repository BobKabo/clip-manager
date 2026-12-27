using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Text;
using ClipManager.Core.Settings;

namespace ClipManager.Core.Tests;

public sealed class LookTests : IDisposable
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "clippy-look-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private DesignImages Images(string name = "a") => new(Path.Combine(_folder, name));

    // ---- Farben ----

    [Fact]
    public void Colors_Default_StayAsTheyWere()
    {
        foreach (var c in new[] { SiteColors.From(null), SiteColors.From(null, "quatsch", ""), SiteColors.From(null, "#0e110f", "#ece8de") })
        {
            Assert.Equal("#0E110F", c.Ink);
            Assert.Equal("#ECE8DE", c.Bone);
            Assert.Equal("#ABA99E", c.Muted);
            Assert.Equal("#8B8982", c.Faint);
            Assert.Equal("#FF5A4F", c.Danger);
            Assert.False(c.IsLight);
        }
    }

    [Theory]
    [InlineData("#C8FF00", "#FFFFFF", null)]
    [InlineData("#C8FF00", "#F4EFE6", "#F4EFE6")]
    [InlineData("#0000FF", "#000000", "#111111")]
    [InlineData("#FFFFFF", "#FFFFFF", "#FFFFFF")]
    [InlineData("#3DA5FF", "#0B1020", "#E6EAF5")]
    public void Colors_AreReadableOnAnyBackground(string signal, string background, string? text)
    {
        var c = SiteColors.From(signal, background, text);
        Assert.Equal(background, c.Ink);
        Assert.True(SiteColors.Contrast(c.Signal, c.Ink) >= 5);
        Assert.True(SiteColors.Contrast(c.Danger, c.Ink) >= 5);
        Assert.True(SiteColors.Contrast(c.Bone, c.Ink) >= 7);
        Assert.True(SiteColors.Contrast(c.Muted, c.Ink) >= 3);
    }

    [Fact]
    public void Colors_LightBackground_GetsDarkText()
    {
        var c = SiteColors.From(null, "#FFFFFF");
        Assert.True(c.IsLight);
        Assert.Equal(SiteColors.DefaultInk, c.Bone);
    }

    [Fact]
    public void Presets_KeepTheirColors()
    {
        // Was in der Vorlage steht, soll auch so ankommen und nicht erst lesbar gemacht werden müssen
        foreach (var preset in DesignPreset.All.Where(p => p.Look.Background != null))
        {
            var c = SiteColors.From(preset.Accent, preset.Look.Background, preset.Look.Text);
            Assert.Equal((preset.Name, preset.Accent, preset.Look.Text), (preset.Name, c.Signal, c.Bone));
        }
    }

    // ---- Einstellungen ----

    [Fact]
    public void Look_InvalidValues_FallBack()
    {
        var look = new LookSettings
        {
            Background = "rot", Text = "#12", Font = "  ", Corners = double.NaN, Grid = (GridMode)9, Logo = "..\\geheim.png", Icons = null!,
        };
        Assert.Equal(new LookSettings().Signature, look.Signature);
        look.Corners = 99;
        Assert.Equal(LookSettings.MaxCorners, look.ValidCorners());
    }

    [Theory]
    [InlineData("Segoe UI", true)]
    [InlineData("\\\\server\\share\\#Font", false)]
    [InlineData("file:///c:/x/#Font", false)]
    [InlineData("A, B", false)]
    public void Look_FontIsOnlyAName(string font, bool ok) => Assert.Equal(ok ? font : null, new LookSettings { Font = font }.ValidFont());

    [Fact]
    public void Look_Icons_OnlySymbolsAndOwnImages()
    {
        var image = Images().Add(Png)!;
        var look = new LookSettings
        {
            Icons = { ["Delete"] = "Bin", ["Play"] = image, ["Cut"] = "../x.png", ["1x"] = "Bin", ["Save"] = "" },
        };
        Assert.Equal(new[] { "Delete", "Play" }, look.ValidIcons().Keys.Order());
        Assert.Equal(new[] { image }, look.Images());
    }

    [Theory]
    [InlineData("Delete24", "Delete")]
    [InlineData("ArrowUndo20", "ArrowUndo")]
    [InlineData("Speaker216", "Speaker2")]
    public void BaseName_CutsTheSize(string symbol, string expected) => Assert.Equal(expected, LookSettings.BaseName(symbol));

    [Fact]
    public void Look_IsKeptInSettingsFile()
    {
        Directory.CreateDirectory(_folder);
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        var settings = new AppSettings();
        DesignPreset.All[1].ApplyTo(settings);
        store.Save(settings);
        Assert.Equal(settings.Look.Signature, store.Load().Look.Signature);
    }

    [Fact]
    public void Preset_KeepsLogoAndIcons_AndKnowsWhenActive()
    {
        var image = Images().Add(Png)!;
        var settings = new AppSettings { Look = new() { Logo = image, Icons = { ["Delete"] = "Bin" } } };
        settings.Theme.Enabled = true;
        var (first, second) = (DesignPreset.All[0], DesignPreset.All[1]);
        second.ApplyTo(settings);
        Assert.Equal(image, settings.Look.Logo);
        Assert.Equal("Bin", settings.Look.Icons["Delete"]);
        Assert.True(second.IsActive(settings));
        Assert.False(first.IsActive(settings));
        settings.Look.Corners = 1.9;
        Assert.False(second.IsActive(settings));
    }

    // ---- Bilder ----

    [Fact]
    public void Images_SameContentOnce_UnusedGoAway()
    {
        var images = Images();
        var name = images.Add(Png)!;
        Assert.Equal(name, images.Add(Png));
        Assert.Single(Directory.GetFiles(images.Folder));
        File.WriteAllText(Path.Combine(images.Folder, "fremd.txt"), "x");
        images.RemoveUnused(new[] { name });
        Assert.NotNull(images.Find(name));
        images.RemoveUnused(Array.Empty<string>());
        Assert.Null(images.Find(name));
        Assert.True(File.Exists(Path.Combine(images.Folder, "fremd.txt")));
    }

    [Fact]
    public void Images_RejectsEverythingElse()
    {
        var images = Images();
        Assert.Null(images.Add("MZ kein Bild"u8.ToArray()));
        Assert.Null(images.Add(Array.Empty<byte>()));
        Assert.Null(images.Find("..\\..\\settings.png"));
        Assert.Null(images.Find(new string('g', 32) + ".png"));
    }

    // ---- Design-Datei ----

    [Fact]
    public void File_RoundTrip_BringsImagesAlong()
    {
        var from = Images("von");
        var image = from.Add(Png)!;
        var design = new Design
        {
            Accent = "#3da5ff",
            Theme = new() { Enabled = true, Colors = new() { "#111111", "#222222" }, Angle = 45, Strength = 0.4 },
            Look = new() { Background = "#101010", Logo = image, Icons = { ["Delete"] = image, ["Play"] = "Star" }, Corners = 0 },
        };
        using var stream = new MemoryStream();
        DesignFile.Write(stream, design, from);
        stream.Position = 0;
        var to = Images("nach");
        var read = DesignFile.Read(stream, to);
        Assert.Equal("#3DA5FF", read.Accent);
        Assert.True(read.Theme.Enabled);
        Assert.Equal(45, read.Theme.Angle);
        Assert.Equal(design.Look.Signature, read.Look.Signature);
        Assert.Equal(Png, File.ReadAllBytes(to.Find(image)!));
    }

    [Fact]
    public void File_WrongOrMissingImages_FallBackToDefault()
    {
        var image = Images("von").Add(Png)!;
        var json = $$"""{ "Look": { "Logo": "{{image}}", "Icons": { "Delete": "{{image}}", "Play": "Star" } } }""";
        var to = Images("nach");
        foreach (var content in new[] { null, "MZ böse"u8.ToArray(), Png.Append((byte)9).ToArray() })
        {
            var read = DesignFile.Read(Zip(json, content == null ? null : "bilder/" + image, content), to);
            Assert.Null(read.Look.Logo);
            Assert.Equal(new[] { "Play" }, read.Look.Icons.Keys);
        }

        Assert.Null(DesignFile.Read(Zip(json, "bilder/" + image, Png), to, isReadable: _ => false).Look.Logo);
        Assert.False(Directory.Exists(to.Folder));
    }

    [Fact]
    public void File_TooManyPixels_AreLeftOut()
    {
        var from = Images("von");
        var (first, second) = (from.Add(Png)!, from.Add(Png.Append((byte)9).ToArray())!);
        var design = new Design { Look = new() { Icons = { ["Delete"] = first, ["Play"] = second } } };
        using var stream = new MemoryStream();
        DesignFile.Write(stream, design, from);

        Design Read(Func<byte[], long?> measure)
        {
            stream.Position = 0;
            return DesignFile.Read(stream, Images("nach"), measure, _ => true);
        }

        Assert.Equal(2, Read(_ => 1_000_000).Look.Icons.Count);
        Assert.Single(Read(_ => 100_000_000).Look.Icons); // Zusammen zu viel, das erste passt noch
        Assert.Empty(Read(_ => null).Look.Icons);
    }

    [Fact]
    public void Settings_Broken_KeepsABackup()
    {
        Directory.CreateDirectory(_folder);
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        store.Save(new AppSettings());
        store.Load();
        Assert.False(store.HasBackup);
        File.WriteAllText(store.FilePath, "{kaputt");
        store.Load();
        Assert.True(store.HasBackup);
        store.Save(new AppSettings()); // Auch beim nächsten Start noch: erst dann würden die Bilder aufgeräumt
        store.Load();
        Assert.True(store.HasBackup);
    }

    [Fact]
    public void Preset_IsOwn_OnlyForChangedDesigns()
    {
        var settings = new AppSettings();
        Assert.False(DesignPreset.IsOwn(settings));
        DesignPreset.All[2].ApplyTo(settings);
        Assert.False(DesignPreset.IsOwn(settings));
        settings.AccentColor = "#123456";
        Assert.True(DesignPreset.IsOwn(settings));
        settings = new AppSettings();
        settings.Theme.Enabled = true;
        Assert.True(DesignPreset.IsOwn(settings));
    }

    [Fact]
    public void File_Broken_Throws()
    {
        var images = Images();
        Assert.Throws<InvalidDataException>(() => DesignFile.Read(new MemoryStream("kein zip"u8.ToArray()), images));
        Assert.Throws<InvalidDataException>(() => DesignFile.Read(Zip("{kaputt", null, null), images));
        Assert.Throws<InvalidDataException>(() => DesignFile.Read(Zip("null", null, null), images));
        Assert.Throws<InvalidDataException>(() => DesignFile.Read(Zip(new string(' ', 2_000_000) + "{}", null, null), images));
    }

    [Fact]
    public void File_NullParts_AreDefault() =>
        Assert.Equal(new LookSettings().Signature, DesignFile.Read(Zip("""{"Accent":null,"Theme":null,"Look":null}""", null, null), Images()).Look.Signature);

    private static MemoryStream Zip(string json, string? name, byte[]? content)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var entry = zip.CreateEntry("design.json").Open())
            {
                entry.Write(Encoding.UTF8.GetBytes(json));
            }

            if (name != null)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content!);
            }
        }

        stream.Position = 0;
        return stream;
    }

    // ---- Alte und kaputte Einstellungen, Sicherungen ----

    private SettingsStore Store(string json)
    {
        Directory.CreateDirectory(_folder);
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        File.WriteAllText(store.FilePath, json);
        return store;
    }

    [Theory]
    [InlineData("""{ "Version": 3, "AccentColor": "#3DA5FF", "ClipFolders": ["C:\\Clips"] }""")] // Vor dem Update gespeichert
    [InlineData("""{ "Version": 3, "AccentColor": "#3DA5FF", "ClipFolders": ["C:\\Clips"], "Look": null }""")]
    [InlineData("""{ "Version": 3, "AccentColor": "#3DA5FF", "ClipFolders": ["C:\\Clips"], "Look": {} }""")]
    public void Settings_WithoutLook_LookAsBefore(string json)
    {
        var store = Store(json);
        var settings = store.Load();
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(new LookSettings().Signature, settings.Look.Signature);
            Assert.Equal(SiteColors.From("#3DA5FF"), SiteColors.From(settings.AccentColor, settings.Look.Background, settings.Look.Text));
            Assert.Equal("#3DA5FF", settings.AccentColor);
            Assert.Equal(new[] { "C:\\Clips" }, settings.ClipFolders);
            Assert.False(store.HasBackup); // Also nicht als kaputt behandelt
            store.Save(settings); // Auch nach dem ersten Speichern noch gleich
            settings = store.Load();
        }
    }

    /// <summary>Die Einstellungen greifen direkt auf Look.Icons zu (Icon tauschen, zurücksetzen), null wäre dort ein Absturz.</summary>
    [Fact]
    public void Settings_IconsNull_CanStillBeSwapped()
    {
        var look = Store("""{ "Version": 3, "Look": { "Icons": null } }""").Load().Look;
        Assert.NotNull(look.Icons);
    }

    [Fact]
    public void HasBackup_AlsoBeforeAVersionChange_UntilLookIsBack()
    {
        var image = Images().Add(Png)!;
        var store = Store("{}");
        store.Save(new AppSettings { Look = new() { Logo = image, Icons = { ["Delete"] = image } } });
        Assert.False(store.HasBackup);
        store.BackupForVersionChange();
        Assert.True(store.HasBackup);

        // Die ältere Version kennt "Look" nicht und lässt es beim Speichern weg
        File.WriteAllText(store.FilePath, """{ "Version": 3 }""");
        Assert.True(store.HasBackup);
        Assert.Equal(new[] { image }, store.Load().Look.Images());
        Assert.False(store.HasBackup); // Alles wieder da, ab jetzt darf aufgeräumt werden
        Assert.Equal(new[] { image }, store.Load().Look.Images());
    }

    [Fact]
    public void HasBackup_StaysWhileTheBackupKnowsMore()
    {
        var store = Store("""{ "Version": 3, "GibtEsErstSpaeter": 1 }""");
        store.BackupForVersionChange();
        File.WriteAllText(store.FilePath, """{ "Version": 3 }""");
        store.Load();
        Assert.True(store.HasBackup);
    }

    [Fact]
    public void Preset_IsOwn_NotForIconsAndLogo_BecauseTheySurvive()
    {
        // IsOwn fragt „geht beim Wechsel auf ein fertiges Design etwas verloren?“. Icons und Logo bleiben dabei,
        // also keine Nachfrage; beim Laden einer Datei prüft die Oberfläche beides extra.
        var image = Images().Add(Png)!;
        foreach (var from in DesignPreset.All)
        {
            var settings = new AppSettings { Look = new() { Logo = image, Icons = { ["Play"] = image, ["Delete"] = "Bin" } } };
            from.ApplyTo(settings);
            Assert.False(DesignPreset.IsOwn(settings));
            foreach (var to in DesignPreset.All)
            {
                to.ApplyTo(settings);
                Assert.Equal(image, settings.Look.ValidLogo());
                Assert.Equal(new Dictionary<string, string> { ["Play"] = image, ["Delete"] = "Bin" }, settings.Look.ValidIcons());
            }

            settings.Look.Corners = 1.23;
            Assert.True(DesignPreset.IsOwn(settings));
        }
    }

    // ---- Design-Datei: Grenzen und bösartige Dateien ----

    [Theory]
    [InlineData(80_000_000, 80_000_000, "Delete,Play")] // Genau die Grenze
    [InlineData(80_000_000, 80_000_001, "Delete")]
    [InlineData(160_000_000, 1, "Delete")]
    [InlineData(160_000_001, 160_000_000, "Play")] // Ein abgelehntes Bild verbraucht nichts
    public void File_PixelBudget_IsExact(long first, long second, string kept)
    {
        var (a, b) = (Png, Png.Append((byte)9).ToArray());
        var (nameA, nameB) = (Images("von").Add(a)!, Images("von").Add(b)!);
        var json = $$"""{ "Look": { "Icons": { "Delete": "{{nameA}}", "Play": "{{nameB}}" } } }""";
        var read = DesignFile.Read(
            ZipOf(("design.json", Encoding.UTF8.GetBytes(json)), ("bilder/" + nameA, a), ("bilder/" + nameB, b)),
            Images("nach"), content => content.Length == a.Length ? first : second, _ => true);
        Assert.Equal(kept.Split(','), read.Look.Icons.Keys.Order());
    }

    [Fact]
    public void File_ImageBytes_AreLimitedOneByOneAndTogether()
    {
        byte[] Image(int size, byte mark)
        {
            var content = new byte[size];
            Png.CopyTo(content, 0);
            content[^1] = mark;
            return content;
        }

        string NameOf(byte[] content) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))[..32].ToLowerInvariant() + ".png";

        Design Read(List<byte[]> contents)
        {
            var icons = string.Join(",", contents.Select((c, i) => $"\"Icon{(char)('A' + i)}\": \"{NameOf(c)}\""));
            var entries = contents.Select(c => ("bilder/" + NameOf(c), c))
                .Prepend(("design.json", Encoding.UTF8.GetBytes($$"""{ "Look": { "Icons": { {{icons}} } } }""")));
            return DesignFile.Read(ZipOf(entries.ToArray()), Images("nach"));
        }

        Assert.Single(Read([Image(DesignImages.MaxBytes, 1)]).Look.Icons);
        Assert.Empty(Read([Image(DesignImages.MaxBytes + 1, 1)]).Look.Icons);
        // 13 × 5 MB: zusammen passen nur 60 MB, das 13. fällt weg
        var many = Read(Enumerable.Range(1, 13).Select(i => Image(DesignImages.MaxBytes, (byte)i)).ToList());
        Assert.Equal(12, many.Look.Icons.Count);
        Assert.DoesNotContain("IconM", many.Look.Icons.Keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void File_DoubleEntries_NeverSmuggleAWrongImage(bool realFirst)
    {
        var image = Images("von").Add(Png)!;
        var fake = Png.Append((byte)9).ToArray();
        var json = Encoding.UTF8.GetBytes($$"""{ "Look": { "Logo": "{{image}}", "Icons": { "Delete": "Bin", "Delete": "Star" } } }""");
        var to = Images("nach");
        var read = DesignFile.Read(
            ZipOf(("design.json", json), ("design.json", "{kaputt"u8.ToArray()),
                ("bilder/" + image, realFirst ? Png : fake), ("bilder/" + image, realFirst ? fake : Png)), to);
        Assert.Equal("Star", Assert.Single(read.Look.Icons).Value);
        Assert.Equal(realFirst ? image : null, read.Look.Logo);
        if (realFirst)
        {
            Assert.Equal(Png, File.ReadAllBytes(to.Find(image)!));
        }
        else
        {
            Assert.False(Directory.Exists(to.Folder));
        }
    }

    [Theory]
    [InlineData("../boese.png")]
    [InlineData("..\\boese.png")]
    [InlineData("/tmp/boese.png")]
    [InlineData("C:\\Windows\\boese.png")]
    [InlineData("\\\\server\\share\\boese.png")]
    [InlineData("../{0}")]
    [InlineData("x/{0}")]
    [InlineData("{0}/../boese.png")]
    [InlineData("{0}\n")]
    [InlineData("{0}\0.png")]
    public void File_PathsInNames_WriteNothing(string pattern)
    {
        var name = pattern.Replace("{0}", Images("von").Add(Png)!);
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new { Look = new { Logo = name, Icons = new Dictionary<string, string> { ["Delete"] = name, ["../Play"] = "Star", ["Play"] = "Star" } } });
        var before = Directory.GetFiles(_folder, "*", SearchOption.AllDirectories);
        var to = Images("Töne & Größen");
        var read = DesignFile.Read(ZipOf(("design.json", json), ("bilder/" + name, Png), (name, Png)), to);
        Assert.Null(read.Look.Logo);
        Assert.Equal(new[] { "Play" }, read.Look.Icons.Keys);
        Assert.Null(to.Find(name));
        Assert.Equal(before.Order(), Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Order());
    }

    [Fact]
    public void File_VeryManyIcons_AreCapped()
    {
        var image = Images("von").Add(Png)!;
        var icons = string.Join(",", Enumerable.Range(0, 20_000).Select(i => $"\"I{i}\":\"{(i % 2 == 0 ? "Bin" : image)}\""));
        var measured = 0;
        var read = DesignFile.Read(
            ZipOf(("design.json", Encoding.UTF8.GetBytes($$"""{ "Look": { "Icons": { {{icons}} } } }""")), ("bilder/" + image, Png)),
            Images("nach"), _ => ++measured, _ => true);
        Assert.Equal(LookSettings.MaxIcons, read.Look.Icons.Count);
        Assert.Equal(1, measured); // Dasselbe Bild nur einmal entpacken
    }

    /// <summary>Die Oberfläche fängt nur <see cref="InvalidDataException"/> (und Lesefehler) ab, alles andere wäre eine rohe Fehlermeldung.</summary>
    [Theory]
    [InlineData("""{ "Accent": "\ud800" }""")] // Halbes Zeichen
    [InlineData("""{ "Look": { "Icons": { "\ud800": "Bin" } } }""")]
    [InlineData("""{ "Look": { "Grid": 99999999999 } }""")]
    [InlineData("""{ "Look": { "Grid": "Quatsch" } }""")]
    [InlineData("""{ "Look": [] }""")]
    [InlineData("[]")]
    [InlineData("")]
    public void File_StrangeJson_ThrowsOnlyInvalidData(string json) =>
        Assert.Throws<InvalidDataException>(() => DesignFile.Read(Zip(json, null, null), Images()));

    [Fact]
    public void File_CutOff_ThrowsOnlyInvalidData()
    {
        var whole = Zip("""{ "Look": { "Icons": { "Delete": "Bin" } } }""", null, null).ToArray();
        for (var length = 0; length < whole.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => DesignFile.Read(new MemoryStream(whole[..length]), Images()));
        }
    }

    /// <summary>Wie <see cref="Zip"/>, aber mit beliebigen Einträgen, auch doppelten.</summary>
    private static MemoryStream ZipOf(params (string Name, byte[] Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void IsOneColor_NeedsOneColorOnClearGround()
    {
        Assert.True(DesignImages.IsOneColor([0, 0, 0, 0, 10, 10, 10, 255, 20, 20, 20, 255]));
        Assert.False(DesignImages.IsOneColor([0, 0, 0, 0, 10, 10, 10, 255, 10, 10, 200, 255])); // Zwei Farben
        Assert.False(DesignImages.IsOneColor([10, 10, 10, 255, 10, 10, 10, 255])); // Volle Fläche, kein Zeichen
        Assert.False(DesignImages.IsOneColor([0, 0, 0, 0])); // Ganz leer
    }

    /// <summary>Jedes Symbol, das im Programm vorkommt, muss man auch tauschen können.</summary>
    [Fact]
    public void DesignIcons_HasEveryUsedSymbol()
    {
        var folder = Path.Combine(Path.GetDirectoryName(SourceFile())!, "..", "..", "src", "ClipManager");
        var used = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".xaml"))
            .Select(f => f.Replace('\\', '/'))
            .Where(f => !f.Contains("/obj/") && !f.Contains("/bin/"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"(?:SymbolRegular\.|SymbolIcon |Symbol=""|Value="")([A-Z][A-Za-z0-9]*?)(?:10|12|16|20|24|28|32|48)\b"))
            .Select(m => m.Groups[1].Value)
            .ToHashSet();

        Assert.True(used.Count > 50);
        Assert.Empty(used.Except(DesignIcons.All.Select(i => i.Name)).Except(["Gif"]));
        Assert.Empty(DesignIcons.All.Select(i => i.Name).Except(used));
        Assert.Equal(DesignIcons.All.Count, DesignIcons.All.Select(i => i.Label).Distinct().Count());
    }

    private static string SourceFile([CallerFilePath] string path = "") => path;
}

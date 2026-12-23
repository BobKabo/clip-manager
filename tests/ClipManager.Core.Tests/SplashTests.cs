using ClipManager.Core.Settings;
using ClipManager.Core.Splash;

namespace ClipManager.Core.Tests;

public class SplashTests
{
    [Fact]
    public void Find_UnknownFallsBackToDefault()
    {
        Assert.Equal(SplashDesigns.Default, SplashDesigns.Find(null).Id);
        Assert.Equal(SplashDesigns.Default, SplashDesigns.Find("gibt es nicht").Id);
        Assert.Equal(SplashDesigns.Neon, SplashDesigns.Find("NEON").Id);
    }

    [Fact]
    public void AllDesignsAndPresets_AreValid()
    {
        Assert.Equal(SplashDesigns.All.Count, SplashDesigns.All.Select(d => d.Id).Distinct().Count());
        Assert.DoesNotContain(SplashDesigns.All, d => d.Id == SplashDesigns.Random);
        Assert.All(SplashDesigns.All.Select(d => d.Colors).Concat(SplashDesigns.Presets.Select(p => p.Colors)), colors =>
        {
            Assert.InRange(colors.Count, SplashSettings.MinColors, SplashSettings.MaxColors);
            Assert.All(colors, c => Assert.True(AppSettings.IsHexColor(c)));
        });
    }

    [Fact]
    public void Random_NeverTwiceInARow_AndReachesAll()
    {
        var settings = new SplashSettings { Design = SplashDesigns.Random };
        var random = new Random(1);
        var seen = new HashSet<string>();
        for (var i = 0; i < 200; i++)
        {
            var design = SplashDesigns.Pick(settings, random);
            Assert.NotEqual(settings.LastRandom, design.Id);
            settings.LastRandom = design.Id;
            seen.Add(design.Id);
        }

        Assert.Equal(SplashDesigns.All.Count, seen.Count);
    }

    [Fact]
    public void Colors_ArePerDesign_AndBrokenOnesAreIgnored()
    {
        var settings = new SplashSettings();
        var fill = SplashDesigns.Find(SplashDesigns.Fill);
        var neon = SplashDesigns.Find(SplashDesigns.Neon);
        Assert.False(settings.HasOwnColors(fill));

        settings.SetColors(fill, new[] { "#FF0000", "kaputt", "#00FF00" });
        Assert.Equal(new[] { "#FF0000", "#00FF00" }, settings.ColorsFor(fill));
        Assert.True(settings.HasOwnColors(fill));
        Assert.Equal(neon.Colors, settings.ColorsFor(neon));

        settings.Colors[fill.Id] = new List<string> { "nix" };
        Assert.Equal(fill.Colors, settings.ColorsFor(fill));
        settings.Colors[fill.Id] = Enumerable.Repeat("#123456", 20).ToList();
        Assert.Equal(SplashSettings.MaxColors, settings.ColorsFor(fill).Count);
        settings.ResetColors(fill);
        Assert.Equal(fill.Colors, settings.ColorsFor(fill));
        settings.Colors = null!;
        Assert.Equal(fill.Colors, settings.ColorsFor(fill));
    }

    [Theory]
    [InlineData(0, 2, "BCA")]
    [InlineData(2, 0, "CAB")]
    [InlineData(1, 1, "ABC")]
    [InlineData(0, 99, "BCA")]
    [InlineData(5, 0, "ABC")]
    public void Move_ChangesOrder(int from, int to, string expected) =>
        Assert.Equal(expected, string.Concat(SplashSettings.Move(new[] { "A", "B", "C" }, from, to)));

    [Fact]
    public void ColorAt_GoesThroughAllColors()
    {
        var colors = new[] { "#000000", "#FF0000", "#FFFFFF" };
        Assert.Equal("#000000", SplashDesigns.ColorAt(colors, -1));
        Assert.Equal("#800000", SplashDesigns.ColorAt(colors, 0.25));
        Assert.Equal("#FF0000", SplashDesigns.ColorAt(colors, 0.5));
        Assert.Equal("#FFFFFF", SplashDesigns.ColorAt(colors, 1));
        Assert.Equal("#123456", SplashDesigns.ColorAt(new[] { "#123456" }, 0.7));
    }

    [Fact]
    public void Settings_SurviveSaveAndLoad_AndOldFilesGetDefault()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(Path.Combine(dir.Path, "settings.json"));
        var settings = new AppSettings();
        settings.Splash.Design = SplashDesigns.Fill;
        settings.Splash.SetColors(SplashDesigns.Find(SplashDesigns.Fill), new[] { "#112233", "#445566" });
        store.Save(settings);
        var loaded = store.Load();
        Assert.Equal(SplashDesigns.Fill, loaded.Splash.Design);
        Assert.Equal(new[] { "#112233", "#445566" }, loaded.Splash.ColorsFor(SplashDesigns.Find(SplashDesigns.Fill)));

        File.WriteAllText(store.FilePath, "{ \"PreviewVolume\": 0.5 }");
        Assert.Equal(SplashDesigns.Default, store.Load().Splash.Design);
    }
}

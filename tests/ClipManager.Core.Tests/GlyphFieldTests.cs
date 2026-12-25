using ClipManager.Core.Theme;

namespace ClipManager.Core.Tests;

public class GlyphFieldTests
{
    [Fact]
    public void FirstStep_ShowsClustersWithEmptySpace()
    {
        var field = new GlyphField(80, 50);
        field.Step(0);
        // Auf der Webseite ist der größte Teil leer, dazwischen Inseln
        Assert.InRange(field.Changes.Count, 80 * 50 * 0.1, 80 * 50 * 0.6);
        Assert.All(field.Changes, c => Assert.InRange(c.Glyph, 1, GlyphField.Glyphs.Count));
    }

    [Fact]
    public void WithoutTime_NothingChanges()
    {
        var field = new GlyphField(40, 30);
        field.Step(0);
        field.Step(0);
        Assert.Empty(field.Changes);
    }

    [Fact]
    public void Calm_KeepsTextAreaEmpty()
    {
        var field = new GlyphField(60, 40);
        field.Calm(10, 10, 30, 14);
        field.Step(0);
        Assert.DoesNotContain(field.Changes, c => c.Column is >= 10 and < 30 && c.Row is >= 10 and < 14);
    }

    [Fact]
    public void Heat_AddsGlyphsAroundMouse_AndFades()
    {
        var field = new GlyphField(40, 30);
        field.Step(0);
        field.Heat(20, 15);
        field.Step(0);
        Assert.NotEmpty(field.Changes);
        Assert.All(field.Changes, c => Assert.InRange(c.Column, 16, 23));
    }
}

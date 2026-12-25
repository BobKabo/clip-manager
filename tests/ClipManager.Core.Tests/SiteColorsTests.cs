using ClipManager.Core.Settings;

namespace ClipManager.Core.Tests;

public class SiteColorsTests
{
    [Fact]
    public void Lime_MatchesWebsite()
    {
        // Fertig gerechnete Werte aus dem Stylesheet von eyt.to
        var c = SiteColors.From(null);
        Assert.Equal("#C8FF00", c.Signal);
        Assert.Equal("#21290E", c.Well);
        Assert.Equal("#35430C", c.Line);
        Assert.Equal("#546B00", c.Shade);
        Assert.Equal("#222B0D", c.Face);
        Assert.Equal("#4D620A", c.Side);
        Assert.Equal("#3B4A0B", c.FaceHover);
        Assert.Equal("#D4FF38", c.SolidHover);
    }

    [Theory]
    [InlineData("#000000")]
    [InlineData("#0000FF")]
    [InlineData("#6F0000")]
    [InlineData("#3DA5FF")]
    public void Signal_IsAlwaysReadable(string hex) =>
        Assert.True(SiteColors.Contrast(SiteColors.From(hex).Signal) >= 5);

    [Fact]
    public void BrightColor_StaysAsChosen() => Assert.Equal("#3DA5FF", SiteColors.From("#3DA5FF").Signal);

    [Theory]
    [InlineData("rot")]
    [InlineData("")]
    [InlineData(null)]
    public void InvalidColor_FallsBackToLime(string? hex) => Assert.Equal(SiteColors.DefaultSignal, SiteColors.From(hex).Signal);
}

using ClipManager.Core.Recording;

namespace ClipManager.Core.Tests;

public class MicLevelTests
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(100);

    [Fact]
    public void Level_JumpsUpAndFallsSlowly()
    {
        var level = new MicLevel();
        level.Add([0.05f, -0.1f]);
        level.Update(0, Frame);
        Assert.Equal(-20, level.Db, 3);

        level.Update(0, Frame);
        Assert.Equal(-24, level.Db, 3);
        Assert.Equal(-20, level.HoldDb, 3); // Die Zahl bleibt zum Ablesen stehen

        for (var i = 0; i < 25; i++)
        {
            level.Update(0, Frame);
        }

        Assert.True(level.HoldDb < -40);
    }

    /// <summary>Der Balken zeigt, was im Clip ankommt: mit eingestellter Lautstärke.</summary>
    [Fact]
    public void Gain_IsAddedWhenShown()
    {
        var level = new MicLevel();
        level.Add([0.1f]);
        level.Update(12, Frame);
        Assert.Equal(-8, level.Db, 3);
        Assert.False(level.TooLoud);

        level.Update(25, Frame);
        Assert.True(level.TooLoud);
    }

    [Fact]
    public void Silent_OnlyWithoutAnyNoise()
    {
        var level = new MicLevel();
        for (var i = 0; i < 40; i++)
        {
            level.Add([0.0001f]); // −80 dB, leises Rauschen
            level.Update(-20, Frame);
        }

        Assert.False(level.Silent);
        for (var i = 0; i < 31; i++)
        {
            level.Add([0]);
            level.Update(30, Frame);
        }

        Assert.True(level.Silent);
        Assert.Equal(0, MicLevel.Fraction(new MicLevel().Db));
    }

    [Fact]
    public void Add_IgnoresNonsense()
    {
        var level = new MicLevel();
        level.Add([float.NaN, float.PositiveInfinity]);
        level.Update(0, Frame);
        Assert.Equal(double.NegativeInfinity, level.Db);
    }

    [Theory]
    [InlineData(-60, 0)]
    [InlineData(-90, 0)]
    [InlineData(-15, 0.75)]
    [InlineData(0, 1)]
    [InlineData(12, 1)]
    public void Fraction_FillsTheBar(double db, double expected) => Assert.Equal(expected, MicLevel.Fraction(db), 3);
}

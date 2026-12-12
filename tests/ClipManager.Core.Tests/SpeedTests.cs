using ClipManager.Core.Editing;
using ClipManager.Core.Export;

namespace ClipManager.Core.Tests;

public class SpeedTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void Create_ClampsValues()
    {
        var r = SpeedRange.Create(new TimeRange(S(1), S(2)), 0.01, -1, 9);
        Assert.Equal(SpeedRange.MinSpeed, r.Speed);
        Assert.Equal(0, r.RampIn);
        Assert.Equal(SpeedRange.MaxRamp, r.RampOut);
        Assert.Equal(SpeedRange.MaxSpeed, SpeedRange.Create(new TimeRange(S(1), S(2)), 10).Speed);
    }

    [Fact]
    public void SpeedAt_RampsInLogSpace()
    {
        var r = SpeedRange.Create(new TimeRange(S(0), S(4)), 0.25, 1, 1);
        Assert.Equal(1, r.SpeedAt(-1));
        Assert.Equal(0.5, r.SpeedAt(0.5), 3); // halber Übergang = halbe Verdopplung
        Assert.Equal(0.25, r.SpeedAt(2), 3);
        Assert.Equal(1, r.SpeedAt(4));
    }

    [Fact]
    public void Pieces_NoRamp_ConstantPiecesAndLength()
    {
        var kept = new[] { new TimeRange(S(0), S(10)) };
        var speeds = new[] { SpeedRange.Create(new TimeRange(S(2), S(4)), 0.5, 0, 0) };
        var pieces = SpeedMap.Pieces(kept, speeds);
        Assert.Equal(3, pieces.Count);
        Assert.Equal(new TimeRange(S(2), S(4)), pieces[1].Range);
        Assert.Equal(0.5, pieces[1].Speed);
        Assert.Equal(12, SpeedMap.OutputDuration(pieces).TotalSeconds, 3);
    }

    [Fact]
    public void Pieces_RampIsSplitIntoSteps()
    {
        var kept = new[] { new TimeRange(S(0), S(10)) };
        var speeds = new[] { SpeedRange.Create(new TimeRange(S(2), S(4)), 2, 0.3, 0.3) };
        var pieces = SpeedMap.Pieces(kept, speeds);

        // 1 normal + 3 Stufen rein + Mitte + 3 Stufen raus + 1 normal
        Assert.Equal(9, pieces.Count);
        Assert.All(pieces.Zip(pieces.Skip(1)), p => Assert.Equal(p.First.Range.End, p.Second.Range.Start));
        Assert.True(pieces[1].Speed > 1 && pieces[1].Speed < pieces[2].Speed);
        Assert.Equal(2, pieces[4].Speed);

        // Länge liegt zwischen "alles 2×" und "gar nicht schneller"
        var length = SpeedMap.OutputDuration(pieces).TotalSeconds;
        Assert.InRange(length, 9, 9.5);
    }

    [Fact]
    public void Pieces_RespectCuts()
    {
        var kept = new[] { new TimeRange(S(0), S(3)), new TimeRange(S(5), S(8)) };
        var speeds = new[] { SpeedRange.Create(new TimeRange(S(2), S(6)), 0.5, 0, 0) };
        var pieces = SpeedMap.Pieces(kept, speeds);
        Assert.Equal(4, pieces.Count);
        Assert.Equal(new TimeRange(S(2), S(3)), pieces[1].Range);
        Assert.Equal(new TimeRange(S(5), S(6)), pieces[2].Range);
        Assert.Equal(8, SpeedMap.OutputDuration(pieces).TotalSeconds, 3);
        Assert.Equal(4, SpeedMap.ToOutput(pieces, S(3)).TotalSeconds, 3);
        Assert.Equal(5, SpeedMap.ToOutput(pieces, S(5.5)).TotalSeconds, 3);
    }

    [Fact]
    public void Timeline_SetSpeed_OverwritesOverlap_AndSaves()
    {
        var t = new EditTimeline(S(20));
        Assert.True(t.SetSpeedRange(S(2), S(8), 0.5, 0, 0));
        Assert.True(t.SetSpeedRange(S(4), S(6), 2, 0, 0));
        Assert.Equal(3, t.Speeds.Count);
        Assert.Equal(0.5, t.SpeedAt(S(3)));
        Assert.Equal(2, t.SpeedAt(S(5)));
        Assert.Equal(0.5, t.SpeedAt(S(7)));
        Assert.True(t.IsEdited);

        // 2 + 2 s mit 0,5× = 8 s, 2 s mit 2× = 1 s, Rest 14 s
        Assert.Equal(23, t.OutputDuration.TotalSeconds, 3);

        var copy = new EditTimeline(S(20));
        copy.Load(t.ToState());
        Assert.Equal(t.Speeds, copy.Speeds);

        Assert.True(t.SetSpeedRange(S(0), S(20), 1));
        Assert.Empty(t.Speeds);
        t.Undo();
        Assert.Equal(3, t.Speeds.Count);
    }

    [Fact]
    public void Timeline_RemoveAndMoveEdge()
    {
        var t = new EditTimeline(S(20));
        t.SetSpeedRange(S(2), S(4), 0.5);
        t.SetSpeedRange(S(6), S(8), 2, 0.3, 0.3, smooth: true);
        Assert.Equal(S(6), t.MoveSpeedEdge(0, false, S(10))); // nicht über den Nachbarn
        Assert.Equal(S(1), t.MoveSpeedEdge(0, true, S(1)));
        Assert.True(t.RemoveSpeedAt(S(3)));
        Assert.Single(t.Speeds);
        Assert.True(t.Speeds[0].Smooth);
    }

    [Fact]
    public void Load_OldStateWithoutSpeeds_IsNormal()
    {
        var t = new EditTimeline(S(10));
        t.Load(new ClipEditState { In = 1, Out = 9 });
        Assert.Empty(t.Speeds);
        Assert.Equal(8, t.OutputDuration.TotalSeconds, 3);
    }

    [Fact]
    public void TempoChain_SplitsBelowHalf()
    {
        Assert.Equal(new[] { 2.0 }, ExportCommand.TempoChain(2));
        var chain = ExportCommand.TempoChain(0.1);
        Assert.All(chain, f => Assert.InRange(f, 0.5, 100));
        Assert.Equal(0.1, chain.Aggregate(1.0, (a, b) => a * b), 6);
    }

    [Fact]
    public void Filter_WithSpeed_StretchesVideoAndAudio()
    {
        var plan = ExportPlanner.Plan(50, S(10), 1080, 60);
        var ranges = new[] { new TimeRange(S(0), S(10)) };
        var speeds = new[] { SpeedRange.Create(new TimeRange(S(2), S(4)), 0.25, 0, 0, smooth: true) };
        var filter = ExportCommand.BuildFilter(ranges, S(0), ExportPlanner.DefaultMix(1), plan, 1080, 60, null, speeds: speeds);
        Assert.Contains("setpts=(PTS-STARTPTS)/0.25,minterpolate=fps=60", filter);
        Assert.Contains("trim=start=2:end=4.05,", filter);
        Assert.Contains("atempo=0.5,atempo=0.5,apad=whole_dur=8,atrim=end=8", filter);
        Assert.Contains("concat=n=3:v=1:a=0", filter);
        Assert.Contains("fps=60", filter);
    }

    [Fact]
    public void Filter_WithoutSpeed_Unchanged()
    {
        var plan = ExportPlanner.Plan(50, S(10), 1080, 60);
        var ranges = new[] { new TimeRange(S(0), S(10)) };
        var filter = ExportCommand.BuildFilter(ranges, S(0), ExportPlanner.DefaultMix(1), plan, 1080, 60);
        Assert.DoesNotContain("atempo", filter);
        Assert.DoesNotContain("fps=", filter);
    }

    [Fact]
    public void Timeline_MoveWholeRange_StaysBetweenNeighbors()
    {
        var t = new EditTimeline(S(20));
        t.SetSpeedRange(S(2), S(4), 0.5);
        t.SetSpeedRange(S(8), S(10), 2);
        Assert.Equal(S(5), t.MoveSpeedRange(0, S(5)));
        Assert.Equal(new TimeRange(S(5), S(7)), t.Speeds[0].Range);
        Assert.Equal(S(6), t.MoveSpeedRange(0, S(9))); // stößt an den Nachbarn
        Assert.Equal(S(18), t.MoveSpeedRange(1, S(30))); // nicht übers Ende
        t.Undo();
        Assert.Equal(new TimeRange(S(8), S(10)), t.Speeds[1].Range);
    }
}

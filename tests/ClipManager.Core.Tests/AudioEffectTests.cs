using ClipManager.Core.Audio;
using ClipManager.Core.Editing;
using ClipManager.Core.Export;

namespace ClipManager.Core.Tests;

public class AudioEffectTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static EditTimeline Timeline(int tracks = 3)
    {
        var timeline = new EditTimeline(S(30));
        timeline.InitTracks(tracks, Enumerable.Range(1, tracks - 1));
        return timeline;
    }

    private static AudioEffect Fx(int track, string name) => new() { Track = track, Path = $@"C:\VST3\{name}.vst3", ClassId = name, Name = name, Vendor = "Test" };

    [Fact]
    public void AddMoveRemove_KeepsOrderPerTrack_AndUndo()
    {
        var timeline = Timeline();
        var a = timeline.AddEffect(Fx(1, "A"));
        var master = timeline.AddEffect(Fx(AudioEffect.AllTracks, "Limiter"));
        var b = timeline.AddEffect(Fx(1, "B"));
        Assert.True(timeline.IsEdited);
        Assert.Equal(new[] { "A", "B" }, timeline.EffectsFor(1).Select(e => e.Name));
        Assert.Equal(new[] { "Limiter" }, timeline.EffectsFor(AudioEffect.AllTracks).Select(e => e.Name));

        Assert.True(timeline.MoveEffect(b.Id, -1));
        Assert.Equal(new[] { "B", "A" }, timeline.EffectsFor(1).Select(e => e.Name));
        Assert.False(timeline.MoveEffect(b.Id, -1));
        // „Alle Spuren“ bleibt, wo es war
        Assert.Equal(master.Id, timeline.Effects[1].Id);

        Assert.True(timeline.Undo());
        Assert.Equal(new[] { "A", "B" }, timeline.EffectsFor(1).Select(e => e.Name));

        Assert.True(timeline.RemoveEffect(a.Id));
        Assert.Equal(new[] { "B" }, timeline.EffectsFor(1).Select(e => e.Name));
    }

    [Fact]
    public void State_SavedWithoutUndo_AndSurvivesJson()
    {
        var timeline = Timeline();
        var a = timeline.AddEffect(Fx(2, "Comp"));
        Assert.True(timeline.SetEffectEnabled(a.Id, false));
        Assert.True(timeline.SetEffectState(a.Id, "AAEC"));
        Assert.False(timeline.SetEffectState(a.Id, "AAEC"));

        // Drehen am Plugin legt keinen eigenen Rückgängig-Schritt an: Undo nimmt das Ausschalten zurück.
        var json = System.Text.Json.JsonSerializer.Serialize(timeline.ToState());
        var copy = Timeline();
        copy.Load(System.Text.Json.JsonSerializer.Deserialize<ClipEditState>(json)!);
        var loaded = Assert.Single(copy.Effects);
        Assert.Equal("AAEC", loaded.State);
        Assert.False(loaded.Enabled);
        Assert.Equal(2, loaded.Track);
        Assert.Equal(a.Id, loaded.Id);
    }

    [Fact]
    public void HasActiveEffects_OnlyWhenAudible()
    {
        var timeline = Timeline();
        var a = timeline.AddEffect(Fx(0, "A"));
        // Spur 0 (OBS-Mix) ist standardmäßig aus
        Assert.False(timeline.HasActiveEffects);
        timeline.SetTrackEnabled(0, true);
        Assert.True(timeline.HasActiveEffects);
        timeline.SetEffectEnabled(a.Id, false);
        Assert.False(timeline.HasActiveEffects);
        timeline.AddEffect(Fx(AudioEffect.AllTracks, "L"));
        Assert.True(timeline.HasActiveEffects);
    }

    [Fact]
    public void CopyToAllTracks_ReplacesOtherTracks()
    {
        var timeline = Timeline(4);
        timeline.AddEffect(Fx(3, "Old"));
        timeline.AddEffect(Fx(1, "EQ"));
        timeline.AddEffect(Fx(1, "Comp"));
        timeline.AddEffect(Fx(AudioEffect.AllTracks, "L"));
        Assert.True(timeline.CopyEffectsToAllTracks(1));
        foreach (var track in new[] { 0, 1, 2, 3 })
        {
            Assert.Equal(new[] { "EQ", "Comp" }, timeline.EffectsFor(track).Select(e => e.Name));
        }

        Assert.Single(timeline.EffectsFor(AudioEffect.AllTracks));
        Assert.Equal(timeline.Effects.Count, timeline.Effects.Select(e => e.Id).Distinct().Count());
    }

    [Fact]
    public void Export_PremixedAudio_IsOnlyAudioInput_WithoutGain()
    {
        var plan = new ExportPlan(2000, 128, 720, 60, 1, false);
        var tracks = new[]
        {
            new TrackEdit(1, true, 0.5, new[] { new TimeRange(S(6), S(7)) }),
            new TrackEdit(2, true, 1, Array.Empty<TimeRange>()),
        };
        var ranges = new[] { new TimeRange(S(5), S(10)), new TimeRange(S(12), S(20)) };
        var args = ExportCommand.Build("in.mp4", "out.mp4", ranges, tracks, plan, VideoEncoder.Cpu, 720, 60, premixedAudio: "mix.wav").ToList();
        var inputs = args.Select((a, i) => (a, i)).Where(x => x.a == "-i").Select(x => args[x.i + 1]).ToList();
        Assert.Equal(new[] { "in.mp4", "mix.wav" }, inputs);
        var filter = args[args.IndexOf("-filter_complex") + 1];
        Assert.Contains("[1:a:0]asplit=2", filter);
        Assert.DoesNotContain("[0:a:", filter);
        Assert.DoesNotContain("volume=", filter);
        Assert.Contains("[t0]anull[a]", filter);
        Assert.Contains("[a]", args);
    }

    [Fact]
    public void Library_PlanRecordAndCrashGuard()
    {
        using var dir = new TempDir();
        var lib = new VstLibrary(dir.Path);
        var plan = lib.Plan(new[] { (@"C:\VST3\A.vst3", 1L), (@"C:\VST3\B.vst3", 1L) });
        Assert.Equal(2, plan.Count);
        lib.Record(@"C:\VST3\A.vst3", 1, new[] { new VstPluginInfo(@"C:\VST3\A.vst3", "id1", "Pro-Q", "FabFilter", "Fx|EQ") });
        lib.Record(@"C:\VST3\B.vst3", 1, Array.Empty<VstPluginInfo>(), failed: true);
        lib.Save();

        var again = new VstLibrary(dir.Path);
        Assert.Empty(again.Plan(new[] { (@"C:\VST3\A.vst3", 1L), (@"C:\VST3\B.vst3", 1L) }));
        Assert.Single(again.Plan(new[] { (@"C:\VST3\A.vst3", 2L), (@"C:\VST3\B.vst3", 1L) }));
        Assert.Equal("EQ", Assert.Single(again.Plugins).Kind);

        // Absturz beim Laden: Wächter-Datei bleibt liegen → beim nächsten Start gesperrt
        _ = again.Guard(@"C:\VST3\A.vst3");
        var afterCrash = new VstLibrary(dir.Path);
        Assert.Equal(@"C:\VST3\A.vst3", afterCrash.RecoverAfterCrash());
        Assert.True(afterCrash.IsBlocked(@"c:\vst3\a.vst3"));
        Assert.Empty(afterCrash.Plugins);
        Assert.Null(afterCrash.RecoverAfterCrash());
        afterCrash.Unblock(@"C:\VST3\A.vst3");
        Assert.Single(afterCrash.Plugins);

        using (afterCrash.Guard(@"C:\VST3\A.vst3"))
        {
        }

        Assert.Null(new VstLibrary(dir.Path).RecoverAfterCrash());
    }

    [Fact]
    public void Search_AllWordsInNameVendorOrKind()
    {
        var list = new[]
        {
            new VstPluginInfo("a", "1", "Pro-Q 4", "FabFilter", "Fx|EQ"),
            new VstPluginInfo("b", "2", "ValhallaRoom", "Valhalla DSP", "Fx|Reverb"),
        };
        Assert.Equal(2, VstLibrary.Search(list, "").Count);
        Assert.Equal("ValhallaRoom", Assert.Single(VstLibrary.Search(list, "reverb")).Name);
        Assert.Equal("Pro-Q 4", Assert.Single(VstLibrary.Search(list, "fab eq")).Name);
        Assert.Empty(VstLibrary.Search(list, "fab reverb"));
    }

    [Fact]
    public void EffectRange_OwnChain_EdgesUndoJson()
    {
        var timeline = Timeline();
        var whole = timeline.AddEffect(Fx(1, "EQ"));
        var range = timeline.AddEffectRange(1, S(8), S(4))!;
        Assert.Equal(4, range.Start);
        Assert.Equal(8, range.End);
        var hall = Fx(1, "Hall");
        hall.RangeId = range.Id;
        var r1 = timeline.AddEffect(hall);
        var echo = Fx(1, "Echo");
        echo.RangeId = range.Id;
        timeline.AddEffect(echo);

        // Ganze Spur und Bereich sind getrennte Ketten
        Assert.Equal(new[] { "EQ" }, timeline.EffectsFor(1).Select(e => e.Name));
        Assert.Equal(new[] { "Hall", "Echo" }, timeline.EffectsFor(1, range.Id).Select(e => e.Name));
        Assert.True(timeline.MoveEffect(r1.Id, 1));
        Assert.Equal(new[] { "Echo", "Hall" }, timeline.EffectsFor(1, range.Id).Select(e => e.Name));
        Assert.True(timeline.HasActiveEffects);

        Assert.Same(timeline.FindEffectRange(range.Id), timeline.EffectRangeAt(1, S(5)));
        Assert.Null(timeline.EffectRangeAt(1, S(9)));
        Assert.Null(timeline.EffectRangeAt(2, S(5)));

        Assert.Equal(S(10), timeline.MoveEffectRangeEdge(range.Id, start: false, S(10)));
        Assert.Equal(S(4.1), timeline.MoveEffectRangeEdge(range.Id, start: false, S(1)));

        var json = System.Text.Json.JsonSerializer.Serialize(timeline.ToState());
        var copy = Timeline();
        copy.Load(System.Text.Json.JsonSerializer.Deserialize<ClipEditState>(json)!);
        var loaded = Assert.Single(copy.EffectRanges);
        Assert.Equal(4.1, loaded.End, 6);
        Assert.Equal(2, copy.EffectsFor(1, loaded.Id).Count);

        // „Auf alle Spuren kopieren“ fasst die Bereiche nicht an
        Assert.True(timeline.CopyEffectsToAllTracks(1));
        Assert.Equal(2, timeline.EffectsFor(1, range.Id).Count);
        Assert.Single(timeline.EffectsFor(2));

        Assert.True(timeline.RemoveEffectRange(range.Id));
        Assert.Empty(timeline.EffectRanges);
        Assert.DoesNotContain(timeline.Effects, e => e.RangeId != null);
        Assert.Contains(timeline.Effects, e => e.Id == whole.Id);
        Assert.True(timeline.Undo());
        Assert.Single(timeline.EffectRanges);
        Assert.Equal(2, timeline.EffectsFor(1, range.Id).Count);
    }

    [Fact]
    public void EffectRange_Gain_RampsInside()
    {
        var range = new EffectRange { Start = 2, End = 4 };
        Assert.Equal(0, range.GainAt(1.9));
        Assert.Equal(0, range.GainAt(2));
        Assert.Equal(0.5, range.GainAt(2.005), 6);
        Assert.Equal(1, range.GainAt(3));
        Assert.Equal(0.5, range.GainAt(3.995), 6);
        Assert.Equal(0, range.GainAt(4));
    }

    [Fact]
    public void AltDrag_MovesWholeBlocks_KeepsLength()
    {
        var timeline = Timeline();
        timeline.MuteTrackRange(1, S(2), S(4));
        timeline.MuteTrackRange(1, S(10), S(12));
        var before = timeline.Tracks[1].Muted;
        timeline.BeginChange();
        Assert.Equal(S(6), timeline.MoveMutedRange(1, before, 0, S(6), recordUndo: false));
        Assert.Equal(S(28), timeline.MoveMutedRange(1, before, 0, S(29), recordUndo: false));
        Assert.Equal(S(6), timeline.MoveMutedRange(1, before, 0, S(6), recordUndo: false));
        Assert.Equal(new[] { (6.0, 8.0), (10.0, 12.0) }, timeline.Tracks[1].Muted.Select(r => (r.Start.TotalSeconds, r.End.TotalSeconds)));

        timeline.DuckTrackRange(2, S(1), S(3), -12, 0.3, 0.3);
        var ducks = timeline.Tracks[2].Ducked;
        Assert.Equal(S(0), timeline.MoveDuckRange(2, ducks, 0, S(-5)));
        var duck = Assert.Single(timeline.Tracks[2].Ducked);
        Assert.Equal((0.0, 2.0, -12.0), (duck.Range.Start.TotalSeconds, duck.Range.End.TotalSeconds, duck.Db));

        var fx = timeline.AddEffectRange(1, S(5), S(7))!;
        Assert.Equal(S(20), timeline.MoveEffectRange(fx.Id, S(20)));
        Assert.Equal((20.0, 22.0), (timeline.EffectRanges[0].Start, timeline.EffectRanges[0].End));
        Assert.True(timeline.Undo());
        Assert.Equal(5.0, timeline.EffectRanges[0].Start);
    }
}

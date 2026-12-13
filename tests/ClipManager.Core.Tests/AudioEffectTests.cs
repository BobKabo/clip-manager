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
}

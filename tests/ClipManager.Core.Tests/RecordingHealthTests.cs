using ClipManager.Core.Obs;
using ClipManager.Core.Recording;
using ClipManager.Core.Toast;

namespace ClipManager.Core.Tests;

public sealed class RecordingHealthTests
{
    private static readonly TimeSpan Long = TimeSpan.FromHours(1);

    /// <summary>Stand, den die Aufnahme vor so vielen Sekunden geschrieben hat.</summary>
    private static RecordingStatus Status(string text, int age = 1) => RecordingStatus.Parse(text + "\ntime=1000", DateTimeOffset.FromUnixTimeSeconds(1000 + age));

    private static RecordingHealth Health(RecordingStatus status, bool on = true, bool available = true, TimeSpan? since = null) =>
        RecordingHealth.Of(on, available, status, since ?? Long);

    [Theory]
    [InlineData("recorder=capturing\nstate=capturing\ngame=Valorant", RecorderMood.Recording, "Nimmt auf: Valorant", "")]
    [InlineData("recorder=capturing\nstate=idle\ngame=Valorant\npicture=0", RecorderMood.Recording, "Nimmt den Desktop auf, kein Bild von Valorant",
        "Valorant läuft, aber Clippy bekommt kein Bild davon.")]
    [InlineData("recorder=ending\nstate=idle", RecorderMood.Recording, "Spiel ist zu, letzter Clip geht noch", "")]
    [InlineData("recorder=idle\nstate=idle", RecorderMood.Ready, "Bereit, wartet auf ein Spiel", "")]
    [InlineData("recorder=idle\nstate=idle\ngame=Valorant\npicture=0", RecorderMood.NotRecording, "Nimmt NICHT auf: kein Bild von Valorant",
        "Valorant läuft, aber Clippy bekommt kein Bild davon.")]
    [InlineData("recorder=ending\nstate=idle\ngame=Valorant\npicture=0", RecorderMood.NotRecording, "Nimmt NICHT auf: kein Bild von Valorant",
        "Valorant läuft, aber Clippy bekommt kein Bild davon.")]
    [InlineData("recorder=paused\nstate=idle", RecorderMood.NotRecording, "Nimmt NICHT auf: pausiert", "Du hast die Aufnahme pausiert.")]
    [InlineData("recorder=obs\nstate=idle", RecorderMood.NotRecording, "Nimmt NICHT auf: OBS läuft", "Solange OBS läuft, überlässt Clippy ihm das Spiel.")]
    [InlineData("recorder=failed\nstate=idle\nerror=Kein Platz", RecorderMood.NotRecording, "Nimmt NICHT auf: Aufnahme läuft nicht", "Kein Platz")]
    [InlineData("recorder=starting\nstate=idle", RecorderMood.Starting, "Aufnahme startet …", "")]
    public void EveryState_SaysWhetherAClipIsPossible(string text, RecorderMood mood, string headline, string reason)
    {
        var health = Health(Status(text));
        Assert.Equal((mood, headline, reason), (health.Mood, health.Headline, health.Reason));
        Assert.Equal(mood == RecorderMood.NotRecording, health.IsBad);
    }

    [Fact]
    public void DeadRecorder_IsNeverCalledOff_AndRedWithin25Seconds()
    {
        const int timer = 2; // so oft sieht das Hauptfenster nach
        Assert.True(GameAudioStatus.StaleSeconds + 1 + timer <= 25);
        var dead = Health(Status("recorder=capturing\nstate=capturing\ngame=Valorant", GameAudioStatus.StaleSeconds + 1));
        Assert.Equal((RecorderMood.NotRecording, "Nimmt NICHT auf: Aufnahme läuft nicht", true), (dead.Mood, dead.Headline, dead.CanRetry));

        // Nach dem Start von Clippy war sie nie da
        Assert.True(RecordingHealth.StartTime.TotalSeconds + timer <= 25);
        Assert.Equal(RecorderMood.Starting, Health(new RecordingStatus(), since: TimeSpan.FromSeconds(5)).Mood);
        Assert.True(Health(new RecordingStatus(), since: RecordingHealth.StartTime).IsBad);
    }

    [Fact]
    public void NewSettings_RestartWithoutAlarm()
    {
        Assert.Equal(RecorderMood.Starting, Health(Status("recorder=closed", 3)).Mood);
        Assert.True(Health(Status("recorder=closed", GameAudioStatus.StaleSeconds + 1)).IsBad);
    }

    [Fact]
    public void SwitchedOff_IsGrey_EvenWithoutTheProgram()
    {
        foreach (var available in new[] { true, false })
        {
            var off = Health(new RecordingStatus(), on: false, available: available);
            Assert.Equal((null, "Aufnahme ist aus", false), (off.Mood, off.Headline, off.IsBad));
        }
    }

    [Fact]
    public void MissingProgram_IsRedAtOnce_ButRetryWouldNotHelp()
    {
        var health = Health(new RecordingStatus(), available: false, since: TimeSpan.Zero);
        Assert.True(health.IsBad);
        Assert.False(health.CanRetry);
        Assert.Contains("fehlt", health.Reason);
    }

    // ---------- Warnung beim Spielen ----------

    [Fact]
    public void Warning_IsOnByDefault_AndSurvivesSaving()
    {
        Assert.True(ToastConfig.Parse("").WarnEnabled); // Einstellungen von vor dem Update
        Assert.False(ToastConfig.Parse(new ToastConfig { WarnEnabled = false }.Serialize()).WarnEnabled);
        Assert.False(new ToastConfig { WarnEnabled = true }.Active); // hält allein kein Programm am Laufen
    }

    [Fact]
    public void Warning_IsReadable_WhateverTheClipLooksLike()
    {
        var config = new ToastConfig { Design = "mikrowolf", Duration = 1, Color = "#00FF00" }.ForAlarm("Nimmt NICHT auf");
        Assert.Equal((ToastDesigns.All[0].Id, "#E5484D", "Nimmt NICHT auf"), (config.Design, config.Color, config.Text));
        Assert.True(config.Duration >= 5);
        Assert.Equal("standstill", ToastSignal.Parse("event=standstill\ngame=Valorant\ntext=Aufnahme ist pausiert\n")!.Event);
    }
}

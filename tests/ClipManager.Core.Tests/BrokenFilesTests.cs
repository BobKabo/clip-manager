using ClipManager.Core.Library;
using ClipManager.Core.Recording;
using ClipManager.Core.Toast;
using Microsoft.Data.Sqlite;

namespace ClipManager.Core.Tests;

/// <summary>Kaputte Dateien: beiseitelegen und weitermachen, nie löschen und nie still überschreiben.</summary>
public sealed class BrokenFilesTests
{
    private static readonly DateTime At = new(2026, 12, 28, 5, 6, 7);

    [Fact]
    public void Library_Broken_IsSetAsideAndStartsEmpty()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "library.db");
        var garbage = Enumerable.Range(0, 9000).Select(i => (byte)(i * 7 + 13)).ToArray();
        File.WriteAllBytes(path, garbage);
        Assert.Equal(26, Assert.Throws<SqliteException>(() => new LibraryDb(path)).SqliteErrorCode); // So startete Clippy gar nicht

        var db = LibraryDb.OpenOrSetAside(path, At, out var aside);

        Assert.Equal(Path.Combine(dir.Path, "library.kaputt-2026-12-28 05-06-07.db"), aside);
        Assert.Equal(garbage, File.ReadAllBytes(aside!));
        db.SetFavorite("a.mp4", true);
        Assert.Contains("a.mp4", new LibraryDb(path).GetFavorites());
        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public void Library_Healthy_StaysAsItIs()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "library.db");
        new LibraryDb(path).SetFavorite("a.mp4", true);

        Assert.Contains("a.mp4", LibraryDb.OpenOrSetAside(path, At, out var aside).GetFavorites());

        Assert.Null(aside);
        SqliteConnection.ClearAllPools();
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    /// <summary>Nur gerade gesperrt oder nicht erreichbar ist nicht kaputt.</summary>
    [Fact]
    public void Library_NotReachable_IsNotTouched()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "library.db");
        Directory.CreateDirectory(path);
        Assert.Throws<SqliteException>(() => LibraryDb.OpenOrSetAside(path, At, out _));
        Assert.True(Directory.Exists(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("\0\0\0\0")]
    [InlineData("{ \"clip\": { \"seconds\": 30")]
    public void Recording_Broken_IsSetAside(string text)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, RecordingConfig.FileName);
        File.WriteAllText(path, text);

        Assert.Null(RecordingConfig.LoadOrSetAside(path, At, out var aside));

        Assert.Equal(Path.Combine(dir.Path, "aufnahme.kaputt-2026-12-28 05-06-07.json"), aside);
        Assert.Equal(text, File.ReadAllText(aside!));
        Assert.False(File.Exists(path));

        // Zweimal in derselben Sekunde: Die erste Kopie bleibt
        File.WriteAllText(path, "[");
        RecordingConfig.LoadOrSetAside(path, At, out var second);
        Assert.NotEqual(aside, second);
        Assert.Equal(text, File.ReadAllText(aside!));
    }

    [Fact]
    public void Recording_MissingOrFine_IsNotSetAside()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, RecordingConfig.FileName);
        Assert.Null(RecordingConfig.LoadOrSetAside(path, At, out var aside));
        Assert.Null(aside);
        new RecordingConfig { Clip = { Seconds = 90 } }.Save(path);
        Assert.Equal(90, RecordingConfig.LoadOrSetAside(path, At, out aside)!.Clip.Seconds);
        Assert.Null(aside);
    }
}

public sealed class SameHotkeyTests
{
    private static RecordingHotkey Key(string key, bool ctrl = false, string? label = null) => new() { Key = key, Ctrl = ctrl, Label = label };

    [Fact]
    public void Same_CountsKeyAndModifiers_NotTheLabel()
    {
        Assert.True(Key("OBS_KEY_F9").IsSame(Key("OBS_KEY_F9", label: "F9")));
        Assert.False(Key("OBS_KEY_F9").IsSame(Key("OBS_KEY_F9", ctrl: true)));
        Assert.False(Key("OBS_KEY_F9").IsSame(Key("OBS_KEY_F10")));
        Assert.False(Key("OBS_KEY_F9").IsSame(null));
        Assert.False(Key("").IsSame(Key("")));
    }

    /// <summary>Schon doppelt gespeichert: Clippen ist wichtiger als die Pause.</summary>
    [Fact]
    public void Load_DropsThePauseKey_WhenItIsTheClipKey()
    {
        var both = new RecordingConfig { Hotkeys = { Clip = Key("OBS_KEY_F9"), Pause = Key("OBS_KEY_F9") } }.Copy();
        Assert.Equal(("OBS_KEY_F9", null), (both.Hotkeys.Clip!.Key, both.Hotkeys.Pause));

        var fine = new RecordingConfig { Hotkeys = { Clip = Key("OBS_KEY_F9"), Pause = Key("OBS_KEY_F9", ctrl: true) } }.Copy();
        Assert.NotNull(fine.Hotkeys.Pause);
    }

    [Fact]
    public void FromObs_ClipKeyThatIsThePauseKeyHere_WinsOverPause()
    {
        var before = new RecordingConfig { Hotkeys = { Clip = Key("OBS_KEY_F9"), Pause = Key("OBS_KEY_F10") } };
        var config = new RecordingConfig { Hotkeys = { Clip = Key("OBS_KEY_F10") } }.KeepFrom(before);
        Assert.Equal(("OBS_KEY_F10", null), (config.Hotkeys.Clip!.Key, config.Hotkeys.Pause));
    }
}

public sealed class RecorderHonestyTests
{
    private static RecordingStatus Status(string text) => RecordingStatus.Parse(text + "\ntime=100", DateTimeOffset.FromUnixTimeSeconds(101));

    /// <summary>„Spiel, sonst Desktop“: Solange OBS das Bild vom Spiel nicht hat, ist der Desktop im Clip.</summary>
    [Theory]
    [InlineData("state=idle\nrecorder=capturing\ngame=Valorant\npicture=1", "Nimmt auf: Desktop", "Desktop")]
    [InlineData("state=idle\nrecorder=capturing\ngame=Valorant\npicture=0", "Nimmt den Desktop auf, kein Bild von Valorant", "Desktop")]
    [InlineData("state=capturing\nrecorder=capturing\ngame=Valorant\npicture=1", "Nimmt auf: Valorant", "Valorant")]
    public void Status_NamesTheGameOnlyWhenItIsInThePicture(string text, string headline, string what)
    {
        var status = Status(text);
        Assert.Equal((headline, what), (status.Headline, status.What));
    }

    [Fact]
    public void Signal_CarriesTheGameWithoutPicture()
    {
        Assert.Equal("Valorant", ToastSignal.Parse("event=state\ngame=\ntext=idle\nnopicture=Valorant\n")!.NoPicture);
        Assert.Equal("", ToastSignal.Parse("event=state\ngame=\ntext=idle\n")!.NoPicture); // Aufnahme von vor dem Update
    }
}

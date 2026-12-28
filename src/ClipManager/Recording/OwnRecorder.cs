using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ClipManager.Core;
using ClipManager.Core.Recording;
using ClipManager.Core.Toast;

namespace ClipManager.Recording;

/// <summary>
/// Clippys eigene Aufnahme. Aufnehmen tut ein eigenes kleines Programm (<c>rekorder\ClippyRekorder.exe</c>), das Mini-Programm im
/// Tray startet es und passt darauf auf. Hier: einschalten, Einstellungen speichern, Stand lesen.
/// </summary>
internal static class OwnRecorder
{
    private static readonly string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppIdentity.DataFolder);
    private static readonly DispatcherTimer SaveTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private static RecordingConfig? _config;
    private static bool? _isOn;

    static OwnRecorder() => SaveTimer.Tick += (_, _) => Flush();

    /// <summary>Ein- oder ausgeschaltet.</summary>
    public static event Action? Switched;

    public static string ExePath => Path.Combine(App.AppDirectory, "rekorder", "ClippyRekorder.exe");

    /// <summary>Fehlt nur in selbst gebauten Versionen.</summary>
    public static bool IsAvailable => ToastMini.IsAvailable && File.Exists(ExePath);

    /// <summary>Die Aufnahme ist eingeschaltet.</summary>
    public static bool IsOn => _isOn ??= ToastMini.Load().Recording;

    /// <summary>Einstellungen, null = noch nie eingerichtet. Nach dem Ändern <see cref="Save"/> aufrufen.</summary>
    public static RecordingConfig? Config => _config ??= Load();

    /// <summary>Die Einstellungen waren kaputt und liegen jetzt hier, null = alles gut.</summary>
    public static string? BrokenConfig { get; private set; }

    private static RecordingConfig? Load()
    {
        var config = RecordingConfig.LoadOrSetAside(RecordingConfig.DefaultPath, DateTime.Now, out var aside);
        BrokenConfig = aside ?? BrokenConfig;
        return config;
    }

    public static RecordingStatus Status() => RecordingStatus.Read(Path.Combine(DataFolder, RecordingStatus.FileName), DateTimeOffset.UtcNow);

    private static DateTime _expected = DateTime.UtcNow;

    /// <summary>Gerade eingeschaltet oder neu versucht: Sie darf jetzt einen Moment brauchen.</summary>
    public static void ExpectStart() => _expected = DateTime.UtcNow;

    /// <summary>Der Stand für die Anzeige, überall derselbe.</summary>
    public static RecordingHealth Health(RecordingStatus? status = null) => RecordingHealth.Of(IsOn, IsAvailable, status ?? Status(), DateTime.UtcNow - _expected);

    /// <summary>Nochmal versuchen, egal was davon gerade nicht läuft.</summary>
    public static void Retry()
    {
        ExpectStart();
        if (!ToastMini.IsRunning)
        {
            ToastMini.Start();
            return;
        }

        ToastMini.RetryRecorder();
        _ = Link?.SendAsync("retry");
    }

    /// <summary>Beim Start von Clippy: einmal übernehmen, was in der ersten eingebauten Aufnahme (bis v0.29) eingestellt war.</summary>
    public static void TakeOverOldSettings()
    {
        var settings = App.Settings;
        ToastAutostart.Set(false, "", AppIdentity.RecorderAutostart); // Startet jetzt das Mini-Programm
        try
        {
            // Auch ausgeschaltet mitnehmen, dann stimmt alles, sobald man sie wieder einschaltet
            if (Config is null && (RecordingMigration.Load(RecordingMigration.OldPath) ?? (settings.RecorderEnabled ? RecordingMigration.Convert("{}") : null)) is { } old)
            {
                old.Save(RecordingConfig.DefaultPath);
                _config = old;
            }

            if (!settings.RecorderEnabled)
            {
                return;
            }

            if (Config is not null)
            {
                ToastConfig.Update(ToastConfig.DefaultPath, c =>
                {
                    c.Autostart = settings.RecorderAutostart || c is { Active: true, Autostart: true };
                    c.Recording = true;
                });
                Log.Info("Aufnahme: Einstellungen von vorher übernommen");
            }

            (settings.RecorderEnabled, settings.RecorderAutostart) = (false, false);
            App.SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Einstellungen der alten Aufnahme übernehmen", ex); // Beim nächsten Start nochmal
        }
    }

    /// <summary>Verbindung zur Aufnahme, solange die Seite offen ist.</summary>
    public static RecorderLink? Link { get; set; }

    /// <summary>Speichern und der Aufnahme Bescheid geben. Beim Ziehen an einem Regler nur einmal am Ende.</summary>
    public static void Save()
    {
        SaveTimer.Stop();
        SaveTimer.Start();
    }

    public static void Flush()
    {
        if (!SaveTimer.IsEnabled)
        {
            return;
        }

        SaveTimer.Stop();
        Write();
    }

    private static void Write()
    {
        try
        {
            _config?.Save(RecordingConfig.DefaultPath);
            _ = Link?.SendAsync("reload");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Aufnahme-Einstellungen speichern", ex);
        }
    }

    /// <summary>Andere Einstellungen nehmen (aus OBS übernommen oder ganz neu).</summary>
    public static void Use(RecordingConfig config)
    {
        SaveTimer.Stop();
        _config = config;
        Write();

        // Namen der Spuren gelten auch im Editor, der Ordner in der Bibliothek
        var settings = App.Settings;
        PassTrackNamesOn();
        if (config.Clip.Folder.Length > 0)
        {
            settings.AddClipFolder(config.Clip.Folder);
        }

        App.SaveSettings();
    }

    public static void PassTrackNamesOn()
    {
        var tracks = OwnRecorder.Config?.Audio.Tracks ?? [];
        App.Settings.TrackNames = tracks.Index().Where(t => t.Item.Name.Length > 0).ToDictionary(t => t.Index, t => t.Item.Name);
    }

    /// <summary>Clippy nimmt ab jetzt auf.</summary>
    /// <param name="clipSound">Leer = kein Ton, null = wie zuletzt.</param>
    /// <param name="clipSoundVolume">Null = wie zuletzt.</param>
    /// <param name="toast">Clip-Einblendung an oder aus, null = wie zuletzt.</param>
    public static void TurnOn(string? clipSound, int? clipSoundVolume, bool? toast = null)
    {
        ToastMini.Change(c =>
        {
            c.Recording = true;
            c.Autostart = true;
            c.Paused = false;
            c.ClipSound = clipSound ?? c.ClipSound;
            c.ClipSoundVolume = clipSound is null ? c.ClipSoundVolume : clipSoundVolume ?? c.ClipSoundVolume;
            c.Enabled = toast ?? c.Enabled;
        });
        _isOn = true;
        ExpectStart();
        Log.Info("Aufnahme: eingeschaltet");
        Switched?.Invoke();
    }

    /// <summary>Aufnahme ausschalten. Die Einstellungen bleiben für das nächste Mal.</summary>
    public static void TurnOff()
    {
        Flush();
        ToastMini.Change(c => c.Recording = false);
        _isOn = false;
        Log.Info("Aufnahme: ausgeschaltet");
        Switched?.Invoke();
    }
}

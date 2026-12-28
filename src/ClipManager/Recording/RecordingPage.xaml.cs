using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ClipManager.Core;
using ClipManager.Core.Obs;
using ClipManager.Core.Recording;

namespace ClipManager.Recording;

/// <summary>
/// Einstellungen → Aufnahme: ein- und ausschalten und alles einstellen. Die Seite spricht nur mit der laufenden Aufnahme, solange man sie
/// sieht.
/// </summary>
public partial class RecordingPage : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private JsonObject? _catalog;
    private bool _busy;
    private string _tab = "SoundTab";
    private DateTime _pressed;

    public RecordingPage()
    {
        InitializeComponent();
        PrepareTracks();
        _timer.Tick += (_, _) => ShowStatus();
        IsVisibleChanged += (_, _) => SetActive(IsVisible && OwnRecorder.IsOn);
        PrepareForms();
    }

    /// <summary>Ein- oder ausgeschaltet: Die Seite „Einblendung“ zieht dann nach.</summary>
    public event Action? ModeChanged;

    private static RecordingConfig Config => OwnRecorder.Config!;

    /// <summary>Beim Öffnen der Einstellungen.</summary>
    public void Refresh()
    {
        var own = OwnRecorder.IsOn && OwnRecorder.Config is not null;
        OnSwitch.IsChecked = own;
        OnSwitch.IsEnabled = own || OwnRecorder.IsAvailable;
        MissingHint.Visibility = OnSwitch.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
        OtherTracksCard.Visibility = own ? Visibility.Collapsed : Visibility.Visible;
        _otherTracks.Refresh();
        OwnPage.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        if (own)
        {
            ShowMixer();
            ShowTracks();
            ShowPicture();
            ShowClip();
            ShowGames();
            ShowStart();
            ShowStatus();
        }

        SetActive(IsVisible && own);
    }

    // ---------- Verbindung zur Aufnahme ----------

    private void SetActive(bool on)
    {
        if (!on)
        {
            _timer.Stop();
            OwnRecorder.Flush();
            var old = OwnRecorder.Link;
            OwnRecorder.Link = null;
            if (old is not null)
            {
                _ = old.DisposeAsync().AsTask();
            }

            return;
        }

        _timer.Start();
        if (OwnRecorder.Link is not null)
        {
            return;
        }

        var link = new RecorderLink();
        link.Connected += there => Dispatcher.BeginInvoke(async () =>
        {
            if (OwnRecorder.Link == link)
            {
                await ConnectedAsync(there);
            }
        });
        link.Levels += OnLevels;
        OwnRecorder.Link = link;
        _ = link.ShowLevelsAsync(_tab == "SoundTab");
        link.Start();
    }

    private async Task ConnectedAsync(bool there)
    {
        if (!there || OwnRecorder.Link is not { } link)
        {
            ShowStatus();
            return;
        }

        var answer = await link.AskAsync("catalog");
        if (answer?["data"] is not JsonObject catalog)
        {
            return;
        }

        _catalog = catalog;
        if (Config.Encoder.Id.Length == 0 && BestEncoder() is { } best)
        {
            // Neu ohne OBS eingerichtet: Erst jetzt steht fest, was die Grafikkarte kann
            Config.Encoder = RecordingPresets.Encoder(RecordingPresets.QualityOf(Config.Encoder) ?? ObsQuality.Medium, best);
            OwnRecorder.Save();
        }

        ShowPicture();
        await ShowFormsAsync();
        ShowStatus();
    }

    private IEnumerable<(string Id, string Name)> Encoders(bool video) => ((_catalog?["encoders"] as JsonArray)?.OfType<JsonObject>() ?? [])
        .Where(e => ObsValue.Flag(e["video"]) == video).Select(e => (ObsValue.Text(e["id"]) ?? "", ObsValue.Text(e["name"]) ?? ""));

    private string? BestEncoder()
    {
        var there = Encoders(true).Select(e => e.Id).ToHashSet();
        return new[] { "obs_nvenc_h264_tex", "h264_texture_amf", "obs_qsv11_v2", "obs_x264" }.FirstOrDefault(there.Contains);
    }

    // ---------- Stand ----------

    private async void ShowStatus()
    {
        if (OwnRecorder.Config is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var status = OwnRecorder.Status();
        var state = OwnRecorder.Link is { IsConnected: true } link ? (await link.AskAsync("state"))?["data"] as JsonObject : null;
        if (!OwnRecorder.IsOn || OwnRecorder.Config is null)
        {
            return;
        }

        var seconds = Config.Clip.Seconds;
        var buffered = (int)Math.Round(status.Fill(now) * status.ClipSeconds);
        StatusTitle.Text = status.IsRunning ? status.Headline : L.T("Aufnahme startet …");
        StatusIcon.Content = status.Game.Length > 0 ? Views.GameIcons.Get(status.Game) : null;
        BufferText.Text = $"{Time(buffered)} / {Time(seconds)}";
        BufferBar.Value = status.Fill(now);
        var key = Config.Hotkeys.Clip is { Key.Length: > 0 } hotkey ? hotkey.Text : null;
        StatusSub.Text = status.State switch
        {
            "capturing" or "ending" when status.Saving => L.T("Clip wird gespeichert …"),
            "capturing" or "ending" => key is null ? L.F($"„Clip speichern“ sichert die letzten {Words(seconds)}.") : L.F($"Drück {key}, dann sind die letzten {Words(seconds)} ein Clip."),
            "idle" => L.T("Sobald du ein Spiel startest, geht es von selbst los."),
            "paused" => L.T("Gerade wird nichts aufgenommen."),
            "obs" => L.T("Solange OBS läuft, überlässt Clippy ihm das Spiel. Mach OBS zu, dann geht es hier weiter."),
            "failed" => L.T("Clippy versucht es gleich von selbst nochmal."),
            _ => L.T("Einen Moment …"),
        };

        var facts = new List<string>();
        var encoder = ObsValue.Text(state?["encoder"]) is { Length: > 0 } e ? e : status.Encoder;
        if (encoder.Length > 0)
        {
            facts.Add(L.F($"Kodierer: {encoder}"));
        }

        if (state is not null)
        {
            var (width, height) = (ObsValue.Number(state["width"]), ObsValue.Number(state["height"]));
            if (width > 0 && status.State is "capturing" or "ending")
            {
                facts.Add(L.F($"Bild: {width} × {height}, {Config.Video.Fps.ToString("0.##", L.Culture)} FPS"));
            }

            facts.Add(L.F($"Prozessor: {ObsValue.Number(state["cpu"]) ?? 0:0.0} %"));
            facts.Add(L.F($"Arbeitsspeicher: {(ObsValue.Number(state["memory"]) ?? 0) / 1048576:0} MB"));
            if (status.IsAdmin)
            {
                facts.Add(L.T("mit Adminrechten"));
            }

            facts.Add(L.F($"Verlorene Bilder: {(ObsValue.Number(state["lagged"]) ?? 0) + (ObsValue.Number(state["skipped"]) ?? 0):0}"));
        }

        StatusFacts.Text = string.Join("   ·   ", facts.Select(f => f.Replace(' ', '\u00A0')));
        StatusFacts.Visibility = facts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipButton.IsEnabled = status.CanSave;
        PauseButton.IsEnabled = status.IsRunning;
        PauseButton.Content = status.State == "paused" ? L.T("Fortsetzen") : L.T("Pause");
        ShowProblem(status);
        if (Window.GetWindow(this)?.WindowState is { } window && OwnRecorder.Link is { } levels)
        {
            // Minimiert braucht niemand Pegel
            var want = _tab == "SoundTab" && window != WindowState.Minimized;
            if (want != _levelsOn)
            {
                _levelsOn = want;
                _ = levels.ShowLevelsAsync(want);
            }
        }
    }

    private bool _levelsOn = true;

    private void ShowProblem(RecordingStatus status)
    {
        var retry = false;
        string? text = null;
        if (!OwnRecorder.IsAvailable)
        {
            text = L.T("Das Aufnahme-Programm fehlt. Vielleicht hat ein Virenscanner es gelöscht. Installier Clippy bitte neu.");
        }
        else if (!status.IsRunning && DateTime.UtcNow - _pressed > TimeSpan.FromSeconds(15))
        {
            text = ToastMini.IsRunning ? L.T("Die Aufnahme antwortet nicht. Clippys Symbol neben der Uhr startet sie gleich nochmal.")
                : L.T("Die Aufnahme läuft gerade nicht.");
            retry = !ToastMini.IsRunning;
        }
        else if (status.State == "failed" || status.Error.Length > 0)
        {
            text = status.Error.Length > 0 ? status.Error : L.T("Die Aufnahme geht gerade nicht.");
            retry = true;
        }
        else if (status is { NoPicture: true, ShowsDesktop: true })
        {
            text = L.F($"{status.Game} läuft, aber Clippy bekommt kein Bild davon. ") + L.T("Solange ist dein Desktop im Clip.");
        }
        else if (status.NoPicture)
        {
            text = L.F($"{status.Game} läuft, aber Clippy bekommt kein Bild davon. ")
                + (status.IsAdmin ? L.T("Wahrscheinlich verhindert es ein Anti-Cheat.") : L.T("Läuft das Spiel als Administrator? Dann schalt unter „Start und Leistung“ „Mit Adminrechten aufnehmen“ ein. Sonst verhindert es ein Anti-Cheat."))
                + L.T(" Unter „Spiele“ kannst du stattdessen den ganzen Desktop aufnehmen.");
        }
        else if (status.LastClipError.Length > 0)
        {
            text = L.T("Der letzte Clip wurde nicht gespeichert: ") + status.LastClipError;
        }

        ProblemBox.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        ProblemText.Text = text ?? "";
        RetryButton.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        _pressed = DateTime.UtcNow;
        if (ToastMini.IsRunning)
        {
            _ = OwnRecorder.Link?.SendAsync("retry");
        }
        else
        {
            ToastMini.Start();
        }

        ShowStatus();
    }

    private async void Clip_Click(object sender, RoutedEventArgs e)
    {
        ClipButton.IsEnabled = false;
        if (OwnRecorder.Link is { } link)
        {
            await link.AskAsync("clip");
        }
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (OwnRecorder.Link is { } link)
        {
            await link.AskAsync("pause", new JsonObject { ["on"] = OwnRecorder.Status().State != "paused" });
            await Task.Delay(150);
            ShowStatus();
        }
    }

    private static string Time(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    /// <summary>„2 Minuten“, „90 Sekunden“.</summary>
    internal static string Words(int seconds) => seconds == 60 ? L.T("60 Sekunden") : seconds % 60 == 0 ? L.F($"{seconds / 60} Minuten") : L.F($"{seconds} Sekunden");

    // ---------- Ein und aus ----------

    /// <summary>Aufnahme einschalten, zum Beispiel aus der leeren Bibliothek.</summary>
    public void Start() => _ = SwitchAsync(true);

    private void On_Click(object sender, RoutedEventArgs e) => _ = SwitchAsync(OnSwitch.IsChecked == true);

    private async Task SwitchAsync(bool on)
    {
        if (_busy || on == OwnRecorder.IsOn && (!on || OwnRecorder.Config is not null))
        {
            return;
        }

        _busy = true;
        try
        {
            if (on && OwnRecorder.Config is null)
            {
                RunSetup(); // Der Assistent schaltet am Ende selbst ein
            }
            else if (on)
            {
                _pressed = DateTime.UtcNow;
                OwnRecorder.TurnOn(null, null);
            }
            else if (await Dialogs.ConfirmAsync(L.T("Aufnahme ausschalten?"),
                L.T("Dann gibt es keine neuen Clips mehr, auch nicht mit der Clip-Taste. Deine Einstellungen bleiben gespeichert."), L.T("Ausschalten")))
            {
                OwnRecorder.TurnOff();
            }

            ModeChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Aufnahme umschalten", ex);
            await Dialogs.ErrorAsync(L.T("Umschalten hat nicht geklappt: ") + ex.Message);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private void Setup_Click(object sender, RoutedEventArgs e)
    {
        RunSetup();
        Refresh();
    }

    private void RunSetup()
    {
        OwnRecorder.Flush();
        var window = new RecordingSetupWindow { Owner = Window.GetWindow(this) };
        window.ShowDialog();
        if (window.Applied)
        {
            (_source, _filter) = (null, null);
            _pressed = DateTime.UtcNow;
            _ = ShowFormsAsync();
        }
    }

    /// <summary>Clip-Ton wie in OBS: Gab es dort keinen, gibt es hier auch keinen. Fehlt nur die Datei, kommt Clippys Ton.</summary>
    private static string Sound(ObsImportResult import) => import.ClipSound is not { } sound ? ""
        : File.Exists(sound) ? sound : ObsScripts.ClipSound(ObsScripts.DefaultTarget);

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var window = new RecordingImportWindow { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() != true || window.Import is not { } import)
        {
            return;
        }

        OwnRecorder.Use(import.Config.KeepFrom(Config));
        ToastMini.Change(c => (c.ClipSound, c.ClipSoundVolume) = (Sound(import), import.ClipSoundVolume));
        _source = null;
        _filter = null;
        Refresh();
        _ = ShowFormsAsync();
    }

    // ---------- Reiter ----------

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (StartTab is null || sender is not RadioButton { Uid: { Length: > 0 } tab })
        {
            return; // noch beim Laden
        }

        _tab = tab;
        foreach (var panel in new FrameworkElement[] { SoundTab, PictureTab, ClipTab, GamesTab, StartTab })
        {
            var show = panel.Name == tab;
            if (show && panel.Visibility != Visibility.Visible)
            {
                Views.Motion.FadeIn(panel, 10, 220, 0);
            }

            panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        _levelsOn = tab == "SoundTab";
        _ = OwnRecorder.Link?.ShowLevelsAsync(_levelsOn);
        _ = ShowFormsAsync();
    }

    /// <summary>Einstellseiten aus OBS für alles, was gerade zu sehen ist.</summary>
    private async Task ShowFormsAsync()
    {
        if (OwnRecorder.Config is null || _catalog is null)
        {
            return;
        }

        switch (_tab)
        {
            case "SoundTab":
                await ShowSourceFormsAsync();
                break;
            case "PictureTab" when EncoderExpander.IsExpanded:
                await ShowEncoderFormAsync();
                break;
            case "GamesTab" when GameExpander.IsExpanded:
                await GameForm.ShowAsync("input", "game_capture", Config.Video.GameSettings);
                await MonitorForm.ShowAsync("input", "monitor_capture", Config.Video.MonitorSettings);
                break;
        }
    }

    private void PrepareForms()
    {
        foreach (var form in new[] { FilterForm, SourceForm, MoreForm, EncoderForm, GameForm, MonitorForm })
        {
            form.Changed += OwnRecorder.Save;
        }

        EncoderForm.Changed += ShowQuality;
        GameForm.Hidden.UnionWith(["capture_mode", "window", "priority", "capture_audio"]);
        MonitorForm.Hidden.UnionWith(["monitor_id", "monitor", "capture_audio"]);
        FilterForm.EmptyText = L.T("Dieser Filter hat nichts zum Einstellen.");
        SourceForm.EmptyText = "";
        MoreForm.EmptyText = "";

        // Braucht kaum jemand, steht deshalb unter „Mehr“
        SourceForm.Hidden.UnionWith(["use_device_timing", "priority"]);
        MoreForm.Only.UnionWith(SourceForm.Hidden);
    }

    private void Encoder_Expanded(object sender, RoutedEventArgs e) => _ = ShowFormsAsync();

    private void Game_Expanded(object sender, RoutedEventArgs e) => _ = ShowFormsAsync();

    private void License_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(OwnRecorder.ExePath)!, "LIESMICH.txt")) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Lizenz öffnen", ex);
        }
    }
}

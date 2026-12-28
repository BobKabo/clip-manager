using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ClipManager.Core;
using ClipManager.Core.Obs;
using ClipManager.Core.Recording;
using ClipManager.ObsSetup;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClipManager.Recording;

/// <summary>
/// Einrichtungs-Assistent für die Aufnahme: Bild, Ton mit eigenen Spuren, Clip-Taste und Ordner, am Ende ein Test-Clip. Was die Wahl
/// für die Einstellungen heißt, steht in <see cref="RecordingSetup"/>. Wer schon eingerichtet hat, findet seine Werte vorausgewählt.
/// </summary>
public partial class RecordingSetupWindow : FluentWindow
{
    private const int LastStep = 3;
    private static readonly Brush Green = Frozen(0x43, 0xD9, 0xA3), Yellow = Frozen(0xFF, 0xC2, 0x4A), Red = Frozen(0xFF, 0x5C, 0x6C);

    private sealed record Choice<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }

    private RecordingConfig? _before = OwnRecorder.Config?.Copy();
    private readonly IReadOnlyList<MonitorChoice> _monitors = ObsInstall.Monitors();
    private readonly IReadOnlyList<ObsApp> _mediaApps = [ObsSetupPlan.Spotify, .. ObsInstall.InstalledBrowsers()];
    private readonly DispatcherTimer _micTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly DispatcherTimer _stateTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly bool _filled;
    private string _picture;
    private ObsQuality? _quality;
    private string _folder;
    private string _clipSound;
    private int _step;
    private bool _applying;
    private bool _warned;

    // Mikro-Test
    private MicTest? _mic;
    private DateTime _micSince;
    private double _micBest;

    public RecordingSetupWindow()
    {
        InitializeComponent();
        Steps.Height = Math.Clamp(SystemParameters.WorkArea.Height - 220, 300, 560);

        // Größere Bilder als 1080p kosten viel Platz und bringen in Discord nichts, deshalb nur auf Wunsch
        var start = _before is null ? new RecordingSetup { OutputHeight = Monitor("").Height > 1080 ? 1080 : 0, Discord = ObsInstall.HasDiscord() }
            : RecordingSetup.From(_before, Monitor(_before.Video.MonitorId).Height, _mediaApps);
        (_picture, _quality) = (start.Picture, start.Quality);

        AddPictures();
        AddQualities();
        var monitors = _monitors.Select(m => new Choice<string>(m.Id, m.Name)).Prepend(new Choice<string>("", L.T("Immer der Hauptmonitor"))).ToList();
        if (monitors.All(m => m.Value != start.MonitorId))
        {
            monitors.Add(new Choice<string>(start.MonitorId, L.T("Bisheriger (gerade nicht angeschlossen)")));
        }

        Fill(MonitorCombo, monitors, start.MonitorId);
        MonitorRow.Visibility = monitors.Count > 2 ? Visibility.Visible : Visibility.Collapsed;
        FillSizes(start.OutputHeight);
        Fill(FpsCombo, new[] { (60, 1), (30, 1), start.Fps }.Distinct().Select(f => new Choice<(int, int)>(f, ((double)f.Item1 / f.Item2).ToString("0.##", L.Culture))), start.Fps);

        var microphones = ObsInstall.Microphones().Select(m => new Choice<string?>(m.Id, m.Name)).ToList();
        var microphone = _before is null && microphones.Count <= 2 ? null : start.Microphone;
        if (microphones.All(m => m.Value != microphone))
        {
            microphones.Add(new Choice<string?>(microphone, L.T("Bisheriges (gerade nicht angeschlossen)")));
        }

        Fill(MicCombo, microphones, microphone);
        DiscordSwitch.IsChecked = start.Discord;
        DiscordText.Text = ObsInstall.HasDiscord() ? L.T("Was die anderen sagen, auf einer eigenen Spur.") : L.T("Auf diesem PC nicht gefunden. Du kannst es trotzdem einschalten.");
        MediaSwitch.IsChecked = start.Media;
        MediaText.Text = L.T("Zusammen auf einer Spur: ") + string.Join(", ", _before is not null && start.Media
            ? RecordingSetup.MediaSources(_before, _mediaApps).Select(s => s.Name) : _mediaApps.Select(a => a.Name));

        HotkeyBox.Hotkey = start.Hotkey;
        HotkeyBox.IsTaken = key => key.IsSame(_before?.Hotkeys.Pause);
        Fill(LengthCombo, new[] { 15, 30, 60, 90, 120, 180, 300, start.Seconds }.Distinct().Order().Select(s => new Choice<int>(s, RecordingPage.Words(s))), start.Seconds);
        _folder = start.Folder.Length > 0 ? start.Folder : App.Settings.ClipFolders.FirstOrDefault(Directory.Exists)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clips");
        FolderText.Text = _folder;
        var mini = ToastMini.Load();
        _clipSound = _before is null ? ObsScripts.ClipSound(ObsScripts.DefaultTarget) : mini.ClipSound;
        FillSounds();
        ToastSwitch.IsChecked = mini.Enabled;
        WarnSwitch.IsChecked = _warned = _before is null || mini.WarnEnabled;

        _filled = true;
        _micTimer.Tick += (_, _) => ShowMic();
        _stateTimer.Tick += (_, _) => ShowState();
        ShowStep(0);
    }

    /// <summary>Eingerichtet, Clippy nimmt jetzt selbst auf.</summary>
    public bool Applied { get; private set; }

    // ---------- Auswahl ----------

    private void AddPictures()
    {
        void Add(string source, string name, string hint, string extra) => ChoiceTile.Add(PictureTiles, "EinrichtenBild", name, hint, extra, _picture == source, () => _picture = source);
        Add(RecordingPicture.Game, L.T("Nur das Spiel"), L.T("Dein Desktop landet nie im Clip"), L.T("Empfohlen"));
        Add(RecordingPicture.GameOrMonitor, L.T("Spiel, sonst Desktop"), L.T("Ohne Spiel wird der Desktop aufgenommen"), "");
        Add(RecordingPicture.Monitor, L.T("Ganzer Desktop"), L.T("Nimmt immer alles auf, was auf dem Monitor ist"), "");
    }

    private void AddQualities()
    {
        if (_quality is null && _before is not null)
        {
            ChoiceTile.Add(QualityTiles, "EinrichtenQualität", L.T("Wie bisher"), L.T("Deine eigenen Werte bleiben"), RecordingPresets.Describe(_before.Encoder), true, () => _quality = null);
        }

        foreach (var preset in ObsSetupPlan.Presets)
        {
            ChoiceTile.Add(QualityTiles, "EinrichtenQualität", preset.Label, preset.Description, L.F($"etwa {preset.MegabytesPerMinute} MB pro Minute"), _quality == preset.Quality,
                () => _quality = preset.Quality);
        }
    }

    private static void Fill<T>(ComboBox combo, IEnumerable<Choice<T>> choices, T selected)
    {
        var list = choices.ToList();
        combo.ItemsSource = list;
        combo.SelectedItem = list.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, selected)) ?? list.FirstOrDefault();
    }

    private static T? Chosen<T>(ComboBox combo) => combo.SelectedItem is Choice<T> choice ? choice.Value : default;

    private (int Width, int Height) Monitor(string id)
    {
        var monitor = _monitors.FirstOrDefault(m => m.Id == id) ?? _monitors.FirstOrDefault(m => m.Primary);
        return monitor is null ? (1920, 1080) : (monitor.Width, monitor.Height);
    }

    private void FillSizes(int selected)
    {
        var (width, height) = Monitor(Chosen<string>(MonitorCombo) ?? "");
        Fill(SizeCombo, ObsSetupPlan.OutputHeights(height).Append(selected < height ? selected : 0).Distinct().OrderByDescending(h => h == 0 ? int.MaxValue : h).Select(h =>
        {
            var size = ObsSetupPlan.OutputSize(width, height, h);
            return new Choice<int>(h, h == 0 ? L.F($"Wie der Monitor ({width}×{height})") : $"{size.Width}×{size.Height}");
        }), selected);
    }

    private void Monitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filled)
        {
            FillSizes(Chosen<int>(SizeCombo));
        }
    }

    private RecordingSetup Setup() => new()
    {
        Picture = _picture,
        Quality = _quality,
        MonitorId = Chosen<string>(MonitorCombo) ?? "",
        OutputHeight = Chosen<int>(SizeCombo),
        Fps = Chosen<(int, int)>(FpsCombo),
        Microphone = Chosen<string?>(MicCombo),
        Discord = DiscordSwitch.IsChecked == true,
        Media = MediaSwitch.IsChecked == true,
        Seconds = Chosen<int>(LengthCombo),
        Folder = _folder,
        Hotkey = HotkeyBox.Hotkey,
    };

    private RecordingConfig Build(Action<int, int>? trackRemoved = null)
    {
        var setup = Setup();
        return setup.Apply(_before, Monitor(setup.MonitorId), _mediaApps, trackRemoved);
    }

    private void Sound_Changed(object sender, RoutedEventArgs e) => ShowTracks();

    private void ShowTracks()
    {
        TrackPanel.Children.Clear();
        foreach (var (index, track) in Build().Audio.Tracks.Index())
        {
            TrackPanel.Children.Add(TrackChip.Create(index, track.Name));
        }
    }

    private void Length_Changed(object sender, SelectionChangedEventArgs e) => ShowLength();

    private void ShowLength()
    {
        var seconds = Chosen<int>(LengthCombo);
        LengthText.Text = L.T("So viel vor dem Drücken landet im Clip.")
            + (_quality is { } quality ? L.F($" Ein Clip hat dann etwa {Math.Max(1, ObsSetupPlan.PresetFor(quality).MegabytesPerMinute * seconds / 60)} MB.") : "");
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Wohin sollen die Clips?"), InitialDirectory = Directory.Exists(_folder) ? _folder : "" };
        if (dialog.ShowDialog(this) == true)
        {
            _folder = dialog.FolderName;
            FolderText.Text = _folder;
        }
    }

    // ---------- Clip-Ton ----------

    private bool _fillingSounds;

    private void FillSounds()
    {
        _fillingSounds = true;
        var sounds = ClipSounds.List(_clipSound.Length > 0 ? _clipSound : null);
        sounds.Insert(sounds.Count - 1, new ClipSoundChoice("", L.T("Kein Ton")));
        SoundCombo.ItemsSource = sounds;
        SoundCombo.SelectedItem = sounds.FirstOrDefault(s => _clipSound.Length == 0 ? s.Path == "" : ClipSounds.SamePath(s.Path, _clipSound));
        _fillingSounds = false;
    }

    private void ClipSound_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingSounds || SoundCombo.SelectedItem is not ClipSoundChoice choice)
        {
            return;
        }

        if (choice.Path is null)
        {
            var dialog = new OpenFileDialog { Title = L.T("Clip-Ton auswählen"), Filter = L.T("WAV-Dateien (*.wav)|*.wav") };
            if (dialog.ShowDialog(this) == true)
            {
                _clipSound = dialog.FileName;
            }

            // Nicht mitten im Auswählen die Liste tauschen
            Dispatcher.BeginInvoke(FillSounds);
            return;
        }

        _clipSound = choice.Path;
        ClipSounds.Play(_clipSound);
    }

    private void PlaySound_Click(object sender, RoutedEventArgs e) => ClipSounds.Play(_clipSound);

    // ---------- Mikro ----------

    private void Mic_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filled)
        {
            ShowTracks();
            ListenToMic();
        }
    }

    /// <summary>Nur solange man den Schritt sieht.</summary>
    private void ListenToMic()
    {
        _micTimer.Stop();
        _mic?.Dispose();
        _mic = null;
        MicLevel.Clear();
        var id = Chosen<string?>(MicCombo);
        MicPanel.Visibility = id is null ? Visibility.Collapsed : Visibility.Visible;
        if (_step != 1 || id is null)
        {
            return;
        }

        try
        {
            _mic = new MicTest(id);
            (_micSince, _micBest) = (DateTime.UtcNow, -100);
            _micTimer.Start();
            ShowMic();
        }
        catch (Exception ex)
        {
            Log.Error("Mikro testen", ex);
            MicText.Text = ex is UnauthorizedAccessException || ex.HResult == unchecked((int)0x80070005)
                ? L.T("Windows lässt Clippy nicht ans Mikro. Erlaub es in den Windows-Einstellungen unter Datenschutz und Sicherheit → Mikrofon → Desktop-Apps.")
                : L.T("Dieses Mikro antwortet gerade nicht. Ist es angeschlossen? Sonst nimm ein anderes.");
        }
    }

    private void ShowMic()
    {
        if (_mic is null)
        {
            return;
        }

        var peak = _mic.TakePeak();
        MicLevel.Show(peak);
        _micBest = Math.Max(_micBest, peak);
        MicText.Text = _micBest > -40 ? L.T("Passt, Clippy hört dich.")
            : DateTime.UtcNow - _micSince < TimeSpan.FromSeconds(6) ? L.T("Sag mal was, dann muss sich der Balken bewegen.")
            : _micBest <= -90 ? L.T("Hier kommt gar nichts an. Ist das Mikro stumm geschaltet oder das falsche ausgewählt?")
            : L.T("Noch sehr leise. Red mal normal, sonst nimm oben ein anderes Mikro.");
    }

    // ---------- Schritte ----------

    private void ShowStep(int step)
    {
        _step = step;
        FrameworkElement[] panels = [Step0, Step1, Step2, Step3];
        foreach (var (index, chip) in new[] { Chip0, Chip1, Chip2, Chip3 }.Index())
        {
            panels[index].Visibility = index == step ? Visibility.Visible : Visibility.Collapsed;
            chip.SetResourceReference(Border.BorderBrushProperty, index == step ? "SiteSignalBrush" : "SiteSideBrush");
            var text = (TextBlock)chip.Child;
            text.Opacity = index <= step ? 1 : 0.6;
            text.FontWeight = index == step ? FontWeights.Bold : FontWeights.Normal;
        }

        Steps.ScrollToTop();
        ClipSounds.Stop();
        ListenToMic();
        if (step == 1)
        {
            ShowTracks();
        }
        else if (step == 2)
        {
            ShowLength();
        }
        else if (step == LastStep)
        {
            ShowSummary();
        }

        ShowButtons();
    }

    private void ShowButtons()
    {
        BackButton.Visibility = _step > 0 && !Applied ? Visibility.Visible : Visibility.Hidden;
        CancelButton.Visibility = Applied ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Content = Applied ? L.T("Fertig") : _step < LastStep ? L.T("Weiter") : OwnRecorder.IsOn ? L.T("Übernehmen") : L.T("Aufnahme einschalten");
    }

    private void ShowSummary()
    {
        DoneTitle.Text = L.T("Alles richtig so?");
        DoneHint.Text = OwnRecorder.IsOn ? L.T("Filter und Lautstärken aus dem Mixer bleiben, wie sie sind.")
            : L.T("Danach nimmt Clippy im Hintergrund auf und startet auch mit Windows. Du erkennst es am kleinen Symbol neben der Uhr. Es geht nichts ins Internet.");
        SummaryGrid.Children.Clear();
        SummaryGrid.RowDefinitions.Clear();
        var config = Build();
        var (video, seconds) = (config.Video, config.Clip.Seconds);
        var (width, height) = video.OutputWidth > 0 ? (video.OutputWidth, video.OutputHeight) : video.BaseWidth > 0 ? (video.BaseWidth, video.BaseHeight) : Monitor(video.MonitorId);
        Row(L.T("Aufnahme"), video.Source switch
        {
            RecordingPicture.Game => L.T("nur das Spiel"),
            RecordingPicture.Monitor => L.T("der ganze Desktop"),
            _ => L.T("das Spiel, sonst der Desktop"),
        });
        Row(L.T("Bild"), L.F($"{width}×{height}, {video.Fps.ToString("0.##", L.Culture)} Bilder pro Sekunde"));
        Row(L.T("Qualität"), _quality is { } quality ? ObsSetupPlan.PresetFor(quality).Label : L.T("wie bisher"));
        Row(L.T("Tonspuren"), string.Join(", ", config.Audio.Tracks.Select((t, i) => $"{i + 1} {t.Name}")));
        Row(L.T("Clip-Taste"), config.Hotkeys.Clip is { Key.Length: > 0 } key ? L.F($"{key.Text}, speichert die letzten {RecordingPage.Words(seconds)}") : L.T("keine, Clips gehen nur über das Symbol neben der Uhr"));
        Row(L.T("Clip-Ordner"), config.Clip.Folder);
    }

    private void Row(string label, string value)
    {
        var row = SummaryGrid.RowDefinitions.Count;
        SummaryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var (column, text, brush) in new[] { (0, label, "SiteMutedBrush"), (1, value, "SiteBoneBrush") })
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 12, 4) };
            block.SetResourceReference(TextBlock.ForegroundProperty, brush);
            Grid.SetRow(block, row);
            Grid.SetColumn(block, column);
            SummaryGrid.Children.Add(block);
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        ShowStep(_step - 1);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (Applied)
        {
            Close();
        }
        else if (_step < LastStep)
        {
            ShowStep(_step + 1);
        }
        else
        {
            Apply();
        }
    }

    private void Apply()
    {
        NextButton.IsEnabled = BackButton.IsEnabled = CancelButton.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        _applying = true;
        try
        {
            Directory.CreateDirectory(_folder);

            // Fällt eine Spur weg, rutschen im Editor auch Farbe und an/aus mit auf. Bei einem zweiten Versuch ist das schon passiert
            OwnRecorder.Use(Build(App.Settings.RemoveTrack));
            var fresh = _before is null;
            _before = OwnRecorder.Config!.Copy();
            var toast = ToastSwitch.IsChecked == true;
            if (OwnRecorder.IsOn)
            {
                ToastMini.Change(c => (c.Enabled, c.ClipSound) = (toast, _clipSound));
            }
            else
            {
                // Einblendung und Aufnahme zusammen ändern: Ginge erst die Einblendung aus, würde sich das Mini-Programm beenden
                OwnRecorder.TurnOn(_clipSound, null, toast);
            }

            var warn = WarnSwitch.IsChecked == true;
            if (fresh || warn != _warned)
            {
                // Wer schon eingerichtet war und hier nichts ändert, behält seine eigene Wahl beim Mikro
                ToastMini.Change(c => (c.WarnEnabled, c.MicEnabled) = (warn, warn));
                _warned = warn;
            }

            Applied = true;
            StartTest();
        }
        catch (Exception ex)
        {
            Log.Error("Aufnahme einrichten", ex);
            ErrorText.Text = L.T("Das hat nicht geklappt: ") + ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            _applying = false;
            NextButton.IsEnabled = BackButton.IsEnabled = CancelButton.IsEnabled = true;
            ShowButtons();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_applying)
        {
            // Mittendrin zumachen ginge schief: Die Aufnahme ginge trotzdem an, und die Seite dahinter wüsste nichts davon
            e.Cancel = true;
        }
        else if (_testing is not null)
        {
            // Läuft der Test-Clip noch, erst alles zurückstellen
            e.Cancel = true;
            _closeAfterTest = true;
            _testing.Cancel();
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _micTimer.Stop();
        _stateTimer.Stop();
        _mic?.Dispose();
        ClipSounds.Stop();
        if (_link is not null && OwnRecorder.Link == _link)
        {
            OwnRecorder.Link = null;
            _ = _link.DisposeAsync().AsTask();
        }

        base.OnClosed(e);
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

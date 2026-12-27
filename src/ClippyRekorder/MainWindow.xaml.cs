using System.ComponentModel;
using System.Diagnostics;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClippyRekorder;

/// <summary>Das einzige Fenster: links der Stand, rechts die Einstellungen (gelten sofort).</summary>
internal sealed partial class MainWindow : Window
{
    /// <summary>Schmaler als das (hohe Skalierung, kleines Fenster) rutschen die Einstellungen unter den Stand.</summary>
    private const double TwoColumnWidth = 860;

    /// <summary>So lange braucht OBS höchstens für das erste Bild. Danach stimmt etwas nicht.</summary>
    private static readonly TimeSpan PictureTimeout = TimeSpan.FromSeconds(20);

    private readonly Recorder _recorder = new();
    private readonly Tray _tray;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    // Sammelt schnelle Änderungen, damit nicht jeder Klick einzeln den Puffer neu startet
    private readonly DispatcherTimer _applyTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Stopwatch _buffered = new();

    private static readonly TimeSpan MicReport = TimeSpan.FromSeconds(10);
    private readonly Stopwatch _recording = new();
    private int _micReported; // Sekunden Stille bei der letzten Meldung, 0 = nichts gemeldet

    private RecorderSettings _settings = RecorderSettings.Load();
    private readonly Stopwatch _stopped = Stopwatch.StartNew();
    private int _failures;
    private int _ticks;
    private bool _started;
    private bool _saving;
    private bool _justSaved;
    private bool _closeAfterSave;
    private bool _quit;
    private bool _saidHidden;
    private string? _announced;
    private string? _error;
    private string? _lastClip;

    private Action? _showApps;

    // Clip-Taste einstellen: Übernommen wird erst beim Loslassen, sonst löst die neue Taste sofort einen Clip aus
    private bool _capturing;
    private string? _pressedKey;

    public MainWindow()
    {
        InitializeComponent();
        Texts.Translate(this);
        _tray = new Tray(BringToFront, OnHotkey, Quit);
        MaxHeight = SystemParameters.WorkArea.Height;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);

        AddChoices(PictureChoice, Texts.T("Bild"), s => s.Picture, (s, v) => s with { Picture = v },
            (Texts.T("Nur das Spiel"), PictureSource.Game), (Texts.T("Ganzer Bildschirm"), PictureSource.Monitor));
        AddChoices(LengthChoice, Texts.T("Clip-Länge"), s => s.ClipSeconds, (s, v) => s with { ClipSeconds = v },
            ("30 s", 30), ("1 min", 60), ("2 min", 120), ("5 min", 300));
        AddChoices(QualityChoice, Texts.T("Qualität"), s => s.Bitrate, (s, v) => s with { Bitrate = v },
            (Texts.T("Spart Platz"), 6000), (Texts.T("Mittel"), 10000), (Texts.T("Hoch"), 20000));
        MicrophoneBox.IsChecked = _settings.Microphone;
        AddAppChoice(Texts.T("Musik"), s => s.MusicApp, (s, exe) => s with { MusicApp = exe });
        AddAppChoice("Browser", s => s.BrowserApp, (s, exe) => s with { BrowserApp = exe });
        AddAppChoice("Discord", s => s.VoiceApp, (s, exe) => s with { VoiceApp = exe });
        ShowSettings();
        ShowState();

        _timer.Tick += (_, _) => OnTick();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _applyTimer.Tick += (_, _) => ApplySettings();
        _recorder.GameEnded += () => _announced = null;
        _recorder.BufferEmptied += _buffered.Restart;
        _recorder.HotkeyPressed += () => Dispatcher.BeginInvoke(OnHotkey);
        SizeChanged += (_, _) => ArrangeColumns();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;

        // Ohne Grafikkarte zeichnen: Das Fenster steht fast immer still, und die Grafikkarte gehört dem Spiel
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;

        // Titelleiste dunkel (Windows 10) und in Fensterfarbe (Windows 11), ältere Versionen ignorieren das
        var dark = 1;
        _ = DwmSetWindowAttribute(source.Handle, 20, ref dark, sizeof(int));
        var back = ((SolidColorBrush)Background).Color;
        var caption = back.R | back.G << 8 | back.B << 16;
        _ = DwmSetWindowAttribute(source.Handle, 35, ref caption, sizeof(int));
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);

        // „Startet …“ ist schon zu sehen, OBS lädt auf diesem Thread
        if (!_started)
        {
            StartRecorder();
        }

        // Ab jetzt bestimmt der Nutzer die Größe. Etwas Luft, falls noch eine Warnung dazukommt
        UpdateLayout();
        SizeToContent = SizeToContent.Manual;
        Height = Math.Min(ActualHeight + 24, MaxHeight);
        MaxHeight = double.PositiveInfinity;
    }

    /// <summary>Aufnehmen, ohne das Fenster zu zeigen (Start mit Windows oder mit Clippy).</summary>
    public void StartHidden()
    {
        StartRecorder();
        if (_error is not null)
        {
            _tray.Say(_error, warning: true);
        }
    }

    public void BringToFront()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    /// <summary>Wirklich beenden. Das ✕ am Fenster lässt die Aufnahme neben der Uhr weiterlaufen.</summary>
    public void Quit()
    {
        _quit = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_quit)
        {
            e.Cancel = true;
            Hide();
            if (!_saidHidden)
            {
                _saidHidden = true;
                _tray.Say(Texts.T("Nimmt im Hintergrund weiter auf. Beenden kannst du es über das Symbol neben der Uhr."));
            }
        }
        else if (_saving)
        {
            // Sonst ist der Clip weg, der gerade geschrieben wird
            e.Cancel = true;
            _closeAfterSave = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Stop();
        _applyTimer.Stop();
        _tray.Dispose();
        _recorder.Dispose();
        Clippy.WriteStatus("closed", "", _settings.ClipFolder, "off");
        Application.Current.Shutdown();
    }

    private void StartRecorder()
    {
        try
        {
            _recorder.Start(Program.PrimaryMonitorPixels());
            _started = true;
        }
        catch (Exception ex)
        {
            Fail(ex);
            ShowState();
            return;
        }

        ApplySettings();
        _timer.Start();
    }

    private void Change(RecorderSettings settings)
    {
        if (settings == _settings)
        {
            return;
        }

        _settings = settings;
        ShowSettings();
        try
        {
            settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Einstellungen nicht gespeichert: {ex}");
        }

        RestartBuffer();
    }

    /// <summary>Startet den Puffer gleich neu, „Startet neu …“ ist vorher noch zu sehen.</summary>
    private void RestartBuffer()
    {
        if (_started)
        {
            _applyTimer.Stop();
            _applyTimer.Start();
            ShowState();
        }
    }

    /// <summary>Bricht die Aufnahme ab (z. B. neuer Grafiktreiber), startet sie von selbst neu. Klappt das nicht, nach drei Mal Schluss.</summary>
    private void OnTick()
    {
        if (_recorder.IsRunning && _buffered.Elapsed > TimeSpan.FromSeconds(60))
        {
            _failures = 0; // Läuft stabil
        }

        if (!_recorder.IsRunning && !_applyTimer.IsEnabled && !_saving && _failures < 3 && _stopped.Elapsed > TimeSpan.FromSeconds(5))
        {
            Log.Write("Die Aufnahme steht, Neustart");
            SystemSounds.Hand.Play();
            _failures++;
            _stopped.Restart();
            RestartBuffer();
            return;
        }

        if (_recorder.IsRunning && !_applyTimer.IsEnabled)
        {
            _recorder.LookForGame();
        }

        CheckMic();
        if (++_ticks % 5 == 0 && IsActive)
        {
            CheckForObs();
        }

        ShowState();
    }

    /// <summary>Pro Spiel kommt nur ein OBS an das Bild: Läuft das normale daneben, geht hier vielleicht nichts.</summary>
    private void CheckForObs()
    {
        var others = Process.GetProcessesByName("obs64");
        using var test = Mutex.TryOpenExisting(@"Local\ClippyTestrekorder", out var old) ? old : null;
        SetText(ObsWarning, test is not null ? Texts.T("Der alte Testrekorder läuft auch noch. Mach ihn zu, sonst speichern beide denselben Clip.")
            : others.Length > 0 ? Texts.T("OBS läuft auch gerade. Mach es zu, sonst bekommt Clippy vielleicht kein Spielbild.") : "");
        foreach (var other in others)
        {
            other.Dispose();
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            // Direkt nach dem Aufwachen fehlen Grafikkarte und Tongeräte oft noch
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(8));
                _failures = 0;
                RestartBuffer();
            });
        }
    }

    private void OnNotAGame(object sender, RoutedEventArgs e)
    {
        if (_recorder.FoundExecutable is { } exe)
        {
            Change(_settings with { NotGames = [.. _settings.NotGames, exe] });
        }
    }

    private void OnResetNotGames(object sender, RoutedEventArgs e) => Change(_settings with { NotGames = [] });

    private void ApplySettings()
    {
        if (_saving)
        {
            return; // Der nächste Tick versucht es wieder
        }

        _applyTimer.Stop();
        _error = null;
        try
        {
            _recorder.Apply(_settings, Program.PrimaryMonitorPixels());
        }
        catch (Exception ex)
        {
            Fail(ex);
        }

        CheckForObs();
        _buffered.Restart();
        ShowState();
    }

    private void OnHotkey()
    {
        // Beim Einstellen drückt man vielleicht die alte Taste
        if (_capturing)
        {
            return;
        }

        if (_recorder.IsRunning && !_applyTimer.IsEnabled)
        {
            _ = SaveClipAsync();
        }
        else
        {
            // Im Spiel sieht man das Fenster nicht: Ohne Ton glaubt man, der Clip wäre da
            SystemSounds.Hand.Play();
        }
    }

    private void OnClip(object sender, RoutedEventArgs e)
    {
        if (_recorder.IsRunning)
        {
            _ = SaveClipAsync();
        }
        else
        {
            RestartBuffer();
        }
    }

    private async Task SaveClipAsync()
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        ShowState();
        var black = _settings.Picture == PictureSource.Game && _recorder.RecentGame is null;
        var tracks = _recorder.Tracks.Count;
        try
        {
            if (await _recorder.SaveClipAsync() is { } path)
            {
                ShowClip(path, tracks, black);
                Clippy.Notify("clip", _recorder.RecentGame, _recorder.FoundTitle, path);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Clip nicht gespeichert: {ex}");
            SystemSounds.Hand.Play();
            LastTitle.Text = Texts.T("Clip nicht gespeichert");
            LastTitle.Foreground = Paint("Bad");
            LastDetail.Text = Explain(ex);
            LastWarning.Visibility = Visibility.Collapsed;
            LastClip.IsEnabled = false;
        }

        _saving = false;
        if (_closeAfterSave)
        {
            Close();
            return;
        }

        ShowState();
        await Task.Delay(TimeSpan.FromSeconds(2));
        _justSaved = false;
        ShowState();
    }

    private void ShowClip(string path, int tracks, bool black)
    {
        _lastClip = path;
        _justSaved = true;
        (black ? SystemSounds.Exclamation : SystemSounds.Asterisk).Play();
        LastTitle.Text = Path.GetFileName(path);
        LastTitle.Foreground = Paint("Text");
        LastDetail.Text = Texts.F($"{new FileInfo(path).Length / 1024.0 / 1024:0.0} MB · {tracks} Tonspuren · Klick zeigt die Datei");
        LastWarning.Visibility = black ? Visibility.Visible : Visibility.Collapsed;
        LastClip.IsEnabled = true;
        if (SystemParameters.ClientAreaAnimation)
        {
            Flash.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 0, TimeSpan.FromMilliseconds(700)) { FillBehavior = FillBehavior.Stop });
        }
    }

    private void Fail(Exception ex)
    {
        Log.Write($"Fehler: {ex}");
        _error = Explain(ex);
    }

    /// <summary>Eigene Meldungen sind schon verständlich, die von Windows und OBS stehen nur im Protokoll.</summary>
    private static string Explain(Exception ex) => ex is RecorderException ? ex.Message
        : ex is IOException or UnauthorizedAccessException ? Texts.T("Der Clip-Ordner ist gerade nicht erreichbar oder gesperrt. Wähle einen anderen.")
        : Texts.T("Da ist etwas schiefgegangen. Genaueres steht im Protokoll.");

    private void ShowState()
    {
        var running = _recorder.IsRunning;
        var starting = _applyTimer.IsEnabled || !_started && _error is null;
        var monitor = _settings.Picture == PictureSource.Monitor;
        var game = running ? _recorder.FoundGame : null;
        var picture = _recorder.CurrentGame is not null;

        var (headline, detail, color) =
            starting ? (_started ? Texts.T("Startet neu …") : Texts.T("Startet …"), Texts.T("Gleich geht es los."), "Text")
            : !running ? (Texts.T("Nimmt nicht auf"), _error ?? Texts.T("Die Aufnahme wurde unterbrochen. Mehr steht im Protokoll."), "Bad")
            : monitor ? (Texts.T("Nimmt Bildschirm auf"), Texts.T("Alles auf dem Hauptmonitor landet im Clip."), "Signal")
            : game is not null && picture ? (Texts.T("Nimmt auf:"), "", "Signal")
            : game is not null ? (Texts.T("Erkannt:"), _recorder.FoundFor < PictureTimeout ? Texts.T("Das Bild kommt gleich.")
                : Texts.T("Vom Spiel kommt kein Bild. Stell rechts auf „Ganzer Bildschirm“. Läuft es als Administrator, starte auch Clippy so."), "Text")
            : (Texts.T("Wartet auf Spiel"), Texts.T("Bereit. Starte dein Spiel, der Rest geht von selbst."), "Text");

        Headline.Text = headline.ToUpper();
        Headline.Foreground = Paint(color);
        SetText(Subject, starting ? "" : game ?? "");
        SetText(Detail, detail);
        SearchButton.Visibility = !starting && game is not null ? Visibility.Visible : Visibility.Collapsed;
        Finder.Stroke = Paint(color == "Text" ? "Edge" : color);
        Title = $"{headline.TrimEnd(':')}{(starting || game is null ? "" : $" {game}")} · {Texts.T("Clippy Aufnahme")}";
        Taskbar.ProgressState = starting || running ? TaskbarItemProgressState.None : TaskbarItemProgressState.Error;

        var seconds = running && !starting ? (int)Math.Min(_buffered.Elapsed.TotalSeconds, _settings.ClipSeconds) : 0;
        BufferBar.Value = (double)seconds / _settings.ClipSeconds;
        BufferText.Text = Texts.F($"{seconds} von {_settings.ClipSeconds} s bereit");

        // Läuft nichts, wird derselbe Knopf zum Neustart. Fehlt der OBS-Kern, hilft nur ein neuer Programmstart
        ClipButton.IsEnabled = _started && !starting;
        ClipButton.Content = _saving ? Texts.T("Speichert …")
            : _justSaved ? Texts.T("Gespeichert")
            : running || starting || !_started ? Texts.T("Clip speichern") : Texts.T("Nochmal versuchen");

        KeyInfo.Visibility = running || starting ? Visibility.Visible : Visibility.Collapsed;

        ShowTracks(running ? _recorder.Tracks : []);
        SetText(Encoder, running ? $"Video: {_recorder.EncoderName}" : "");

        _tray.Show($"{headline.TrimEnd(':')}{(starting || game is null ? "" : $": {game}")}", running && !starting);
        Clippy.WriteStatus(!running && !starting ? "failed" : picture || monitor && running ? "capturing" : "waiting", game ?? "", _settings.ClipFolder,
            _recorder.MicSilence is not { } silence ? "off" : silence < MicReport ? "ok" : "silent");
        AnnounceGame();
    }

    /// <summary>
    /// Meldet dem Mini-Programm alle 10 s, wie lange vom Mikro nichts kommt. Ab wann es warnt, steht in Clippys Einstellungen.
    /// Gezählt wird nur, während ein Spiel oder der Bildschirm aufgenommen wird.
    /// </summary>
    private void CheckMic()
    {
        var recording = _recorder.IsRunning && (_settings.Picture == PictureSource.Monitor || _recorder.CurrentGame is not null);
        if (!recording || _recorder.MicSilence is not { } silence)
        {
            _recording.Reset();
            EndMicWarning("micoff");
            return;
        }

        _recording.Start();
        if (silence < MicReport)
        {
            // Ohne Ton seit dem Start hat nur die Aufnahme neu angefangen, das Mikro ist nicht wieder da
            EndMicWarning(_recorder.MicHeard ? "micok" : "micoff");
            return;
        }

        var seconds = (int)Math.Min(silence.TotalSeconds, _recording.Elapsed.TotalSeconds);
        if (seconds >= _micReported + MicReport.TotalSeconds)
        {
            _micReported = seconds;
            Clippy.Notify("mic", _recorder.CurrentGame, _recorder.FoundTitle, seconds: seconds);
        }
    }

    private void EndMicWarning(string name)
    {
        if (_micReported > 0)
        {
            _micReported = 0;
            Clippy.Notify(name, _recorder.CurrentGame, _recorder.FoundTitle);
        }
    }

    /// <summary>„Recording: Valorant“ auf dem Monitor, einmal pro Spielstart.</summary>
    private void AnnounceGame()
    {
        if (_recorder.CurrentGame is { } game && game != _announced)
        {
            _announced = game;
            Clippy.Notify("start", game, _recorder.FoundTitle);
        }
    }

    private void ShowTracks(IReadOnlyList<string> tracks)
    {
        if (TrackList.Tag is IReadOnlyList<string> shown && shown.SequenceEqual(tracks))
        {
            return;
        }

        TrackList.Tag = tracks;
        TrackList.Children.Clear();
        for (var i = 0; i < tracks.Count; i++)
        {
            var text = new TextBlock { FontSize = 13, Margin = new Thickness(0, 0, 20, 8) };
            text.Inlines.Add(new System.Windows.Documents.Run($"{i + 1} ") { Foreground = Paint("Signal"), FontWeight = FontWeights.Bold });
            text.Inlines.Add(Texts.T(tracks[i]));
            TrackList.Children.Add(text);
        }

        if (tracks.Count == 0)
        {
            TrackList.Children.Add(new TextBlock { Text = "–", Foreground = Paint("Muted"), Margin = new Thickness(0, 0, 0, 8) });
        }
    }

    private void ShowSettings()
    {
        KeyCap.Text = ClipKey.Label(_settings.Hotkey);
        FolderText.Text = _settings.ClipFolder;
        var megabytes = _settings.Bitrate / 8.0 / 1000 * _settings.ClipSeconds;
        SizeText.Text = Texts.F($"Ein voller Clip hat ungefähr {megabytes:0} MB. So viel Arbeitsspeicher braucht der Rekorder auch.");
        _showApps?.Invoke();
        NotGames.Visibility = _settings.NotGames.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NotGamesText.Text = Texts.F($"Zählt nicht als Spiel: {string.Join(", ", _settings.NotGames)}");
        ShowKeyButton();
    }

    private void ArrangeColumns()
    {
        var wide = ActualWidth >= TwoColumnWidth;
        SideColumn.Width = wide ? new GridLength(432) : new GridLength(0);
        Main.Margin = new Thickness(0, 0, wide ? 28 : 0, 0);
        Grid.SetColumn(Side, wide ? 1 : 0);
        Grid.SetRow(Side, wide ? 0 : 1);
    }

    private void AddChoices<T>(Panel panel, string group, Func<RecorderSettings, T> get, Func<RecorderSettings, T, RecorderSettings> set,
        params (string Text, T Value)[] items)
    {
        foreach (var (text, value) in items)
        {
            var button = new RadioButton { Content = text, IsChecked = Equals(value, get(_settings)) };
            AutomationProperties.SetName(button, $"{group}: {text}");
            button.Click += (_, _) => Change(set(_settings, value));
            panel.Children.Add(button);
        }
    }

    /// <summary>Eine Zeile „Musik: [Brave ▾]“. Ein Programm geht nur auf eine Spur, sonst wäre es im Clip doppelt zu hören.</summary>
    private void AddAppChoice(string role, Func<RecorderSettings, string?> get, Func<RecorderSettings, string?, RecorderSettings> set)
    {
        var button = new Button { MinWidth = 190 };
        AutomationProperties.SetName(button, Texts.F($"Programm für {role}"));
        void Show() => button.Content = $"{(get(_settings) is { } exe ? Apps.Label(exe) : Texts.T("Aus"))} ▾";

        void Choose(string? exe)
        {
            var settings = _settings;
            if (exe is not null)
            {
                settings = settings with
                {
                    MusicApp = Without(settings.MusicApp, exe),
                    BrowserApp = Without(settings.BrowserApp, exe),
                    VoiceApp = Without(settings.VoiceApp, exe),
                };
            }

            Change(set(settings, exe));
        }

        button.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, Action choose)
            {
                var item = new MenuItem { Header = new TextBlock { Text = text } };
                item.Click += (_, _) => choose();
                menu.Items.Add(item);
            }

            Add(Texts.T("Aus"), () => Choose(null));
            foreach (var exe in Apps.Choices())
            {
                Add(Apps.Label(exe), () => Choose(exe));
            }

            Add(Texts.T("Anderes Programm …"), () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = Texts.F($"Programm für {role}"), Filter = Texts.T("Programme|*.exe") };
                if (dialog.ShowDialog(this) == true)
                {
                    Choose(Path.GetFileName(dialog.FileName));
                }
            });
            menu.IsOpen = true;
        };

        _showApps += Show;
        var row = new DockPanel { LastChildFill = false };
        row.Children.Add(new TextBlock { Text = role, FontSize = 13, Width = 84, Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(button);
        AppChoice.Children.Add(row);
    }

    private static string? Without(string? current, string exe) => string.Equals(current, exe, StringComparison.OrdinalIgnoreCase) ? null : current;

    private void OnTracksChanged(object sender, RoutedEventArgs e) => Change(_settings with
    {
        Microphone = MicrophoneBox.IsChecked == true,
    });

    private void OnCaptureKey(object sender, RoutedEventArgs e)
    {
        _capturing = !_capturing;
        _pressedKey = null;
        ShowKeyButton();
    }

    private void OnKeyButtonLostFocus(object sender, KeyboardFocusChangedEventArgs e) => EndCapture();

    private void EndCapture()
    {
        _capturing = false;
        ShowKeyButton();
    }

    private void ShowKeyButton(string? hint = null)
    {
        KeyButton.Content = _capturing ? Texts.T("Drück eine Taste …") : Texts.F($"{ClipKey.Label(_settings.Hotkey)} · Ändern");
        KeyButton.BorderBrush = Paint(_capturing ? "Signal" : "Edge");
        hint ??= _capturing ? Texts.T("Auch Maus 4 und 5 (Daumentasten), dafür die Maus über dem Fenster lassen. Esc bricht ab.")
            : ClipKey.IsWritingKey(_settings.Hotkey) ? Texts.T("Achtung: Diese Taste speichert auch beim Schreiben jedes Mal einen Clip.") : "";
        SetText(KeyHint, hint);
        KeyHint.Foreground = Paint(_capturing ? "Muted" : "Warn");
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!_capturing)
        {
            return;
        }

        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            EndCapture();
        }
        else if (!e.IsRepeat)
        {
            Press(ClipKey.From(e.Key == Key.System ? e.SystemKey : e.Key));
        }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        e.Handled = Release(ClipKey.From(e.Key == Key.System ? e.SystemKey : e.Key));
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (_capturing && ClipKey.From(e.ChangedButton) is { } name)
        {
            Press(name);
            e.Handled = true;
        }
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        e.Handled = Release(ClipKey.From(e.ChangedButton));
    }

    private void Press(string? name)
    {
        _pressedKey = name;
        if (name is null)
        {
            ShowKeyButton(Texts.T("Die Taste geht nicht. Nimm eine F-Taste, einen Buchstaben, eine Ziffer oder Maus 4/5."));
        }
    }

    private bool Release(string? name)
    {
        if (!_capturing || name is null || name != _pressedKey)
        {
            return false;
        }

        EndCapture();
        Change(_settings with { Hotkey = name });
        return true;
    }

    private void OnKeyList(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = KeyListButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var name in ClipKey.Common)
        {
            var item = new MenuItem { Header = ClipKey.Label(name) };
            item.Click += (_, _) => Change(_settings with { Hotkey = name });
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void OnChangeFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Texts.T("Wohin sollen die Clips?"), InitialDirectory = _settings.ClipFolder };
        if (dialog.ShowDialog(this) == true)
        {
            Change(_settings with { ClipFolder = dialog.FolderName });
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e) => Open(() =>
    {
        Directory.CreateDirectory(_settings.ClipFolder);
        return new ProcessStartInfo(_settings.ClipFolder) { UseShellExecute = true };
    });

    private void OnOpenLog(object sender, RoutedEventArgs e) => Open(() => new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });

    private void OnShowLastClip(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_lastClip))
        {
            Open(() => new ProcessStartInfo("explorer.exe", $"/select,\"{_lastClip}\""));
        }
        else
        {
            LastDetail.Text = Texts.T("Die Datei liegt nicht mehr im Clip-Ordner.");
        }
    }

    private void Open(Func<ProcessStartInfo> target)
    {
        try
        {
            Process.Start(target())?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Write($"Öffnen fehlgeschlagen: {ex}");
            MessageBox.Show(this, Texts.T("Das lässt sich gerade nicht öffnen."), Texts.T("Clippy Aufnahme"));
        }
    }

    private Brush Paint(string key) => (Brush)FindResource(key);

    private static void SetText(TextBlock block, string text)
    {
        block.Text = text;
        block.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}

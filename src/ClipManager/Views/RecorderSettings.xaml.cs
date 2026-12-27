using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using ClipManager.Audio;
using ClipManager.Core;
using ClipManager.Core.Language;
using ClipManager.Core.Recording;
using Microsoft.Win32;

namespace ClipManager.Views;

/// <summary>
/// Einstellungen → Aufnahme: zeigt, was die eingebaute Aufnahme gerade macht, und stellt sie ein. Sie ist ein eigenes Programm ohne Fenster:
/// Ihr Stand kommt aus <see cref="RecorderStatus"/>, geändert wird über <see cref="RecorderApp.ChangeConfig"/>.
/// </summary>
public partial class RecorderSettings : UserControl
{
    private static readonly TimeSpan SavedNote = TimeSpan.FromSeconds(3);

    /// <summary>Läuft nur, solange die Seite zu sehen ist.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>Überträgt die Einstellungen in Knöpfe und Texte.</summary>
    private readonly List<Action<RecorderConfig>> _show = [];

    // Mikro: Ausschlag nur, solange die Karte zu sehen ist
    private readonly DispatcherTimer _micTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };

    /// <summary>Speichert den Regler erst, wenn er kurz stillsteht.</summary>
    private readonly DispatcherTimer _gainTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch _micClock = new();
    private IReadOnlyList<MicDevice> _mics = [];
    private MicMonitor? _mic;
    private string? _micId;

    private RecorderStatus _status = RecorderStatus.Closed;
    private RecorderConfig? _config;
    private bool _loading;
    private int _ticks;

    // Clip-Taste: Übernommen wird erst beim Loslassen, sonst löst die neue Taste sofort einen Clip aus
    private IDisposable? _mutedKey;
    private Window? _keyWindow;
    private string? _pressedKey;

    public RecorderSettings()
    {
        _loading = true;
        InitializeComponent();
        MicSlider.Minimum = RecorderConfig.MinMicrophoneDb;
        MicSlider.Maximum = RecorderConfig.MaxMicrophoneDb;
        AddChoices(PictureChoice, L.T("Bild"), c => c.WholeScreen, (c, v) => c.WholeScreen = v, (L.T("Nur das Spiel"), false), (L.T("Ganzer Bildschirm"), true));
        AddChoices(LengthChoice, L.T("Clip-Länge"), c => c.ClipSeconds, (c, v) => c.ClipSeconds = v,
            ("30 s", 30), ("1 min", 60), ("2 min", 120), ("5 min", 300));
        AddChoices(QualityChoice, L.T("Qualität"), c => c.Bitrate, (c, v) => c.Bitrate = v, (L.T("Spart Platz"), 6000), (L.T("Mittel"), 10000), (L.T("Hoch"), 20000));
        AddApp(L.T("Musik"), RecorderAppRole.Music);
        AddApp("Browser", RecorderAppRole.Browser);
        AddApp("Discord", RecorderAppRole.Voice);
        _loading = false;

        _timer.Tick += (_, _) => Tick();
        _micTimer.Tick += (_, _) => ShowMicLevel();
        _gainTimer.Tick += (_, _) => SaveGain();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _ticks = 0;
                Refresh();
                Tick();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
                SaveGain();
                StopMic();
                KeyButton.IsChecked = false;
            }
        };
    }

    /// <summary>Überträgt die gespeicherten Einstellungen in die Felder.</summary>
    public void Refresh()
    {
        _loading = true;
        EnabledSwitch.IsChecked = App.Settings.RecorderEnabled;
        AutostartSwitch.IsChecked = App.Settings.RecorderAutostart;
        _loading = false;
        ShowConfig(RecorderApp.LoadConfig());
        ShowState();
    }

    private void Tick()
    {
        var window = Window.GetWindow(this);
        if (window?.WindowState == WindowState.Minimized)
        {
            StopMic();
            return; // Beim Spielen nichts tun
        }

        if (_config is null && RecorderApp.LoadConfig() is { } config)
        {
            ShowConfig(config); // Die Aufnahme hat ihre Einstellungen gerade erst angelegt
        }

        if (_ticks++ % 10 == 0 && window?.IsActive == true)
        {
            _ = CheckOthersAsync();
        }

        ShowState();
    }

    // ---------- Stand ----------

    private void ShowState()
    {
        _status = RecorderApp.Status();
        var closed = _status.State == RecorderState.Closed;
        var starting = _status.Starting || closed && App.Settings.RecorderEnabled && (RecorderApp.IsStarting || RecorderApp.IsBusy);

        // Aus heißt aus, auch wenn sie noch einen Moment zum Schließen braucht. Läuft sie trotzdem (selbst gestartet), sieht man das hier
        var active = App.Settings.RecorderEnabled || !closed && !RecorderApp.IsBusy;
        Show(StateCard, active);
        Show(FolderCard, active && _config is not null);
        Show(PictureCard, active && _config is not null);
        Show(MicCard, active && _config is not null);
        ListenToMic(active && _config is { Microphone: true });
        Show(TrackCard, active && _config is not null);
        AutostartSwitch.IsEnabled = App.Settings.RecorderEnabled;
        if (!active)
        {
            return;
        }

        var failed = !starting && _status.State is (RecorderState.Failed or RecorderState.Closed);
        var capturing = !starting && _status.State == RecorderState.Capturing;
        SetText(Headline, (starting ? L.T("Startet …") : _status.Headline).ToUpper(L.Culture));
        SetText(Subject, starting || failed ? "" : _status.Game);
        SetText(Detail, starting ? L.T("Gleich geht es los.") : _status.Detail);
        Headline.SetResourceReference(TextBlock.ForegroundProperty, failed ? "SiteDangerBrush" : capturing ? "SiteSignalBrush" : "SiteBoneBrush");
        Finder.SetResourceReference(Theme.CornerBrackets.BrushProperty, failed ? "SiteDangerBrush" : capturing ? "SiteSignalBrush" : "SiteSideBrush");
        Show(NotGameButton, !starting && _status.Executable.Length > 0);

        var length = _status.ClipSeconds > 0 ? _status.ClipSeconds : _config?.ClipSeconds ?? 0;
        var seconds = starting ? 0 : _status.BufferedSeconds(DateTimeOffset.UtcNow);
        BufferBar.Value = length > 0 ? (double)seconds / length : 0;
        Show(BufferBar, !failed && length > 0);
        SetText(BufferText, !failed && length > 0 ? L.F($"{seconds} von {length} s bereit") : "");

        ShowClipButton(starting, closed, failed);
        ShowLastClip();
        ShowTracks(starting ? [] : _status.Tracks);
        SetText(EncoderText, starting || _status.Encoder.Length == 0 ? "" : L.F($"Video: {_status.Encoder}"));
    }

    /// <summary>Nimmt nichts auf, wird derselbe Knopf zum Neustart.</summary>
    private void ShowClipButton(bool starting, bool closed, bool failed)
    {
        var saved = _status.Clip is { Error: "" } clip && DateTimeOffset.UtcNow - clip.At < SavedNote;
        var text = starting ? L.T("Clip speichern")
            : closed ? L.T("Aufnahme starten")
            : failed ? _status.NeedsRestart ? L.T("Aufnahme neu starten") : L.T("Nochmal versuchen")
            : _status.Saving ? L.T("Speichert …")
            : saved ? L.T("Gespeichert") : L.T("Clip speichern");
        if (!Equals(ClipButton.Content, text))
        {
            ClipButton.Content = text;
        }

        ClipButton.IsEnabled = !starting && !_status.Saving;
        SetText(KeyInfo, failed || _config is null ? "" : L.F($"{RecorderKeys.Label(_config.Hotkey)} geht auch im Spiel"));
    }

    private void ShowLastClip()
    {
        var clip = _status.Clip;
        var error = clip is { Error.Length: > 0 };
        var name = clip is null ? "" : Path.GetFileName(clip.Path);
        SetText(LastTitle, clip is null ? L.T("Noch kein Clip") : error ? L.T("Clip nicht gespeichert") : name);
        LastTitle.SetResourceReference(TextBlock.ForegroundProperty, error ? "SiteDangerBrush" : "SiteBoneBrush");
        SetText(LastDetail, clip is null ? L.T("Dein letzter Clip erscheint hier.")
            : error ? clip.Error
            : !File.Exists(clip.Path) ? L.T("Die Datei liegt nicht mehr im Clip-Ordner.")
            : L.F($"{(clip.Bytes / 1024.0 / 1024).ToString("0.0", L.Culture)} MB · {clip.Tracks} Tonspuren · Klick zeigt die Datei"));
        Show(LastWarning, clip is { Black: true } && !error);
        LastClipButton.IsEnabled = clip is not null && !error;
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
            var number = new Run($"{i + 1} ") { FontWeight = FontWeights.Bold };
            number.SetResourceReference(TextElement.ForegroundProperty, "SiteSignalBrush");
            var text = new TextBlock { Margin = new Thickness(0, 0, 20, 8), Style = (Style)FindResource("Text") };
            text.Inlines.Add(number);
            text.Inlines.Add(new Run(L.T(tracks[i])));
            TrackList.Children.Add(text);
        }

        if (tracks.Count == 0)
        {
            TrackList.Children.Add(new TextBlock { Text = "–", Margin = new Thickness(0, 0, 0, 8), Style = (Style)FindResource("Small") });
        }
    }

    /// <summary>Pro Spiel kommt nur ein OBS an das Bild: Läuft das normale daneben, bekommt Clippy vielleicht keins.</summary>
    private async Task CheckOthersAsync()
    {
        var warning = await Task.Run(() =>
        {
            if (Mutex.TryOpenExisting(@"Local\ClippyTestrekorder", out var old))
            {
                old.Dispose();
                return L.T("Der alte Testrekorder läuft auch noch. Mach ihn zu, sonst speichern beide denselben Clip.");
            }

            var others = Process.GetProcessesByName("obs64");
            foreach (var other in others)
            {
                other.Dispose();
            }

            return others.Length > 0 ? L.T("OBS läuft auch gerade. Mach es zu, sonst bekommt Clippy vielleicht kein Spielbild.") : "";
        }).ContinueWith(task => task.IsCompletedSuccessfully ? task.Result : "", TaskScheduler.Default);
        SetText(OtherWarning, warning);
    }

    private async void Clip_Click(object sender, RoutedEventArgs e)
    {
        if (_status.State == RecorderState.Closed)
        {
            RecorderApp.Start();
        }
        else if (_status.State == RecorderState.Failed && _status.NeedsRestart)
        {
            RecorderApp.Restart();
        }
        else
        {
            var result = RecorderLink.Send(_status.State == RecorderState.Failed ? RecorderLink.Retry : RecorderLink.SaveClip);
            if (result == SignalResult.NotRunning)
            {
                // Abgestürzt: Der letzte Stand gilt noch ein paar Sekunden
                await Dialogs.ErrorAsync(L.T("Die Aufnahme läuft nicht mehr. Clippy startet sie neu."));
                RecorderApp.Start();
            }

            await CheckAsync(result);
        }

        ShowState();
    }

    private static async Task CheckAsync(SignalResult result)
    {
        if (result == SignalResult.Denied)
        {
            await Dialogs.ErrorAsync(L.T("Die Aufnahme läuft als Administrator, Clippy nicht. Beende sie über ihr Symbol neben der Uhr und starte sie hier neu."));
        }
    }

    private void LastClip_Click(object sender, RoutedEventArgs e)
    {
        if (_status.Clip is { } clip && File.Exists(clip.Path))
        {
            Open(() => ShellFiles.ShowInExplorer(clip.Path));
        }
    }

    private void NotGame_Click(object sender, RoutedEventArgs e)
    {
        var exe = _status.Executable;
        Change(c => c.AddNotGame(exe));
    }

    // ---------- An und aus ----------

    private void Enabled_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            RecorderApp.SetEnabled(EnabledSwitch.IsChecked == true);
            ShowState();
        }
    }

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            App.Settings.RecorderAutostart = AutostartSwitch.IsChecked == true;
            App.SaveSettings();
            RecorderApp.SetAutostart();
        }
    }

    // ---------- Einstellungen der Aufnahme ----------

    private async void Change(Action<RecorderConfig> change)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            var config = RecorderApp.ChangeConfig(change, out var result);
            ShowConfig(config);
            ShowState();
            await CheckAsync(result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Einstellungen der Aufnahme speichern", ex);
            Refresh();
            await Dialogs.ErrorAsync(L.F($"Die Einstellung ließ sich nicht speichern: {ex.Message}"));
        }
    }

    private void ShowConfig(RecorderConfig? config)
    {
        _config = config;
        if (config is null)
        {
            return;
        }

        _loading = true;
        foreach (var show in _show)
        {
            show(config);
        }

        MicSwitch.IsChecked = config.Microphone;
        Show(MicPanel, config.Microphone);
        ShowMicName();
        if (!_gainTimer.IsEnabled)
        {
            MicSlider.Value = config.MicrophoneDb;
            ShowGain();
        }

        FolderText.Text = config.ClipFolder;
        SizeText.Text = L.F($"Ein voller Clip hat ungefähr {config.ClipMegabytes} MB. So viel Arbeitsspeicher braucht die Aufnahme auch.");
        var notGames = config.NotGames;
        Show(NotGamesPanel, notGames.Count > 0);
        NotGamesText.Text = L.F($"Zählt nicht als Spiel: {string.Join(", ", notGames)}");
        _loading = false;
        ShowKey();
    }

    private void AddChoices<T>(Panel panel, string group, Func<RecorderConfig, T> get, Action<RecorderConfig, T> set, params (string Text, T Value)[] items)
    {
        foreach (var (text, value) in items)
        {
            var button = new RadioButton { Content = text, GroupName = group, Style = (Style)FindResource("Choice") };
            AutomationProperties.SetName(button, $"{group}: {text}");
            button.Checked += (_, _) => Change(c => set(c, value));
            _show.Add(c => button.IsChecked = Equals(get(c), value));
            panel.Children.Add(button);
        }
    }

    /// <summary>Eine Zeile „Musik: [Brave ▾]“.</summary>
    private void AddApp(string name, RecorderAppRole role)
    {
        var button = new Wpf.Ui.Controls.Button { MinWidth = 200, Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(button, L.F($"Programm für {name}"));
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            var apps = await InstalledApps.FindAsync();
            button.IsEnabled = true;
            button.Focus();
            var menu = MenuFor(button);
            var current = _config?.AppFor(role);
            void Add(string text, Action choose, bool chosen = false)
            {
                // Als TextBlock, sonst macht WPF aus einem Unterstrich im Namen eine Tastenabkürzung
                var item = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = chosen };
                item.Click += (_, _) => choose();
                menu.Items.Add(item);
            }

            Add(L.T("Aus"), () => Change(c => c.SetApp(role, null)), current is null);
            foreach (var exe in RecorderApps.Sorted(current is null ? apps : apps.Append(current)))
            {
                Add(RecorderApps.Label(exe), () => Change(c => c.SetApp(role, exe)), string.Equals(exe, current, StringComparison.OrdinalIgnoreCase));
            }

            Add(L.T("Anderes Programm …"), () =>
            {
                var dialog = new OpenFileDialog { Title = L.F($"Programm für {name}"), Filter = L.T("Programme|*.exe") };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                {
                    Change(c => c.SetApp(role, Path.GetFileName(dialog.FileName)));
                }
            });
            menu.IsOpen = true;
        };
        _show.Add(c => button.Content = $"{(c.AppFor(role) is { } exe ? RecorderApps.Label(exe) : L.T("Aus"))} ▾");

        var row = new DockPanel { LastChildFill = false };
        row.Children.Add(new TextBlock
        {
            Text = name, Width = 92, Margin = new Thickness(0, 0, 0, 12), VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("Text"),
        });
        row.Children.Add(button);
        AppChoice.Children.Add(row);
    }

    private static ContextMenu MenuFor(UIElement button) => new() { PlacementTarget = button, Placement = PlacementMode.Bottom, MaxHeight = 420 };

    private void ClearNotGames_Click(object sender, RoutedEventArgs e) => Change(c => c.ClearNotGames());

    // ---------- Mikro ----------

    private void Mic_Changed(object sender, RoutedEventArgs e)
    {
        var on = MicSwitch.IsChecked == true;
        Change(c => c.Microphone = on);
    }

    private async void MicDevice_Click(object sender, RoutedEventArgs e)
    {
        _mics = await MicMonitor.FindDevicesAsync();
        ShowMicName();
        var menu = MenuFor(MicButton);
        var current = _config?.MicrophoneDevice;
        void Add(string name, string? id)
        {
            var item = new MenuItem { Header = new TextBlock { Text = name }, IsChecked = id == current };
            item.Click += (_, _) => Change(c => c.MicrophoneDevice = id);
            menu.Items.Add(item);
        }

        Add(L.T("Standard von Windows"), null);
        foreach (var mic in _mics)
        {
            Add(mic.Name, mic.Id);
        }

        if (current is not null && _mics.All(mic => mic.Id != current))
        {
            Add(L.T("Nicht angeschlossen"), current);
        }

        menu.IsOpen = true;
    }

    private void ShowMicName()
    {
        var id = _config?.MicrophoneDevice;
        MicName.Text = $"{(id is null ? L.T("Standard von Windows") : _mics.FirstOrDefault(mic => mic.Id == id)?.Name ?? L.T("Nicht angeschlossen"))} ▾";
    }

    /// <summary>Hört mit, solange die Karte zu sehen ist, und wechselt mit, wenn ein anderes Mikro gewählt wird.</summary>
    private void ListenToMic(bool on)
    {
        var id = _config?.MicrophoneDevice;
        if (!on)
        {
            StopMic();
        }
        else if (_mic is null || _micId != id)
        {
            StopMic();
            _micId = id;
            _mic = new MicMonitor(id);
            _micClock.Restart();
            _micTimer.Start();
            ShowMicLevel();
            _ = FindMicsAsync();
        }
    }

    private async Task FindMicsAsync()
    {
        _mics = await MicMonitor.FindDevicesAsync();
        ShowMicName();
    }

    private void StopMic()
    {
        _micTimer.Stop();
        _mic?.Dispose();
        _mic = null;
    }

    private void ShowMicLevel()
    {
        if (_mic is not { } mic)
        {
            return;
        }

        mic.Level.Update(MicSlider.Value, _micClock.Elapsed);
        _micClock.Restart();
        var listening = mic.State == MicMonitorState.Listening;
        var warning = mic.State switch
        {
            MicMonitorState.Opening => "",
            MicMonitorState.Missing => L.T("Kein Mikro da. Steck es an oder wähle ein anderes."),
            MicMonitorState.Denied => L.T("Windows lässt Clippy nicht an das Mikro. Erlaube es in den Windows-Einstellungen unter Datenschutz, Mikrofon."),
            MicMonitorState.Failed => L.T("Das Mikro lässt sich gerade nicht anhören. Vielleicht benutzt es ein anderes Programm allein."),
            _ when mic.Level.Silent => L.T("Von diesem Mikro kommt gar nichts. Ist es stumm geschaltet?"),
            _ when mic.Level.TooLoud => L.T("Zu laut, das klingt im Clip verzerrt. Zieh den Regler nach links."),
            _ => "",
        };
        MicBar.Value = listening ? MicLevel.Fraction(mic.Level.Db) : 0;
        MicBar.SetResourceReference(Theme.SegmentBar.FillProperty, mic.Level.TooLoud ? "SiteDangerBrush" : "SiteSignalBrush");
        MicPeak.Text = listening && mic.Level.HoldDb > MicLevel.MinDb ? $"{Math.Min(mic.Level.HoldDb, 0):0} dB" : "";
        SetText(MicHint, warning.Length > 0 ? warning : L.T("Rede wie im Spiel. Gut ist es, wenn der Balken etwa drei Viertel voll wird und nie rot."));
        MicHint.SetResourceReference(TextBlock.ForegroundProperty, warning.Length > 0 ? "SiteDangerBrush" : "SiteMutedBrush");
    }

    private void MicSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loading)
        {
            ShowGain();
            _gainTimer.Stop();
            _gainTimer.Start();
        }
    }

    private void MicSlider_DoubleClick(object sender, MouseButtonEventArgs e) => MicSlider.Value = 0;

    private void ShowGain() => MicGainText.Text = MicSlider.Value.ToString("+0 dB;−0 dB;0 dB", L.Culture);

    private void SaveGain()
    {
        if (_gainTimer.IsEnabled)
        {
            _gainTimer.Stop();
            var db = (int)MicSlider.Value;
            Change(c => c.MicrophoneDb = db);
        }
    }

    // ---------- Clip-Taste ----------

    private void Key_Checked(object sender, RoutedEventArgs e)
    {
        KeyButton.Focus();
        _mutedKey = RecorderLink.MuteHotkey();
        _pressedKey = null;

        // Am Fenster, damit Maus 4 und 5 überall zählen
        _keyWindow = Window.GetWindow(this);
        if (_keyWindow is not null)
        {
            _keyWindow.PreviewKeyDown += Window_KeyDown;
            _keyWindow.PreviewKeyUp += Window_KeyUp;
            _keyWindow.PreviewMouseDown += Window_MouseDown;
            _keyWindow.PreviewMouseUp += Window_MouseUp;
        }

        ShowKey();
    }

    private void Key_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_keyWindow is not null)
        {
            _keyWindow.PreviewKeyDown -= Window_KeyDown;
            _keyWindow.PreviewKeyUp -= Window_KeyUp;
            _keyWindow.PreviewMouseDown -= Window_MouseDown;
            _keyWindow.PreviewMouseUp -= Window_MouseUp;
            _keyWindow = null;
        }

        _mutedKey?.Dispose();
        _mutedKey = null;
        ShowKey();
    }

    private void Key_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => KeyButton.IsChecked = false;

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            KeyButton.IsChecked = false;
        }
        else if (!e.IsRepeat)
        {
            Press(NameOf(e));
        }
    }

    private void Window_KeyUp(object sender, KeyEventArgs e) => e.Handled = Release(NameOf(e));

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (RecorderKeys.FromWpf(e.ChangedButton.ToString()) is { } name)
        {
            Press(name);
            e.Handled = true;
        }
    }

    private void Window_MouseUp(object sender, MouseButtonEventArgs e) => e.Handled = Release(RecorderKeys.FromWpf(e.ChangedButton.ToString()));

    /// <summary>F10 und alles mit Alt meldet WPF als „System“.</summary>
    private static string? NameOf(KeyEventArgs e) => RecorderKeys.FromWpf((e.Key == Key.System ? e.SystemKey : e.Key).ToString());

    private void Press(string? name)
    {
        _pressedKey = name;
        if (name is null)
        {
            ShowKey(L.T("Die Taste geht nicht. Nimm eine F-Taste, einen Buchstaben, eine Ziffer oder Maus 4/5."));
        }
    }

    private bool Release(string? name)
    {
        if (name is null || name != _pressedKey)
        {
            return false;
        }

        KeyButton.IsChecked = false;
        Change(c => c.Hotkey = name);
        return true;
    }

    private void ShowKey(string? warning = null)
    {
        if (_config is null)
        {
            return;
        }

        var choosing = KeyButton.IsChecked == true;
        KeyButton.Content = choosing ? L.T("Drück eine Taste …") : L.F($"{RecorderKeys.Label(_config.Hotkey)} · Ändern");
        var hint = warning
            ?? (choosing ? L.T("Auch Maus 4 und 5 (Daumentasten), dafür die Maus über Clippy lassen. Esc bricht ab.")
                : RecorderKeys.IsUsedForWriting(_config.Hotkey) ? L.T("Achtung: Diese Taste speichert auch beim Schreiben jedes Mal einen Clip.") : "");
        SetText(KeyHint, hint);
        KeyHint.SetResourceReference(TextBlock.ForegroundProperty, choosing && warning is null ? "SiteMutedBrush" : "SiteDangerBrush");
    }

    private void KeyList_Click(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(KeyListButton);
        foreach (var name in RecorderKeys.Suggestions)
        {
            var item = new MenuItem { Header = RecorderKeys.Label(name), IsChecked = name == _config?.Hotkey };
            item.Click += (_, _) => Change(c => c.Hotkey = name);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    // ---------- Ordner ----------

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Wohin sollen die Clips?"), InitialDirectory = _config?.ClipFolder ?? "" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            Change(c => c.ClipFolder = dialog.FolderName);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => Open(() =>
    {
        var folder = _config?.ClipFolder ?? "";
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    });

    private void OpenLog_Click(object sender, RoutedEventArgs e) =>
        Open(() => Process.Start(new ProcessStartInfo(RecorderConfig.LogPath) { UseShellExecute = true })?.Dispose());

    private static async void Open(Action open)
    {
        try
        {
            open();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            Log.Error("Aufnahme: Öffnen", ex);
            await Dialogs.ErrorAsync(L.T("Das lässt sich gerade nicht öffnen."));
        }
    }

    // ---------- Helfer ----------

    private static void Show(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private static void SetText(TextBlock block, string text)
    {
        if (block.Text != text)
        {
            block.Text = text;
        }

        Show(block, text.Length > 0);
    }
}

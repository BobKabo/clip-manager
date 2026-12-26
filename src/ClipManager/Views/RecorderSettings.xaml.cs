using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using ClipManager.Core;
using ClipManager.Core.Recording;
using Microsoft.Win32;

namespace ClipManager.Views;

/// <summary>
/// Einstellungen → Aufnahme: zeigt, was die eingebaute Aufnahme gerade macht, und stellt sie ein. Sie ist ein eigenes Programm ohne Fenster:
/// Ihr Stand kommt aus <see cref="RecorderStatus"/>, geändert wird über <see cref="RecorderApp.ChangeConfig"/>.
/// </summary>
public partial class RecorderSettings : UserControl
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly TimeSpan SavedNote = TimeSpan.FromSeconds(3);

    /// <summary>Läuft nur, solange die Seite zu sehen ist.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>Überträgt die Einstellungen in Knöpfe und Texte.</summary>
    private readonly List<Action<RecorderConfig>> _show = [];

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
        AddChoices(PictureChoice, "Bild", c => c.WholeScreen, (c, v) => c.WholeScreen = v, ("Nur das Spiel", false), ("Ganzer Bildschirm", true));
        AddChoices(LengthChoice, "Clip-Länge", c => c.ClipSeconds, (c, v) => c.ClipSeconds = v,
            ("30 s", 30), ("1 min", 60), ("2 min", 120), ("5 min", 300));
        AddChoices(QualityChoice, "Qualität", c => c.Bitrate, (c, v) => c.Bitrate = v, ("Spart Platz", 6000), ("Mittel", 10000), ("Hoch", 20000));
        AddApp("Musik", RecorderAppRole.Music);
        AddApp("Browser", RecorderAppRole.Browser);
        AddApp("Discord", RecorderAppRole.Voice);
        _loading = false;

        _timer.Tick += (_, _) => Tick();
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
        Show(TrackCard, active && _config is not null);
        AutostartSwitch.IsEnabled = App.Settings.RecorderEnabled;
        if (!active)
        {
            return;
        }

        var failed = !starting && _status.State is (RecorderState.Failed or RecorderState.Closed);
        var capturing = !starting && _status.State == RecorderState.Capturing;
        SetText(Headline, (starting ? "Startet …" : _status.Headline).ToUpper(German));
        SetText(Subject, starting || failed ? "" : _status.Game);
        SetText(Detail, starting ? "Gleich geht es los." : _status.Detail);
        Headline.SetResourceReference(TextBlock.ForegroundProperty, failed ? "SiteDangerBrush" : capturing ? "SiteSignalBrush" : "SiteBoneBrush");
        Finder.SetResourceReference(Theme.CornerBrackets.BrushProperty, failed ? "SiteDangerBrush" : capturing ? "SiteSignalBrush" : "SiteSideBrush");
        Show(NotGameButton, !starting && _status.Executable.Length > 0);

        var length = _status.ClipSeconds > 0 ? _status.ClipSeconds : _config?.ClipSeconds ?? 0;
        var seconds = starting ? 0 : _status.BufferedSeconds(DateTimeOffset.UtcNow);
        BufferBar.Value = length > 0 ? (double)seconds / length : 0;
        Show(BufferBar, !failed && length > 0);
        SetText(BufferText, !failed && length > 0 ? $"{seconds} von {length} s bereit" : "");

        ShowClipButton(starting, closed, failed);
        ShowLastClip();
        ShowTracks(starting ? [] : _status.Tracks);
        SetText(EncoderText, starting || _status.Encoder.Length == 0 ? "" : $"Video: {_status.Encoder}");
    }

    /// <summary>Nimmt nichts auf, wird derselbe Knopf zum Neustart.</summary>
    private void ShowClipButton(bool starting, bool closed, bool failed)
    {
        var saved = _status.Clip is { Error: "" } clip && DateTimeOffset.UtcNow - clip.At < SavedNote;
        var text = starting ? "Clip speichern"
            : closed ? "Aufnahme starten"
            : failed ? _status.NeedsRestart ? "Aufnahme neu starten" : "Nochmal versuchen"
            : _status.Saving ? "Speichert …"
            : saved ? "Gespeichert" : "Clip speichern";
        if (!Equals(ClipButton.Content, text))
        {
            ClipButton.Content = text;
        }

        ClipButton.IsEnabled = !starting && !_status.Saving;
        SetText(KeyInfo, failed || _config is null ? "" : $"{RecorderKeys.Label(_config.Hotkey)} geht auch im Spiel");
    }

    private void ShowLastClip()
    {
        var clip = _status.Clip;
        var error = clip is { Error.Length: > 0 };
        var name = clip is null ? "" : Path.GetFileName(clip.Path);
        SetText(LastTitle, clip is null ? "Noch kein Clip" : error ? "Clip nicht gespeichert" : name);
        LastTitle.SetResourceReference(TextBlock.ForegroundProperty, error ? "SiteDangerBrush" : "SiteBoneBrush");
        SetText(LastDetail, clip is null ? "Dein letzter Clip erscheint hier."
            : error ? clip.Error
            : !File.Exists(clip.Path) ? "Die Datei liegt nicht mehr im Clip-Ordner."
            : $"{(clip.Bytes / 1024.0 / 1024).ToString("0.0", German)} MB · {clip.Tracks} Tonspuren · Klick zeigt die Datei");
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
            text.Inlines.Add(new Run(tracks[i]));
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
                return "Der alte Testrekorder läuft auch noch. Mach ihn zu, sonst speichern beide denselben Clip.";
            }

            var others = Process.GetProcessesByName("obs64");
            foreach (var other in others)
            {
                other.Dispose();
            }

            return others.Length > 0 ? "OBS läuft auch gerade. Mach es zu, sonst bekommt Clippy vielleicht kein Spielbild." : "";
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
                await Dialogs.ErrorAsync("Die Aufnahme läuft nicht mehr. Clippy startet sie neu.");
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
            await Dialogs.ErrorAsync("Die Aufnahme läuft als Administrator, Clippy nicht. Beende sie über ihr Symbol neben der Uhr und starte sie hier neu.");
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
            await Dialogs.ErrorAsync($"Die Einstellung ließ sich nicht speichern: {ex.Message}");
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
        FolderText.Text = config.ClipFolder;
        SizeText.Text = $"Ein voller Clip hat ungefähr {config.ClipMegabytes} MB. So viel Arbeitsspeicher braucht die Aufnahme auch.";
        var notGames = config.NotGames;
        Show(NotGamesPanel, notGames.Count > 0);
        NotGamesText.Text = $"Zählt nicht als Spiel: {string.Join(", ", notGames)}";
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
        AutomationProperties.SetName(button, $"Programm für {name}");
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

            Add("Aus", () => Change(c => c.SetApp(role, null)), current is null);
            foreach (var exe in RecorderApps.Sorted(current is null ? apps : apps.Append(current)))
            {
                Add(RecorderApps.Label(exe), () => Change(c => c.SetApp(role, exe)), string.Equals(exe, current, StringComparison.OrdinalIgnoreCase));
            }

            Add("Anderes Programm …", () =>
            {
                var dialog = new OpenFileDialog { Title = $"Programm für {name}", Filter = "Programme|*.exe" };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                {
                    Change(c => c.SetApp(role, Path.GetFileName(dialog.FileName)));
                }
            });
            menu.IsOpen = true;
        };
        _show.Add(c => button.Content = $"{(c.AppFor(role) is { } exe ? RecorderApps.Label(exe) : "Aus")} ▾");

        var row = new DockPanel { LastChildFill = false };
        row.Children.Add(new TextBlock
        {
            Text = name, Width = 92, Margin = new Thickness(0, 0, 0, 12), VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("Text"),
        });
        row.Children.Add(button);
        AppChoice.Children.Add(row);
    }

    private static ContextMenu MenuFor(UIElement button) => new() { PlacementTarget = button, Placement = PlacementMode.Bottom, MaxHeight = 420 };

    private void Mic_Changed(object sender, RoutedEventArgs e)
    {
        var on = MicSwitch.IsChecked == true;
        Change(c => c.Microphone = on);
    }

    private void ClearNotGames_Click(object sender, RoutedEventArgs e) => Change(c => c.ClearNotGames());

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
            ShowKey("Die Taste geht nicht. Nimm eine F-Taste, einen Buchstaben, eine Ziffer oder Maus 4/5.");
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
        KeyButton.Content = choosing ? "Drück eine Taste …" : $"{RecorderKeys.Label(_config.Hotkey)} · Ändern";
        var hint = warning
            ?? (choosing ? "Auch Maus 4 und 5 (Daumentasten), dafür die Maus über Clippy lassen. Esc bricht ab."
                : RecorderKeys.IsUsedForWriting(_config.Hotkey) ? "Achtung: Diese Taste speichert auch beim Schreiben jedes Mal einen Clip." : "");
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
        var dialog = new OpenFolderDialog { Title = "Wohin sollen die Clips?", InitialDirectory = _config?.ClipFolder ?? "" };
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
            await Dialogs.ErrorAsync("Das lässt sich gerade nicht öffnen.");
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

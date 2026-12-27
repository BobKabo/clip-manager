using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipManager.Core;
using ClipManager.Core.Library;
using ClipManager.Core.Media;
using ClipManager.Core.Obs;
using ClipManager.Core.Settings;
using ClipManager.Core.Toast;
using ClipManager.ObsSetup;

namespace ClipManager.Views;

/// <summary>Kachel eines Designs mit eigenem kleinen Bild.</summary>
public sealed class ToastDesignTile(ToastDesign design) : INotifyPropertyChanged
{
    private WriteableBitmap? _picture;

    public ToastDesign Design { get; } = design;

    public string Name => Design.Name;

    public string Hint => Design.Hint;

    /// <summary>Eigenes GIF, lässt sich wieder entfernen.</summary>
    public bool IsOwn => Design.Gif is not null;

    public ToastRenderer? Renderer { get; set; }

    public WriteableBitmap? Picture
    {
        get => _picture;
        set
        {
            _picture = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picture)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Einstellungen → Einblendung. Die Vorschau zeichnet mit genau demselben Code wie das Mini-Programm
/// (<see cref="ToastRenderer"/>), dadurch sieht sie aus wie später auf dem Monitor. Gespeichert wird in
/// <c>einblendung.txt</c>, die das Mini-Programm bei jeder Einblendung neu liest.
/// </summary>
public partial class ToastSettings : UserControl
{
    private enum Tab { Clip, Start, Mic }

    private const string ObsScript = "spiel-erfassung.lua";
    private const string GifHelp = "Zieh ein GIF hier rein, dann bekommt es eine eigene Kachel.";
    private const int TileWidth = 226, TileHeight = 86;

    /// <summary>Pause in der Vorschau, bevor die Animation wieder von vorne läuft.</summary>
    private const double LoopPause = 0.9;

    private readonly ObservableCollection<ToastDesignTile> _tiles = new(ToastDesigns.All.Select(d => new ToastDesignTile(d)));
    private readonly List<ToastDesignTile> _micTiles = ToastDesigns.Mic.Select(d => new ToastDesignTile(d)).ToList();
    private readonly List<ToastDesignTile> _startTiles = ToastDesigns.Start.Select(d => new ToastDesignTile(d)).ToList();
    private readonly Stopwatch _clock = new();
    private readonly Stopwatch _tileClock = new();
    private readonly System.Windows.Threading.DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly System.Windows.Threading.DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    private ToastConfig _config = new();
    /// <summary>Aussehen der Mikro-Warnung in denselben Feldern wie bei der Clip-Einblendung (<see cref="ToastConfig.MicLook"/>).</summary>
    private ToastConfig _mic = new ToastConfig().MicLook();
    /// <summary>Aussehen von „Recording: Spiel“, genauso (<see cref="ToastConfig.ForStart"/>).</summary>
    private ToastConfig _start = new ToastConfig().ForStart();
    private Tab _tab;
    private bool _loading;
    private bool _miniStarting;
    private bool _running;
    private bool _stageDirty;
    private bool _tilesDirty;
    private ToastGraphics? _graphics;
    private ToastImage? _wolf;
    private ToastImage? _shot;
    private ToastRenderer? _stage;
    private WriteableBitmap? _stageBitmap;
    private ToastDesignTile? _hovered;
    private Vector? _drag;
    /// <summary>Eingestellte Dauer, bevor sie für ein längeres GIF verlängert wurde.</summary>
    private double? _durationBeforeGif;
    private string _clipPath = "";
    private string _clipGame = "";

    public ToastSettings()
    {
        // Beim Aufbau melden Regler schon Änderungen, bevor alle Felder da sind
        _loading = true;
        InitializeComponent();
        _loading = false;
        _saveTimer.Tick += (_, _) => Flush();
        _statusTimer.Tick += (_, _) => ShowStatus();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                StartPreview();
            }
            else
            {
                StopPreview();
            }
        };
    }

    /// <summary>Das, was die gemeinsamen Karten (Platz, Dauer, Farbe …) gerade ändern.</summary>
    private ToastConfig Look => _tab switch { Tab.Mic => _mic, Tab.Start => _start, _ => _config };

    /// <summary>So wird es in der großen Vorschau gezeigt.</summary>
    private ToastConfig Shown => _tab switch { Tab.Mic => _config.ForMic(_mic.Design), Tab.Start => _config.ForStart(), _ => _config };

    /// <summary>Farbkreis der Einstellungen (Feld, Startfarbe, bei jeder Bewegung, beim Schließen).</summary>
    public Action<FrameworkElement, string, Action<string>, Action>? OpenColorWheel { get; set; }

    /// <summary>Gespeicherte Werte in die Felder übertragen.</summary>
    public void Refresh()
    {
        if (_saveTimer.IsEnabled)
        {
            Flush();
        }

        _loading = true;
        try
        {
            _config = ToastMini.Load();
            ToastMini.FillFromClippy(_config);
            _mic = _config.MicLook();
            _start = _config.ForStart();
            StartSwitch.IsChecked = _config.StartEnabled;
            DotSwitch.IsChecked = _config.StartDot;
            StartDesignList.ItemsSource ??= _startTiles;
            StartDesignList.SelectedItem = _startTiles.First(t => t.Design.Id == _start.Design);
            EnabledSwitch.IsChecked = _config.Enabled;
            EnabledPanel.Visibility = _config.Active ? Visibility.Visible : Visibility.Collapsed;
            AutostartSwitch.IsChecked = _config.Autostart;
            MicSwitch.IsChecked = _config.MicEnabled;
            MicPanel.Visibility = _config.MicEnabled ? Visibility.Visible : Visibility.Collapsed;
            MicDesignList.ItemsSource ??= _micTiles;
            MicDesignList.SelectedItem = _micTiles.First(t => t.Design.Id == _mic.Design);
            MicMinutesSlider.Value = _config.MicMinutes;
            MicSymbolSwitch.IsChecked = _config.MicSymbol;
            if (DesignList.ItemsSource is null)
            {
                DesignList.ItemsSource = _tiles;
            }

            ShowGifTiles();
            GifHint.Text = GifHelp;
            _durationBeforeGif = null;
            DesignList.SelectedItem = _tiles.First(t => t.Design.Id == ToastDesigns.Find(_config.Design).Id);
            GameSwitch.IsChecked = _config.ShowGame;
            TimeSwitch.IsChecked = _config.ShowTime;
            HideSwitch.IsChecked = _config.HideFromCapture;
            MonitorCombo.ItemsSource = ToastMini.Monitors();
            ShowLook();
            ShowStatus();
        }
        finally
        {
            _loading = false;
        }

        _stageDirty = _tilesDirty = true;
    }

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        _tab = sender == MicTab ? Tab.Mic : sender == StartTab ? Tab.Start : Tab.Clip;
        void Show(Tab tab, Button button, params UIElement[] cards)
        {
            button.Style = (Style)FindResource(_tab == tab ? "TabButtonActive" : "TabButton");
            foreach (var card in cards)
            {
                card.Visibility = _tab == tab ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        Show(Tab.Clip, ClipTab, ClipCard, DesignCard);
        Show(Tab.Start, StartTab, StartCard, StartDesignCard);
        Show(Tab.Mic, MicTab, MicCard, MicDesignCard);
        _loading = true;
        ShowLook();
        _loading = false;
        _stageDirty = true;
        _clock.Restart();
    }

    /// <summary>Werte des gewählten Reiters in die gemeinsamen Karten übertragen.</summary>
    private void ShowLook()
    {
        MarginSlider.Value = Look.Margin;
        DurationSlider.Minimum = _tab switch { Tab.Mic => ToastDesigns.MicShortest, Tab.Start => ToastDesigns.StartShortest, _ => 1 };
        TextBoxInput.Text = _tab == Tab.Start ? _config.StartText : _config.Text;
        TextBoxInput.PlaceholderText = _tab == Tab.Start ? ToastConfig.DefaultStartText : ToastConfig.DefaultText;
        DurationSlider.Value = Look.Duration;
        SizeSlider.Value = Look.Size;
        TempoSlider.Value = Look.Tempo;
        OpacitySlider.Value = Look.Opacity;
        var monitors = MonitorCombo.Items.Cast<ToastMonitor>().ToList();
        MonitorCombo.SelectedItem = monitors.FirstOrDefault(m => m.Id.Equals(Look.Monitor, StringComparison.OrdinalIgnoreCase)) ?? monitors.FirstOrDefault();
        ShowTexts();
        ShowColors();
        ShowBox();
        ShowFields();
    }

    // ---------- Speichern ----------

    /// <summary>Etwas geändert: Vorschau neu, gleich danach speichern.</summary>
    private void Changed(bool tiles = false)
    {
        if (_loading)
        {
            return;
        }

        _config.SetMicLook(_mic);
        _config.SetStartLook(_start);
        _stageDirty = true;
        _tilesDirty |= tiles;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Flush()
    {
        _saveTimer.Stop();
        // Autostart und Pause lassen sich auch im Tray-Menü ändern: was dort steht, gilt
        var disk = ToastMini.Load();
        _config.Autostart = disk.Autostart;
        _config.Paused = disk.Paused;
        // … und das hier auf der Seite „Aufnahme“. Die Schalter dieser Seite speichern sofort, was hier davon steht, kann nur älter sein
        (_config.Enabled, _config.MicEnabled, _config.StartEnabled) = (disk.Enabled, disk.MicEnabled, disk.StartEnabled);
        (_config.Recording, _config.ClipSound, _config.ClipSoundVolume) = (disk.Recording, disk.ClipSound, disk.ClipSoundVolume);
        ToastMini.Save(_config);
    }

    private void Enabled_Changed(object sender, RoutedEventArgs e) => SwitchMini(() => _config.Enabled = EnabledSwitch.IsChecked == true);

    private void Mic_Changed(object sender, RoutedEventArgs e) => SwitchMini(() =>
    {
        _config.MicEnabled = MicSwitch.IsChecked == true;
        MicPanel.Visibility = _config.MicEnabled ? Visibility.Visible : Visibility.Collapsed;
    });

    private void Start_Changed(object sender, RoutedEventArgs e) => SwitchMini(() => _config.StartEnabled = StartSwitch.IsChecked == true);

    /// <summary>Eine der Einblendungen an/aus: Das Mini-Programm läuft, solange eine davon an ist.</summary>
    private async void SwitchMini(Action change)
    {
        if (_loading)
        {
            return;
        }

        Flush();
        change();
        _config.Paused = false;
        ToastMini.Apply(_config);
        AutostartSwitch.IsChecked = _config.Autostart;
        EnabledPanel.Visibility = _config.Active ? Visibility.Visible : Visibility.Collapsed;

        // Das Mini-Programm braucht einen Moment, so lange nicht „läuft nicht“ melden
        _miniStarting = _config.Active && ToastMini.IsAvailable;
        ShowStatus();
        for (var i = 0; i < 40 && _config.Active && !ToastMini.IsRunning; i++)
        {
            await Task.Delay(75);
        }

        _miniStarting = false;
        ShowStatus();
    }

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _config.Autostart == (AutostartSwitch.IsChecked == true))
        {
            return;
        }

        Flush();
        _config.Autostart = AutostartSwitch.IsChecked == true;
        ToastMini.Apply(_config);
    }

    private void MicDesign_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && MicDesignList.SelectedItem is ToastDesignTile tile)
        {
            _mic.Design = tile.Design.Id;
            ShowFields();
            _clock.Restart();
            Changed();
        }
    }

    private void StartDesign_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && StartDesignList.SelectedItem is ToastDesignTile tile)
        {
            _start.Design = tile.Design.Id;
            ShowBoxOpacity();
            _clock.Restart();
            Changed();
        }
    }

    private void MicMinutes_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loading)
        {
            _config.MicMinutes = MicMinutesSlider.Value;
            ShowTexts();
            Changed();
        }
    }

    private void MicSymbol_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _config.MicSymbol = MicSymbolSwitch.IsChecked == true;
            ShowFields();
            Changed();
        }
    }

    private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        Look.Margin = MarginSlider.Value;
        if (sender == DurationSlider)
        {
            Look.Duration = Math.Round(DurationSlider.Value, 1);
            _durationBeforeGif = _tab != Tab.Clip ? _durationBeforeGif : null;
        }

        Look.Size = SizeSlider.Value;
        Look.Tempo = Math.Round(TempoSlider.Value, 1);
        Look.Opacity = OpacitySlider.Value;
        ShowTexts();
        Changed();
    }

    private void Switch_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _config.ShowGame = GameSwitch.IsChecked == true;
        _config.ShowTime = TimeSwitch.IsChecked == true;
        _config.HideFromCapture = HideSwitch.IsChecked == true;
        Changed(tiles: true);
    }

    private void Text_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_loading)
        {
            if (_tab == Tab.Start)
            {
                _config.StartText = TextBoxInput.Text;
            }
            else
            {
                _config.Text = TextBoxInput.Text;
            }

            Changed(tiles: true);
        }
    }

    private void Monitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && MonitorCombo.SelectedItem is ToastMonitor monitor)
        {
            Look.Monitor = monitor.Id;
            Changed();
        }
    }

    private void DesignList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DesignList.SelectedItem is not ToastDesignTile tile)
        {
            return;
        }

        _config.Design = tile.Design.Id;
        FitDuration(tile.Design);
        ShowTexts();
        ShowFields();
        _clock.Restart();
        Changed();
    }

    /// <summary>Mausrad über den Kacheln scrollt die Seite (die Liste selbst scrollt nicht).</summary>
    private void DesignList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }

    private void ShowTexts()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        MarginText.Text = $"{Look.Margin:0} px";
        DurationText.Text = string.Create(de, $"{Look.Duration:0.0} s");
        SizeText.Text = $"{Look.Size:0} %";
        TempoText.Text = string.Create(de, $"{Look.Tempo:0.0}×");
        OpacityText.Text = $"{Look.Opacity:0} %";
        MicMinutesText.Text = _config.MicMinutes < 1.5 ? "1 Minute" : $"{_config.MicMinutes:0} Minuten";
        ShowGifLength();
    }

    /// <summary>Nur zeigen, was das gewählte Design auch benutzt.</summary>
    private void ShowFields()
    {
        BoxCard.Visibility = _tab == Tab.Start ? Visibility.Visible : Visibility.Collapsed;
        if (_tab == Tab.Start)
        {
            TextCard.Visibility = ColorCard.Visibility = Visibility.Visible;
            SubPanel.Visibility = Visibility.Collapsed;
            return;
        }

        if (_tab == Tab.Mic)
        {
            TextCard.Visibility = Visibility.Collapsed;
            // Der Wolf ist immer gleich bunt, die Farbe hat dann nur das Symbol danach
            ColorCard.Visibility = _mic.Design == "mikrowolf" && !_config.MicSymbol ? Visibility.Collapsed : Visibility.Visible;
            return;
        }

        var design = ToastDesigns.Find(_config.Design);
        TextCard.Visibility = design.HasText ? Visibility.Visible : Visibility.Collapsed;
        SubPanel.Visibility = design.HasSub ? Visibility.Visible : Visibility.Collapsed;
        ColorCard.Visibility = design.Id == "miniwolf" || design.Gif is not null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- Eigene GIFs ----------

    /// <summary>Kacheln der eigenen GIFs hinter den eingebauten Designs, passend zu den Dateien.</summary>
    private void ShowGifTiles()
    {
        var gifs = ToastGifs.All();
        foreach (var tile in _tiles.Where(t => t.IsOwn && !gifs.Contains(t.Design.Gif!)).ToList())
        {
            RemoveTile(tile);
        }

        foreach (var gif in gifs.Where(g => _tiles.All(t => t.Design.Id != g.Id)))
        {
            _tiles.Add(new ToastDesignTile(ToastGifs.Design(gif)));
        }

        _tilesDirty = true;
    }

    private void RemoveTile(ToastDesignTile tile)
    {
        if (_hovered == tile)
        {
            _hovered = null;
        }

        _tiles.Remove(tile);
        tile.Renderer?.Dispose();
        tile.Renderer = null;
    }

    private async void Gif_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Eigenes GIF wählen", Filter = ToastGifImport.DialogFilter, Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            await AddGifsAsync(dialog.FileNames);
        }
    }

    private void Gif_DragOver(object sender, DragEventArgs e)
    {
        var ok = GifButton.IsEnabled && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (ok)
        {
            DesignCard.SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush");
        }
    }

    private void Gif_DragLeave(object sender, DragEventArgs e) => DesignCard.ClearValue(BorderBrushProperty);

    private async void Gif_Drop(object sender, DragEventArgs e)
    {
        DesignCard.ClearValue(BorderBrushProperty);
        e.Handled = true;
        if (GifButton.IsEnabled && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            await AddGifsAsync(files);
        }
    }

    /// <summary>GIFs übernehmen; das letzte wird gleich ausgewählt.</summary>
    private async Task AddGifsAsync(IReadOnlyList<string> files)
    {
        GifButton.IsEnabled = false;
        var errors = new List<string>();
        string? added = null;
        try
        {
            if (App.LocateFfmpeg() is not { } ffmpeg)
            {
                errors.Add("FFmpeg fehlt, ohne das kann Clippy keine GIFs lesen (Einstellungen → Programm).");
                return;
            }

            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                GifHint.Text = files.Count > 1 ? $"Übernehme GIF {i + 1} von {files.Count} …" : $"Übernehme „{Path.GetFileName(file)}“ …";
                try
                {
                    added = (await Task.Run(() => ToastGifImport.AddAsync(App.ProcessRunner, ffmpeg, file))).Id;
                }
                catch (InvalidDataException ex)
                {
                    errors.Add(ex.Message);
                }
                catch (Exception ex)
                {
                    Log.Error("Eigenes GIF übernehmen", ex);
                    errors.Add($"„{Path.GetFileName(file)}“ ließ sich nicht übernehmen: {ex.Message}");
                }
            }
        }
        finally
        {
            GifButton.IsEnabled = true;
            GifHint.Text = errors.Count > 0 ? string.Join(" ", errors) : GifHelp;
        }

        if (added is not null)
        {
            ShowGifTiles();
            DesignList.SelectedItem = _tiles.FirstOrDefault(t => t.Design.Id == added) ?? DesignList.SelectedItem;
            DesignList.UpdateLayout();
            (DesignList.ItemContainerGenerator.ContainerFromItem(DesignList.SelectedItem) as FrameworkElement)?.BringIntoView();
        }
    }

    private void GifRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ToastDesignTile { IsOwn: true } tile)
        {
            return;
        }

        try
        {
            ToastGifs.Delete(tile.Design.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ein Bild wird gerade noch gelesen: als gelöscht gilt es trotzdem, der Rest stört nicht
            Log.Error("Eigenes GIF löschen", ex);
        }

        if (DesignList.SelectedItem == tile)
        {
            DesignList.SelectedIndex = 0;
        }

        RemoveTile(tile);
    }

    /// <summary>Ein längeres GIF soll beim Auswählen einmal ganz durchlaufen; danach gilt wieder die alte Dauer.</summary>
    private void FitDuration(ToastDesign design)
    {
        var before = _durationBeforeGif ?? _config.Duration;
        // Aufrunden auf die 0,1-Schritte des Reglers
        var need = Math.Min(8, Math.Ceiling((design.Gif?.Length ?? 0) / _config.Tempo * 10 - 0.5) / 10);
        var longer = need > before;
        _config.Duration = longer ? need : before;
        _durationBeforeGif = longer ? before : null;
        if (_tab == Tab.Clip)
        {
            _loading = true;
            DurationSlider.Value = _config.Duration;
            _loading = false;
        }
    }

    private void ShowGifLength()
    {
        var design = ToastDesigns.Find(_config.Design);
        var run = (design.Gif?.Length ?? 0) / _config.Tempo;
        GifLengthText.Visibility = run > 0 && _tab == Tab.Clip ? Visibility.Visible : Visibility.Collapsed;
        if (run > 0)
        {
            var de = CultureInfo.GetCultureInfo("de-DE");
            var seconds = design.Seconds(_config);
            var runs = Math.Round(seconds / run);
            GifLengthText.Text = string.Create(de, $"Dein GIF ist {run:0.0} s lang und ") + (seconds < run - 0.001
                ? string.Create(de, $"wird nach {seconds:0.0} s ausgeblendet.")
                : runs < 2 ? "läuft einmal ganz durch." : string.Create(de, $"läuft {runs:0}× ganz durch ({seconds:0.0} s)."));
        }
    }

    // ---------- Farbe ----------

    private void ShowColors()
    {
        var look = Look;
        var auto = _tab switch { Tab.Mic => "Warn-Orange", Tab.Start => "Aufnahme-Rot", _ => "Passend zu Clippy" };
        FillColors(ColorList, auto, AccentColors.Choices, look.Color, look.Accent, hex => look.Color = hex, ShowColors);
    }

    /// <summary>Farbe des Kastens und der Schrift von „Recording: Spiel“.</summary>
    private void ShowBox()
    {
        FillColors(BoxColorList, "Wie im Design", BoxColors, _config.StartBoxColor, "#6D3BD6", hex =>
        {
            _config.StartBoxColor = hex;
            if (hex == ToastConfig.AutoColor)
            {
                _config.StartBoxOpacity = -1;
            }
            else if (_config.StartBoxOpacity <= 0 && ToastDesigns.StartBoxOpacity(_start.Design) == 0)
            {
                // Das Design hat von sich aus keinen Kasten, mit einer Farbe will man ihn sehen
                _config.StartBoxOpacity = 90;
            }

            ShowBoxOpacity();
        }, ShowBox);
        FillColors(TextColorList, "Automatisch", TextColors, _config.StartTextColor, TextColors[0], hex => _config.StartTextColor = hex, ShowBox);
        ShowBoxOpacity();
    }

    private static readonly string[] BoxColors = ["#000000", "#FFFFFF", "#2B2F3A", "#F0203A", "#6D3BD6", "#1B6FE0"];
    private static readonly string[] TextColors = ["#FFFFFF", "#1B1722", "#FF2F3F", "#FFD257", "#3DDC84", "#4AA8FF"];

    private void ShowBoxOpacity()
    {
        var percent = _config.StartBoxOpacity < 0 ? Math.Round(ToastDesigns.StartBoxOpacity(_start.Design) * 100) : _config.StartBoxOpacity;
        BoxOpacityText.Text = percent < 1 ? "ohne Kasten" : $"{percent:0} %";
        var before = _loading;
        _loading = true;
        BoxOpacitySlider.Value = percent;
        _loading = before;
    }

    private void BoxOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loading)
        {
            _config.StartBoxOpacity = BoxOpacitySlider.Value;
            ShowBoxOpacity();
            Changed(tiles: true);
        }
    }

    private void Dot_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _config.StartDot = DotSwitch.IsChecked == true;
            Changed(tiles: true);
        }
    }

    /// <summary>Farbauswahl: Knopf für „auto“, feste Farben, eigene Farbe per Farbkreis.</summary>
    /// <param name="show">Neu anzeigen mit den Werten von jetzt: Der Farbkreis geht erst kurz nach dem Klick daneben zu.</param>
    private void FillColors(Panel list, string autoName, IEnumerable<string> fixedColors, string current, string wheelStart, Action<string> set, Action show)
    {
        void Pick(string hex)
        {
            set(hex);
            show();
            Changed(tiles: true);
        }

        list.Children.Clear();
        var auto = current == ToastConfig.AutoColor;
        var match = new Button
        {
            Height = 36,
            Margin = new Thickness(0, 0, 10, 8),
            Content = autoName,
            Style = (Style)FindResource(auto ? "ChipButtonActive" : "ChipButton"),
        };
        match.Click += (_, _) => Pick(ToastConfig.AutoColor);
        list.Children.Add(match);

        var choices = fixedColors.ToList();
        if (!auto && !choices.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            choices.Add(current);
        }

        foreach (var hex in choices)
        {
            var selected = hex.Equals(current, StringComparison.OrdinalIgnoreCase);
            var swatch = new Border
            {
                Width = 36,
                Height = 36,
                Margin = new Thickness(0, 0, 8, 8),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                BorderBrush = selected ? (Brush)FindResource("AccentFillColorDefaultBrush") : new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(selected ? 4 : 1),
                CornerRadius = new CornerRadius(18),
                Cursor = Cursors.Hand,
                ToolTip = hex,
            };
            swatch.MouseLeftButtonUp += (_, _) => Pick(hex);
            list.Children.Add(swatch);
        }

        var custom = new Button
        {
            Height = 36,
            Margin = new Thickness(2, 0, 0, 8),
            Content = "Eigene …",
            Style = (Style)FindResource("ChipButton"),
        };
        // Mit Schwarz wäre der ganze Farbkreis schwarz
        custom.Click += (_, _) => OpenColorWheel?.Invoke(custom, auto || current == "#000000" ? wheelStart : current, hex =>
        {
            set(hex.ToUpperInvariant());
            Changed(tiles: true);
        }, show);
        list.Children.Add(custom);
    }

    // ---------- OBS ----------

    /// <summary>Klappt es beim nächsten Clip? Sonst sagen, was fehlt.</summary>
    private void ShowStatus()
    {
        if (!_config.Active)
        {
            _statusTimer.Stop();
            return;
        }

        if (IsVisible && !_statusTimer.IsEnabled)
        {
            _statusTimer.Start();
        }

        // Nimmt Clippy selbst auf, meldet sich die Aufnahme direkt, das Skript in OBS braucht es dann nicht
        var own = _config.Recording;
        var status = own ? Recording.OwnRecorder.Status().Audio : GameAudioStatus.Read(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClipManager", GameAudioStatus.FileName), DateTimeOffset.Now);
        var loaded = status.State is GameAudioState.Capturing or GameAudioState.NotCapturing;
        var (good, text, button) = (false, "", false);
        if (!ToastMini.IsAvailable)
        {
            text = "ClippyMini.exe fehlt im Programmordner. Installier Clippy bitte neu.";
        }
        else if (!ToastMini.IsRunning && _miniStarting)
        {
            text = "Das Mini-Programm startet …";
        }
        else if (!ToastMini.IsRunning)
        {
            text = "Das Mini-Programm läuft gerade nicht. Schalte es hier aus und wieder ein.";
        }
        else if (ToastMini.Load().Paused)
        {
            text = "Pausiert: Im Tray-Menü ist „Einblendung zeigen“ ausgeschaltet.";
        }
        else if (!_config.Enabled && !_config.StartEnabled && !_config.MicEnabled)
        {
            (good, text) = (true, "Läuft für die Aufnahme. Einblendungen sind alle aus.");
        }
        else if (loaded && status.CanSignal)
        {
            // Mit nur der Mikro-Warnung kommt es darauf an, was unten beim Mikro steht
            var mic = status.Mic is not (MicState.Unknown or MicState.None);
            (good, text) = _config.StartEnabled && !status.CanSignalStart ? (false, "OBS hat noch das alte Skript geladen. Starte OBS einmal neu, dann kommt auch „Recording: Spiel“.")
                : _config.Enabled ? (true, "Alles bereit. Beim nächsten Clip siehst du die Einblendung.")
                : _config.StartEnabled ? (true, "Alles bereit. Beim nächsten Spielstart siehst du die Einblendung.")
                : mic ? (true, "Alles bereit für die Mikro-Warnung.")
                : (false, "Die Mikro-Warnung geht so noch nicht, der Grund steht im Reiter „Mikro-Warnung“.");
        }
        else if (own)
        {
            text = "Die Aufnahme läuft gerade nicht. Schau unter „Aufnahme“ nach, was los ist.";
        }
        else
        {
            var root = ObsConfigWriter.DefaultConfigRoot;
            var script = ObsConfigWriter.GetScriptState(root, ObsScript, ObsScripts.DefaultTarget, ObsConfigReader.CurrentSelection(root).SceneCollectionFile);
            var running = ObsInstall.IsRunning();
            (good, text, button) = (script, running) switch
            {
                (ObsScriptState.Ready, true) => (false, "OBS hat noch das alte Skript geladen. Starte OBS einmal neu, dann geht es.", false),
                (ObsScriptState.Ready, false) => (true, "OBS ist gerade zu. Sobald es läuft, ist alles bereit.", false),
                (ObsScriptState.NoCollection, _) => (false, "OBS wurde nicht gefunden. Richte es zuerst unter „Aufnahme“ ein.", false),
                (_, true) => (false, "OBS muss Clippy noch Bescheid geben können. Mach OBS kurz zu, dann kannst du es hier eintragen.", false),
                _ => (false, "OBS muss Clippy noch Bescheid geben können. Dafür kommt ein kleines Skript in deine OBS-Szenensammlung (vorher wird eine Kopie davon gemacht).", true),
            };
        }

        StatusDot.Fill = new SolidColorBrush(good ? Color.FromRgb(0x3F, 0xD0, 0x7A) : Color.FromRgb(0xFF, 0xB4, 0x54));
        if (StatusText.Text != text)
        {
            StatusText.Text = text;
        }

        ObsButton.Visibility = button ? Visibility.Visible : Visibility.Collapsed;
        ShowMicStatus(loaded, status.Mic, own);
    }

    /// <summary>Hört OBS das Mikro gerade? So sieht man gleich, ob die Warnung überhaupt funktionieren kann.</summary>
    private void ShowMicStatus(bool loaded, MicState mic, bool own)
    {
        var (good, text) = own ? (loaded, mic) switch
        {
            (false, _) => (false, "Sobald die Aufnahme läuft, siehst du hier, ob dein Mikro ankommt."),
            (_, MicState.Ok) => (true, "Clippy hört dein Mikro."),
            (_, MicState.Silent) => (false, "Vom Mikro kommt gerade nichts an."),
            (_, MicState.None) => (false, "In der Aufnahme ist kein Mikro eingerichtet, deshalb gibt es nichts zu warnen."),
            _ => (true, "Sobald ein Spiel läuft, siehst du hier, ob dein Mikro ankommt."),
        } : (loaded, mic) switch
        {
            (false, _) => (true, "Sobald OBS läuft, siehst du hier, ob dein Mikro ankommt."),
            (_, MicState.Idle) => (true, "Sobald OBS aufnimmt oder der Replaypuffer läuft, siehst du hier, ob dein Mikro ankommt."),
            (_, MicState.Ok) => (true, "OBS hört dein Mikro."),
            (_, MicState.Silent) => (false, "Vom Mikro kommt gerade nichts in OBS an."),
            (_, MicState.None) => (false, "In OBS ist kein Mikro eingerichtet, deshalb gibt es nichts zu warnen."),
            _ => (false, "Das Skript in OBS kann das noch nicht. Starte OBS einmal neu. Bleibt das hier danach stehen, passt deine OBS-Version nicht."),
        };
        MicDot.Fill = new SolidColorBrush(good ? Color.FromRgb(0x3F, 0xD0, 0x7A) : Color.FromRgb(0xFF, 0xB4, 0x54));
        if (MicText.Text != text)
        {
            MicText.Text = text;
        }
    }

    private async void ObsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!ObsInstall.IsRunning())
            {
                ObsScripts.Sync(Path.Combine(App.AppDirectory, "obs"), ObsScripts.DefaultTarget);
                var root = ObsConfigWriter.DefaultConfigRoot;
                if (!ObsConfigWriter.EnsureScript(root, ObsScript, ObsScripts.DefaultTarget, ObsConfigReader.CurrentSelection(root).SceneCollectionFile))
                {
                    throw new IOException("Die Szenensammlung von OBS wurde nicht gefunden.");
                }
            }

            ShowStatus();
        }
        catch (Exception ex)
        {
            Log.Error("Einblendung in OBS eintragen", ex);
            await Dialogs.ErrorAsync($"Das Skript konnte nicht in OBS eingetragen werden:\n{ex.Message}");
        }
    }

    private void Test_Click(object sender, RoutedEventArgs e) => RunTest(TestButton, _tab switch
    {
        Tab.Mic => ToastMini.TestMicAsync,
        Tab.Start => () => ToastMini.TestStartAsync(_clipGame),
        _ => () => ToastMini.TestAsync(_clipGame, _clipPath),
    });

    private async void RunTest(Button button, Func<Task<bool>> test)
    {
        if (!ToastMini.IsAvailable)
        {
            await Dialogs.ErrorAsync("ClippyMini.exe fehlt im Programmordner. Installier Clippy bitte neu.");
            return;
        }

        button.IsEnabled = false;
        try
        {
            Flush();
            if (!await test())
            {
                await Dialogs.ErrorAsync("Das Mini-Programm hat nicht geantwortet. Versuch es bitte noch einmal.");
            }
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    // ---------- Vorschau ----------

    private void StartPreview()
    {
        if (_running)
        {
            return;
        }

        try
        {
            _graphics = new ToastGraphics();
            using var stream = typeof(ToastRenderer).Assembly.GetManifestResourceStream("wolf.png")!;
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            _wolf = new ToastImage(data);
        }
        catch (Exception ex)
        {
            Log.Error("Vorschau der Einblendung", ex);
            _graphics?.Dispose();
            _graphics = null;
            return;
        }

        _running = true;
        _stageDirty = _tilesDirty = true;
        _clock.Restart();
        CompositionTarget.Rendering += OnRendering;
        ShowStatus();
        _ = LoadNewestClipAsync();
    }

    private void StopPreview()
    {
        _statusTimer.Stop();
        if (_saveTimer.IsEnabled)
        {
            Flush();
        }

        if (!_running)
        {
            return;
        }

        _running = false;
        CompositionTarget.Rendering -= OnRendering;
        _hovered = null;
        foreach (var tile in _tiles.Concat(_micTiles).Concat(_startTiles))
        {
            tile.Renderer?.Dispose();
            tile.Renderer = null;
        }

        _stage?.Dispose();
        _stage = null;
        _shot?.Dispose();
        _shot = null;
        _wolf?.Dispose();
        _wolf = null;
        _graphics?.Dispose();
        _graphics = null;
    }

    /// <summary>Neuester Clip als Hintergrund der Vorschau, für das Design „Vorschaubild“ und für den Test.</summary>
    private async Task LoadNewestClipAsync()
    {
        try
        {
            var settings = App.Settings;
            var export = App.ExportFolder;
            var newest = await Task.Run(() => ClipScanner.Scan(settings.ClipFolders.ToList(), export, settings.ScanSubfolders)
                .OrderByDescending(c => c.RecordedLocal).FirstOrDefault());
            if (newest is null || App.LocateFfmpeg() is not { } ffmpeg)
            {
                return;
            }

            TimeSpan? duration = App.Db.GetDurations().TryGetValue(newest.Path, out var known) ? known : null;
            var picture = await App.Thumbnails.GetOrCreateAsync(ffmpeg.Ffmpeg, newest, duration);
            _clipPath = newest.Path;
            _clipGame = ClipGames.Of(newest, App.Db.GetGames()) is { Length: > 0 } game ? ClipGames.Pretty(game) : "";
            if (!_running || picture is null)
            {
                return;
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(picture);
            image.EndInit();
            image.Freeze();
            StageBack.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(StageBack, BitmapScalingMode.HighQuality);

            var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var data = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
            pixels.CopyPixels(data, pixels.PixelWidth * 4, 0);
            var old = _shot;
            _shot = new ToastImage(data, pixels.PixelWidth, pixels.PixelHeight);
            RenderStage();
            RenderTiles();
            old?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Neuester Clip für die Vorschau der Einblendung", ex);
        }
    }

    private ToastScene Scene(ToastConfig look)
    {
        var (a, b) = look.Colors();
        var game = _clipGame.Length > 0 ? _clipGame : "Dein Spiel";
        var start = ToastDesigns.Start.Any(d => d.Id == look.Design);
        return new ToastScene(a, b, look.DisplayText, start ? game : _config.SubLine(game, DateTime.Now), _wolf, _shot, "0:30", 0, 0);
    }

    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>Der kleine Monitor in echten Pixeln.</summary>
    private ToastRect StageRect => new(0, 0, Math.Max(1, Math.Round(StageContent.ActualWidth * Dpi)), Math.Max(1, Math.Round(StageContent.ActualHeight * Dpi)));

    private void Stage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            // Seitenverhältnis wie der Hauptmonitor (auch Ultrawide)
            var ratio = Math.Clamp(SystemParameters.PrimaryScreenHeight / Math.Max(1, SystemParameters.PrimaryScreenWidth), 0.25, 0.8);
            Stage.Height = Math.Round(e.NewSize.Width * ratio);
        }

        _stageDirty = true;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        try
        {
            if (_tilesDirty)
            {
                RenderTiles();
            }

            if (_stageDirty)
            {
                RenderStage();
            }

            if (_stage is not null && _stageBitmap is not null)
            {
                // Beim Ziehen steht sie still, sonst läuft sie in Schleife
                var t = _clock.Elapsed.TotalSeconds;
                if (_drag is null && t > _stage.Seconds + LoopPause)
                {
                    _clock.Restart();
                    t = 0;
                }

                Show(_stage, _stageBitmap, _drag is null ? t : Rest(_stage.Design, _stage.Seconds * Look.Tempo) / Look.Tempo);
            }

            if (_hovered is { Renderer: { } renderer, Picture: { } picture })
            {
                Show(renderer, picture, _tileClock.Elapsed.TotalSeconds % (renderer.Seconds + 0.5));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Vorschau der Einblendung zeichnen", ex);
            StopPreview();
        }
    }

    /// <summary>Zeitpunkt, an dem das Design ganz zu sehen ist.</summary>
    private static double Rest(ToastDesign design, double duration) =>
        design.Gif is not null ? duration * 0.4 : Math.Min(design.StillFrom > 100 ? 1.4 : design.StillFrom + 0.05, duration * 0.6);

    private static void Show(ToastRenderer renderer, WriteableBitmap bitmap, double seconds)
    {
        if (renderer.Draw(seconds))
        {
            var c = renderer.Canvas;
            bitmap.WritePixels(new Int32Rect(0, 0, c.Width, c.Height), c.Pixels, c.Stride * c.Height, c.Stride);
        }
    }

    private void RenderStage()
    {
        _stageDirty = false;
        if (!_running || StageContent.ActualWidth < 10)
        {
            return;
        }

        var config = Shown;
        var layout = ToastLayout.Compute(config, ToastDesigns.Find(config.Design), StageRect);
        _stage?.Dispose();
        _stage = new ToastRenderer(config, layout, Scene(config));
        var c = _stage.Canvas;
        if (_stageBitmap is null || _stageBitmap.PixelWidth != c.Width || _stageBitmap.PixelHeight != c.Height)
        {
            _stageBitmap = new WriteableBitmap(c.Width, c.Height, 96, 96, PixelFormats.Pbgra32, null);
            StageImage.Source = _stageBitmap;
        }

        var dpi = Dpi;
        StageImage.Width = c.Width / dpi;
        StageImage.Height = c.Height / dpi;
        Canvas.SetLeft(StageImage, layout.Window.X / dpi);
        Canvas.SetTop(StageImage, layout.Window.Y / dpi);
    }

    private void RenderTiles()
    {
        _tilesDirty = false;
        if (!_running)
        {
            return;
        }

        var dpi = Dpi;
        var monitor = new ToastRect(0, 0, Math.Round(TileWidth * dpi), Math.Round(TileHeight * dpi));
        foreach (var tile in _tiles.Concat(_micTiles).Concat(_startTiles))
        {
            var d = tile.Design;
            var scale = Math.Min(Math.Min(monitor.W * 0.88 / d.Width, monitor.H * 0.84 / d.Height), 0.72 * dpi);
            var mic = _micTiles.Contains(tile);
            var start = _startTiles.Contains(tile);
            var config = mic ? _config.ForMic(d.Id) : start ? _config.ForStart() : _config.Clamped();
            config.Design = d.Id;
            (config.X, config.Y, config.Margin) = (d.Edge ? 1 : 0.5, 0.5, 0);
            (config.Duration, config.Tempo, config.Opacity) = (mic ? 3.6 : start ? 3.4 : Math.Clamp(d.Gif?.Length ?? 0, 2.8, 8), 1, 100);
            config.Size = scale / Math.Min(monitor.W / 1920, monitor.H / 1080) * 100;
            tile.Renderer?.Dispose();
            tile.Renderer = new ToastRenderer(config, ToastLayout.Compute(config, d, monitor) with { Window = monitor }, Scene(config));
            tile.Picture ??= new WriteableBitmap((int)monitor.W, (int)monitor.H, 96, 96, PixelFormats.Pbgra32, null);
            if (tile.Picture.PixelWidth != (int)monitor.W)
            {
                tile.Picture = new WriteableBitmap((int)monitor.W, (int)monitor.H, 96, 96, PixelFormats.Pbgra32, null);
            }

            Show(tile.Renderer, tile.Picture, Rest(d, tile.Renderer.Seconds));
        }
    }

    private void Tile_MouseEnter(object sender, MouseEventArgs e)
    {
        _hovered = (sender as FrameworkElement)?.DataContext as ToastDesignTile;
        _tileClock.Restart();
    }

    private void Tile_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_hovered is { Renderer: { } renderer, Picture: { } picture } tile)
        {
            Show(renderer, picture, Rest(tile.Design, renderer.Seconds));
        }

        _hovered = null;
    }

    // ---------- Ziehen ----------

    private Point StagePoint(MouseEventArgs e)
    {
        var p = e.GetPosition(StageContent);
        return new Point(p.X * Dpi, p.Y * Dpi);
    }

    private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var box = ToastLayout.Compute(Look, ToastDesigns.Find(Look.Design), StageRect).Box;
        var at = StagePoint(e);
        var inside = at.X >= box.X && at.X <= box.Right && at.Y >= box.Y && at.Y <= box.Bottom;
        // Daneben geklickt: Einblendung springt mit der Mitte unter die Maus
        _drag = inside ? new Vector(at.X - box.X, at.Y - box.Y) : new Vector(box.W / 2, box.H / 2);
        Stage.CaptureMouse();
        MoveTo(at);
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drag is not null)
        {
            MoveTo(StagePoint(e));
        }
    }

    private void MoveTo(Point at)
    {
        if (_drag is { } grab)
        {
            (Look.X, Look.Y) = ToastLayout.FromPosition(Look, ToastDesigns.Find(Look.Design), StageRect, at.X - grab.X, at.Y - grab.Y);
            Changed();
        }
    }

    private void Stage_MouseUp(object sender, MouseButtonEventArgs e) => Stage.ReleaseMouseCapture();

    private void Stage_LostCapture(object sender, MouseEventArgs e)
    {
        if (_drag is not null)
        {
            _drag = null;
            _clock.Restart();
        }
    }
}

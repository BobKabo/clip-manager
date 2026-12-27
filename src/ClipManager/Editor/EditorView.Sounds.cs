using ClipManager.Core.Toast;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClipManager.Core;
using ClipManager.Core.Settings;
using ClipManager.Core.Editing;
using ClipManager.Core.Media;

namespace ClipManager.Editor;

/// <summary>
/// Eigene Sounds als Objekte (Kev, 13.12.2026): mp3, wav, Ton aus Videos … in der Objekt-Spur. Linksklick auf den
/// Balken öffnet eine kleine Karte (wie beim Zoom) mit Lautstärke, Ein-/Ausblenden, Wiederholen und
/// „Clip-Ton leiser“; Rechtsklick = Bearbeiten / Löschen. Abgespielt wird über den TrackPlayer, exportiert per FFmpeg.
/// </summary>
public partial class EditorView
{
    private string? _soundCardFor;
    private bool _soundCardQueued;
    private readonly HashSet<string> _soundPeaksPending = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ordner für die WAV-Kopien der eingefügten Sounds.</summary>
    private static string OverlaySoundFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.DataFolder, "Objekt-Sounds");

    private void InitSounds()
    {
        TimelineView.Rendered += (_, _) => QueuePositionSoundCard();
        ZoomCardLayer.SizeChanged += (_, _) => QueuePositionSoundCard();
        SoundCard.SizeChanged += (_, _) => QueuePositionSoundCard();

        // Klick woanders (nicht in die Karte, nicht in die Zeitleiste) = Karte zu, wie beim Zoom.
        PreviewMouseDown += (_, _) =>
        {
            if (SoundCard.Visibility == Visibility.Visible && !SoundCard.IsMouseOver && !TimelineView.IsMouseOver)
            {
                CloseSoundCard();
            }
        };

        // Sound- oder Bilddatei ins Editor-Fenster ziehen = an der Stelle des Abspielkopfs einfügen.
        AllowDrop = true;
        PreviewDragOver += (_, e) =>
        {
            if (_ownDrag)
            {
                // Eigenes Bild/GIF auf dem Weg nach Discord: hier nicht einfügen
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }

            if (Features.Overlays && DroppedFile(e) is { } file && (OverlaySounds.IsSupported(file) || OverlayImages.IsSupported(file)))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        };
        PreviewDrop += (_, e) =>
        {
            if (_ownDrag)
            {
                e.Handled = true;
                return;
            }

            if (!Features.Overlays || DroppedFile(e) is not { } file)
            {
                return;
            }

            if (OverlayImages.IsSupported(file))
            {
                e.Handled = true;
                AddImageFromFile(file);
            }
            else if (OverlaySounds.IsSupported(file))
            {
                e.Handled = true;
                _ = AddSoundAsync(null, null, file);
            }
        };
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files ? files[0] : null;

    private void AddSound_Click(object sender, RoutedEventArgs e) => _ = AddSoundAsync(null, null);

    /// <summary>Bild aus einer gezogenen Datei einfügen (Kopie wie beim Datei-Dialog).</summary>
    private void AddImageFromFile(string file)
    {
        try
        {
            _pendingImage = OverlayImages.Import(file, OverlayImageFolder);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Error($"Bild \"{file}\" konnte nicht übernommen werden", ex);
            _ = Dialogs.ErrorAsync(L.F($"Das Bild konnte nicht geladen werden: {ex.Message}"));
            return;
        }

        AddOverlay(OverlayKind.Image);
    }

    /// <summary>
    /// Sound einfügen: Datei wählen (oder gezogene Datei), als WAV-Kopie umwandeln, ab dem Abspielkopf
    /// (oder im markierten Bereich) so lang wie der Sound, höchstens bis zum Clip-Ende.
    /// </summary>
    private async Task AddSoundAsync(TimeSpan? from, TimeSpan? to, string? file = null)
    {
        CloseTools();
        if (_timeline == null)
        {
            return;
        }

        if (file == null)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = L.T("Sound einfügen"), Filter = OverlaySounds.DialogFilter };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            file = dialog.FileName;
        }

        if (App.LocateFfmpeg() is not { } ffmpeg)
        {
            return;
        }

        EndPenMode();
        SetPlaying(false);
        var timeline = _timeline;
        var start = (from ?? Position).TotalSeconds;
        string wav;
        double seconds;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            (wav, seconds) = await Task.Run(() => OverlaySounds.ImportAsync(App.ProcessRunner, ffmpeg.Ffmpeg, file, OverlaySoundFolder));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Log.Error($"Sound \"{file}\" konnte nicht eingefügt werden", ex);
            Mouse.OverrideCursor = null;
            await Dialogs.ErrorAsync(L.F($"Der Sound konnte nicht geladen werden: {ex.Message}"));
            return;
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }

        if (!ReferenceEquals(timeline, _timeline))
        {
            return; // Inzwischen anderer Clip
        }

        var duration = timeline.Duration.TotalSeconds;
        if (start >= duration - 0.2)
        {
            start = 0;
        }

        var end = Math.Min(duration, start + seconds);
        if (to is { } until && until.TotalSeconds > start + 0.2)
        {
            end = Math.Min(end, until.TotalSeconds);
        }

        var item = new OverlayItem
        {
            Kind = OverlayKind.Sound,
            Start = start,
            End = end,
            SoundPath = wav,
            SoundName = System.IO.Path.GetFileName(file),
            SoundLength = seconds,
            Color = EditorColors.Sound,
            W = 0.2,
            H = 0.2,
        };
        var added = timeline.AddOverlay(item);
        LoadSoundPeaks(added);
        SetShowObjects(true, persist: true);
        SelectOverlay(added.Id);
        OpenSoundCard(added.Id);
    }

    /// <summary>Wellenform eines Sounds im Hintergrund lesen (einmal pro Datei), danach zeichnet die Zeitleiste sie.</summary>
    private void LoadSoundPeaks(OverlayItem item)
    {
        if (item.SoundPath is not { } path || TimelineControl.SoundPeaks.ContainsKey(path) || !_soundPeaksPending.Add(path))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                if (!System.IO.File.Exists(path))
                {
                    return null;
                }

                var seconds = OverlaySounds.WavSeconds(path) ?? 0;
                return Waveform.ReadPeaks(path, (int)Math.Clamp(seconds * TimelineControl.SoundPeakRate, 1, 200_000));
            }
            catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
            {
                Log.Error($"Wellenform von \"{path}\" konnte nicht gelesen werden", ex);
                return null;
            }
        }).ContinueWith(
            t =>
            {
                if (t.Status == TaskStatus.RanToCompletion && t.Result is { } peaks)
                {
                    TimelineControl.SoundPeaks[path] = peaks;
                    TimelineView.InvalidateVisual();
                }
            },
            TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---------- Karte ----------

    private void OpenSoundCard(string id)
    {
        if (_timeline?.FindOverlay(id) is not { IsSound: true })
        {
            return;
        }

        _soundCardFor = id;
        YieldGif();
        BuildSoundCard();
        SoundCard.Visibility = Visibility.Visible;
        PositionSoundCard();
    }

    private void CloseSoundCard()
    {
        _soundCardFor = null;
        SoundCard.Visibility = Visibility.Collapsed;
    }

    /// <summary>Nach jeder Auswahl-Änderung: Karte zu, wenn ein anderes Objekt (oder keins) gewählt ist.</summary>
    private void SyncSoundCard()
    {
        if (_soundCardFor != null && (_selectedOverlay != _soundCardFor || _timeline?.FindOverlay(_soundCardFor) == null))
        {
            CloseSoundCard();
        }
    }

    private void SoundClose_Click(object sender, RoutedEventArgs e)
    {
        SelectOverlay(null);
        CloseSoundCard();
    }

    private void SoundDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_soundCardFor is { } id)
        {
            _timeline?.RemoveOverlay(id);
            SelectOverlay(null);
            CloseSoundCard();
        }
    }

    private void BuildSoundCard()
    {
        SoundCardPanel.Children.Clear();
        if (_soundCardFor is not { } id || _timeline?.FindOverlay(id) is not { } item)
        {
            return;
        }

        SoundCardTitle.Text = item.Label;
        SoundCardInfo.Text = L.F($"Länge {TimeText.Format(TimeSpan.FromSeconds(item.SoundLength))}")
            + (item.SoundOffset > 0.05 ? L.F($" · ab {TimeText.Format(TimeSpan.FromSeconds(item.SoundOffset))}") : "");
        if (item.SoundPath == null || !System.IO.File.Exists(item.SoundPath))
        {
            SoundCardPanel.Children.Add(new TextBlock
            {
                Text = L.T("Die Sound-Datei fehlt, der Sound ist stumm."),
                Foreground = EditorColors.Brush(App.Colors.Danger),
                Margin = new Thickness(0, 0, 0, 8),
            });
        }

        static string Percent(double v) => $"{Math.Round(v * 100):0} %";
        static string Seconds(double v) => $"{v:0.0} s";
        AddSoundSlider(L.T("Lautstärke"), 0, OverlayItem.MaxSoundVolume, item.Volume, Percent, (o, v) => o.Volume = v, id);
        AddSoundSlider(L.T("Einblenden"), 0, OverlayItem.MaxSoundFade, item.FadeIn, Seconds, (o, v) => o.FadeIn = Math.Round(v, 1), id);
        AddSoundSlider(L.T("Ausblenden"), 0, OverlayItem.MaxSoundFade, item.FadeOut, Seconds, (o, v) => o.FadeOut = Math.Round(v, 1), id);

        var duck = new CheckBox
        {
            Content = L.T("Clip-Ton leiser, solange er läuft"),
            IsChecked = item.DuckClip,
            Focusable = false,
            Margin = new Thickness(0, 6, 0, 0),
            ToolTip = L.T("Für Musik: die Tonspuren des Clips werden um 12 dB leiser, mit weichem Übergang"),
        };
        duck.Click += (_, _) => _timeline?.UpdateOverlay(id, o => o.DuckClip = duck.IsChecked == true);
        SoundCardPanel.Children.Add(duck);

        var loop = new CheckBox
        {
            Content = L.T("Wiederholen"),
            IsChecked = item.Loop,
            Focusable = false,
            Margin = new Thickness(0, 2, 0, 0),
            ToolTip = L.T("Am Ende von vorne anfangen. Dann kann der Balken länger sein als der Sound"),
        };
        loop.Click += (_, _) =>
        {
            _timeline?.UpdateOverlay(id, o => o.Loop = loop.IsChecked == true);
            BuildSoundCard();
        };
        SoundCardPanel.Children.Add(loop);

        var keepSpeed = new CheckBox
        {
            Content = L.T("Zeitlupe / Zeitraffer ignorieren"),
            IsChecked = item.KeepSpeed,
            Focusable = false,
            Margin = new Thickness(0, 2, 0, 0),
            ToolTip = L.T("Der Sound läuft immer normal schnell, auch wenn der Clip an der Stelle langsamer oder schneller ist"),
        };
        keepSpeed.Click += (_, _) => _timeline?.UpdateOverlay(id, o => o.KeepSpeed = keepSpeed.IsChecked == true);
        SoundCardPanel.Children.Add(keepSpeed);

        var listen = new Wpf.Ui.Controls.Button
        {
            Content = L.T("Anhören"),
            Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.Play24, FontSize = 14 },
            Style = (Style)FindResource("EditorSmallUiButton"),
            Margin = new Thickness(0, 12, 0, 4),
            ToolTip = L.T("Ab dem Anfang des Sounds abspielen"),
        };
        listen.Click += (_, _) =>
        {
            if (_timeline?.FindOverlay(id) is { } current)
            {
                Seek(TimeSpan.FromSeconds(current.Start));
                SetPlaying(true);
            }
        };
        SoundCardPanel.Children.Add(listen);
    }

    private void AddSoundSlider(string label, double min, double max, double value, Func<double, string> format, Action<OverlayItem, double> apply, string id)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var name = new TextBlock { Text = label, Width = 92, VerticalAlignment = VerticalAlignment.Center };
        var shown = new TextBlock { Text = format(value), Width = 50, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = EditorColors.Brush(App.Colors.Muted) };
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(shown, Dock.Right);
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            VerticalAlignment = VerticalAlignment.Center,
            IsMoveToPointEnabled = true,
            Focusable = false,
            Margin = new Thickness(0, 0, 8, 0),
        };
        slider.PreviewMouseLeftButtonDown += (_, _) => _timeline?.BeginChange();
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = format(e.NewValue);
            _timeline?.UpdateOverlay(id, o => apply(o, e.NewValue), recordUndo: false);
        };
        row.Children.Add(name);
        row.Children.Add(shown);
        row.Children.Add(slider);
        SoundCardPanel.Children.Add(row);
    }

    private void QueuePositionSoundCard()
    {
        if (_soundCardQueued || SoundCard.Visibility != Visibility.Visible)
        {
            return;
        }

        _soundCardQueued = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _soundCardQueued = false;
            PositionSoundCard();
        }), System.Windows.Threading.DispatcherPriority.Render);
    }

    /// <summary>Karte über die Zeitleiste legen, mittig über dem Sound-Balken (im Fenster gehalten).</summary>
    private void PositionSoundCard()
    {
        if (SoundCard.Visibility != Visibility.Visible || _soundCardFor is not { } id)
        {
            return;
        }

        if (!TimelineView.IsVisible || TimelineView.OverlayBarBounds(id) is not { } bar)
        {
            CloseSoundCard(); // Ton-/Zoom-Modus: Balken nicht zu sehen
            return;
        }

        var w = SoundCard.ActualWidth;
        var h = SoundCard.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            SoundCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            w = SoundCard.DesiredSize.Width;
            h = SoundCard.DesiredSize.Height;
        }

        GeneralTransform toLayer;
        try
        {
            toLayer = TimelineView.TransformToVisual(ZoomCardLayer);
        }
        catch (InvalidOperationException)
        {
            return; // gerade umgehängt (Vollbild)
        }

        var barTop = toLayer.Transform(bar.TopLeft);
        var center = toLayer.Transform(new Point(bar.Left + bar.Width / 2, 0)).X;
        var timelineTop = toLayer.Transform(new Point(0, 0)).Y;
        var top = Math.Max(0, Math.Min(barTop.Y, timelineTop) - h - 6);
        var left = Math.Clamp(center - w / 2, 8, Math.Max(8, ZoomCardLayer.ActualWidth - w - 8));
        Canvas.SetLeft(SoundCard, Math.Round(left));
        Canvas.SetTop(SoundCard, Math.Round(top));
    }
}

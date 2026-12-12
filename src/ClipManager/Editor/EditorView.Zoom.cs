using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ClipManager.Core;
using ClipManager.Core.Editing;

namespace ClipManager.Editor;

/// <summary>
/// Zoom-Effekt im Editor: Keyframes („Rauten“) in der Zoom-Spur, Ausschnitt im Video als Rahmen ziehen,
/// Vorschau zoomt das Bild (samt Objekten) genau wie der Export (gleiche Kurve aus <see cref="ZoomPath"/>).
/// </summary>
public partial class EditorView
{
    private enum ZoomDrag
    {
        None,
        Move,
        Resize,
    }

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private bool _showZoom;
    private string? _selectedZoom;
    private bool _zoomEditing;
    private bool _zoomPanelUpdating;
    private ZoomDrag _zoomDrag;
    private Point _zoomDragStart;
    private ZoomKey? _zoomDragOrig;
    private bool _zoomMoved;
    private bool _zoomTransformed;

    // Erweiterter Zoom: Punkt, der gerade gezogen wird (über seine Zeit), Rahmen fürs Verfolgen, laufende Verfolgung
    private double? _zoomPointTime;
    private bool _zoomPickBox;
    private Point? _zoomBoxStart;
    private CancellationTokenSource? _zoomTrackCts;
    private string? _zoomTrackStatus;

    private void InitZoom()
    {
        TimelineView.ZoomPressed += (_, id) => SelectZoom(id, seek: id != null);
        TimelineView.ZoomMenuRequested += (_, id) => ShowZoomMenu(id);
        TimelineView.ZoomAddRequested += (_, at) => ShowZoomAddMenu(at);
        TimelineView.Rendered += (_, _) => QueuePositionZoomCard();
        ZoomCardLayer.SizeChanged += (_, _) => QueuePositionZoomCard();
        ZoomCard.SizeChanged += (_, _) => QueuePositionZoomCard();
        VideoFrame.SizeChanged += (_, _) => UpdateZoomVisuals();
        UpdateZoomPanel();
    }

    /// <summary>Neuer Clip: Auswahl weg.</summary>
    private void ResetZoomUi()
    {
        _zoomTrackCts?.Cancel();
        _zoomPickBox = false;
        _zoomTrackStatus = null;
        _selectedZoom = null;
        _zoomEditing = false;
        TimelineView.SelectedZoom = null;
        UpdateZoomPanel();
        UpdateZoomVisuals();
    }

    private void ZoomMode_Click(object sender, RoutedEventArgs e)
    {
        if (_showZoom)
        {
            return;
        }

        SetShowObjects(false, persist: false);
        SetShowZoom(true);
    }

    private void SetShowZoom(bool on)
    {
        if (_showZoom == on)
        {
            return;
        }

        _showZoom = on;
        TimelineView.ShowZoom = on;
        ZoomPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ZoomModeButton.Appearance = on ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
        if (on)
        {
            TrackHeaders.Visibility = Visibility.Collapsed;
            LayerArea.Visibility = Visibility.Collapsed;
            ObjectsZoomCheck.Visibility = Visibility.Collapsed;
            AudioModeButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary;
            ObjectsModeButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary;
            SelectOverlay(null);
        }
        else
        {
            _zoomEditing = false;
        }

        UpdateTracksHint();
        UpdateZoomPanel();
        UpdateZoomVisuals();
    }

    private ZoomKey? SelectedZoomKey => _selectedZoom != null ? _timeline?.FindZoom(_selectedZoom) : null;

    private void SelectZoom(string? id, bool seek = false)
    {
        _selectedZoom = id;
        TimelineView.SelectedZoom = id;
        if (id != null)
        {
            _zoomEditing = true;
            SetPlaying(false);
            if (seek && _timeline?.FindZoom(id) is { } key)
            {
                Seek(TimeSpan.FromSeconds(key.Time));
            }
        }
        else
        {
            _zoomEditing = false;
        }

        UpdateZoomPanel();
        UpdateZoomVisuals();
    }

    private void StopZoomEditing()
    {
        if (_zoomPickBox)
        {
            _zoomPickBox = false;
            ZoomEditCanvas.Cursor = null;
        }

        if (_zoomEditing)
        {
            _zoomEditing = false;
            UpdateZoomPanel();
            UpdateZoomVisuals();
        }
    }

    /// <summary>Zeitleiste geändert (auch Rückgängig): Auswahl prüfen, Anzeige auffrischen.</summary>
    private void OnZoomsChanged()
    {
        if (_showObjects && !_showZoom)
        {
            ObjectsZoomCheck.Visibility = _timeline?.Zooms.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_selectedZoom != null && SelectedZoomKey == null)
        {
            _selectedZoom = null;
            _zoomEditing = false;
            TimelineView.SelectedZoom = null;
        }

        UpdateZoomPanel();
        UpdateZoomVisuals();
    }

    // ---------- Einstellungs-Karte (unter der Raute) ----------

    private void UpdateZoomPanel()
    {
        var key = _showZoom ? SelectedZoomKey : null;
        ZoomCard.Visibility = key != null ? Visibility.Visible : Visibility.Collapsed;
        if (key == null || _timeline == null)
        {
            return;
        }

        _zoomPanelUpdating = true;
        try
        {
            var index = _timeline.Zooms.ToList().FindIndex(z => z.Id == key.Id) + 1;
            ZoomKeyTitle.Text = $"Zoom {index} von {_timeline.Zooms.Count} · {ZoomTimeLabel(key.Time)}";
            ZoomStrengthSlider.Value = key.Zoom;
            ZoomStrengthText.Text = key.Zoom.ToString("0.0", German) + "×";
            ZoomTransitionSlider.Value = key.Transition;
            ZoomTransitionSlider.IsEnabled = key.Motion != ZoomMotion.Cut;
            ZoomTransitionText.Text = key.Motion == ZoomMotion.Cut ? "sofort" : key.Transition.ToString("0.0", German) + " s";
            ZoomSmoothButton.Appearance = Look(key.Motion == ZoomMotion.Smooth);
            ZoomLinearButton.Appearance = Look(key.Motion == ZoomMotion.Linear);
            ZoomCutButton.Appearance = Look(key.Motion == ZoomMotion.Cut);
            ZoomEditButton.Content = _zoomEditing ? "Ergebnis ansehen" : key.Advanced ? "Punkte setzen" : "Ausschnitt ändern";
            ZoomEditButton.ToolTip = _zoomEditing
                ? "Rahmen ausblenden und zeigen, wie es im Export aussieht"
                : key.Advanced
                ? "Ganzes Bild mit Pfad zeigen: Klick ins Bild = Punkt zur aktuellen Zeit"
                : "Ganzes Bild mit Rahmen zeigen: Rahmen ziehen = verschieben, Ecke = Größe";

            // Erweitert
            ZoomAdvancedCheck.IsChecked = key.Advanced;
            ZoomAdvancedPanel.Visibility = key.Advanced ? Visibility.Visible : Visibility.Collapsed;
            if (key.Advanced)
            {
                ZoomKeyTitle.Text += $" · {key.Points.Count} Punkte";
                ZoomSmoothSlider.Value = key.Smooth;
                ZoomSmoothText.Text = key.Smooth < 0.01 ? "aus" : $"{key.Smooth * 100:0} %";
                ZoomRampOutSlider.Value = key.RampOut;
                ZoomRampOutText.Text = key.RampOut < 0.05 ? "bleibt" : key.RampOut.ToString("0.0", German) + " s";
                ZoomTrackButton.Content = _zoomTrackCts != null ? "Abbrechen" : _zoomPickBox ? "Kein Rahmen" : "Verfolgen …";
                ZoomTrackButton.Appearance = _zoomPickBox || _zoomTrackCts != null
                    ? Wpf.Ui.Controls.ControlAppearance.Primary
                    : Wpf.Ui.Controls.ControlAppearance.Secondary;
                ZoomAdvancedHint.Text = _zoomTrackStatus
                    ?? (_zoomPickBox
                        ? "Zieh im Video einen Rahmen um das, was der Zoom verfolgen soll. Clippy folgt ihm ab der aktuellen Stelle."
                        : _zoomEditing
                        ? "Klick ins Bild = Punkt zur aktuellen Zeit · Punkt ziehen = verschieben · Mausrad = Zoom · Rechtsklick = löschen · Komma/Punkt = Bild zurück/vor"
                        : "„Punkte setzen“: Abspielkopf hinstellen, ins Bild klicken, ein Stück weiter, wieder klicken. Oder „Verfolgen …“.");
            }
        }
        finally
        {
            _zoomPanelUpdating = false;
        }

        PositionZoomCard();

        static Wpf.Ui.Controls.ControlAppearance Look(bool on) =>
            on ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
    }

    private static string ZoomTimeLabel(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalMinutes}:{t.Seconds:00},{t.Milliseconds / 100}";
    }

    private bool _zoomCardQueued;

    private void QueuePositionZoomCard()
    {
        if (_zoomCardQueued || ZoomCard.Visibility != Visibility.Visible)
        {
            return;
        }

        _zoomCardQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _zoomCardQueued = false;
            PositionZoomCard();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Karte unter die gewählte Raute legen (im freien Teil der Zoom-Spur). Passt sie dort nicht hin,
    /// kommt sie über den Filmstreifen. Links/rechts bleibt sie im Fenster.
    /// </summary>
    private void PositionZoomCard()
    {
        if (ZoomCard.Visibility != Visibility.Visible || _selectedZoom == null || !TimelineView.IsVisible
            || TimelineView.ZoomDiamondPoint(_selectedZoom) is not { } diamond)
        {
            return;
        }

        var w = ZoomCard.ActualWidth;
        var h = ZoomCard.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            ZoomCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            w = ZoomCard.DesiredSize.Width;
            h = ZoomCard.DesiredSize.Height;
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

        var at = toLayer.Transform(diamond);
        var laneBottom = toLayer.Transform(new Point(0, TimelineControl.LanesTop + TimelineView.LanesHeight - 4)).Y;
        var below = toLayer.Transform(new Point(0, TimelineControl.ZoomBandBottom)).Y + 4;
        // Darf notfalls bis knapp unter die Beschriftung der Raute hochrutschen, damit sie in der Spur bleibt.
        var highest = at.Y + 28;
        var top = below + h <= laneBottom
            ? below
            : laneBottom - h >= highest
            ? laneBottom - h
            : toLayer.Transform(new Point(0, 0)).Y - h - 6;
        var left = Math.Clamp(at.X - w / 2, 8, Math.Max(8, ZoomCardLayer.ActualWidth - w - 8));
        Canvas.SetLeft(ZoomCard, Math.Round(left));
        Canvas.SetTop(ZoomCard, Math.Round(Math.Max(0, top)));
    }

    private void ObjectsZoom_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            UpdateZoomVisuals();
        }
    }

    private void ZoomClose_Click(object sender, RoutedEventArgs e) => SelectZoom(null);

    /// <summary>Esc = Bearbeitung beenden, Entf = Zoom löschen. True, wenn die Taste verbraucht wurde.</summary>
    private bool HandleZoomKey(KeyEventArgs e)
    {
        if (!_showZoom || _selectedZoom == null || _timeline == null)
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Escape:
                SelectZoom(null);
                return true;
            case Key.Delete:
            case Key.Back:
                _timeline.RemoveZoom(_selectedZoom);
                SelectZoom(null);
                return true;
            default:
                return false;
        }
    }

    private void ShowZoomAddMenu(TimeSpan at)
    {
        SelectZoom(null);
        ShowMenu(("Zoom hier hinzufügen", Wpf.Ui.Controls.SymbolRegular.ZoomIn24, () => AddZoomAt(at)));
    }

    private void AddZoom_Click(object sender, RoutedEventArgs e) => AddZoomAt(Position);

    private void AddZoomAt(TimeSpan pos)
    {
        if (_timeline == null)
        {
            return;
        }

        var now = _timeline.ZoomAt(pos);
        var key = new ZoomKey
        {
            Time = pos.TotalSeconds,
            Zoom = now.IsFull ? 2 : now.Zoom,
            X = now.X,
            Y = now.Y,
        };
        var added = _timeline.AddZoom(key);
        SetShowZoom(true);
        SelectZoom(added.Id, seek: true);
    }

    private void ZoomSlider_MouseDown(object sender, MouseButtonEventArgs e) => _timeline?.BeginChange();

    private void ZoomStrength_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_zoomPanelUpdating || _selectedZoom == null || _timeline == null)
        {
            return;
        }

        var value = Math.Round(e.NewValue, 1);
        _timeline.UpdateZoom(_selectedZoom, k =>
        {
            k.Zoom = value;
            if (k.Advanced)
            {
                // Stärke gilt für alle Punkte (einzelne per Mausrad im Bild)
                k.Points = k.Points.Select(p => p with { Zoom = value }).ToList();
            }
        }, recordUndo: false);
    }

    private void ZoomTransition_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_zoomPanelUpdating || _selectedZoom == null || _timeline == null)
        {
            return;
        }

        var value = Math.Round(e.NewValue, 1);
        _timeline.UpdateZoom(_selectedZoom, k => k.Transition = value, recordUndo: false);
    }

    private void ZoomMotion_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedZoom == null || _timeline == null || sender is not FrameworkElement { Tag: string tag }
            || !Enum.TryParse<ZoomMotion>(tag, out var motion))
        {
            return;
        }

        _timeline.UpdateZoom(_selectedZoom, k => k.Motion = motion);
    }

    private void ZoomEdit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedZoomKey is not { } key)
        {
            return;
        }

        _zoomEditing = !_zoomEditing;
        if (!_zoomEditing)
        {
            // Ergebnis: dorthin, wo die Fahrt fertig ist.
            Seek(TimeSpan.FromSeconds(Math.Min(ZoomPath.ArrivalTime(key) + 0.05, _timeline!.Duration.TotalSeconds)));
        }
        else
        {
            SetPlaying(false);
        }

        UpdateZoomPanel();
        UpdateZoomVisuals();
    }

    private void ZoomFull_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedZoom != null)
        {
            _timeline?.UpdateZoom(_selectedZoom, k =>
            {
                k.Zoom = 1;
                k.X = 0.5;
                k.Y = 0.5;
                k.Points = k.Points.Select(p => p with { Zoom = 1 }).ToList();
            });
        }
    }

    private void ZoomDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedZoom != null && _timeline?.RemoveZoom(_selectedZoom) == true)
        {
            SelectZoom(null);
        }
    }

    private void ShowZoomMenu(string id)
    {
        if (_timeline?.FindZoom(id) is not { } key)
        {
            return;
        }

        // Nur das Menü, die Einstellungs-Karte geht dabei nicht auf (Kev 12.12.). Offene Karte einer anderen Raute schließen.
        if (_selectedZoom != null && _selectedZoom != id)
        {
            SelectZoom(null);
        }

        ShowMenu(new (string, Wpf.Ui.Controls.SymbolRegular, Action)[]
        {
            ("Einstellen …", Wpf.Ui.Controls.SymbolRegular.Settings24, () => SelectZoom(id, seek: true)),
            ("Zoom löschen", Wpf.Ui.Controls.SymbolRegular.Delete24, () =>
            {
                _timeline?.RemoveZoom(id);
                SelectZoom(null);
            }),
            ("Auf ganzes Bild (1×)", Wpf.Ui.Controls.SymbolRegular.ZoomOut24, () => _timeline?.UpdateZoom(id, k =>
            {
                k.Zoom = 1;
                k.X = 0.5;
                k.Y = 0.5;
            })),
            ("Dorthin springen", Wpf.Ui.Controls.SymbolRegular.Previous24, () => Seek(TimeSpan.FromSeconds(key.Time))),
        });
    }

    // ---------- Video: Vorschau und Rahmen ----------

    /// <summary>Bild zoomen (Vorschau) oder Rahmen zum Bearbeiten zeigen.</summary>
    private void UpdateZoomVisuals(TimeSpan? at = null)
    {
        var fw = FrameW;
        var fh = FrameH;
        var key = SelectedZoomKey;
        var editing = _showZoom && _zoomEditing && key != null && !_playing && _timeline != null;
        ZoomEditCanvas.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;

        // Vorschau: gezoomt wie im Export, auch im Objekt-Modus (Kev 12.12.). Ganzes Bild nur beim Bearbeiten
        // des Zoom-Rahmens und solange ein Objekt ausgewählt ist bzw. gemalt wird (Griffe brauchen das ganze Bild).
        // Im Objekt-Modus per Haken „Zoom zeigen“ abschaltbar (Kev 12.12.: Objekte lieber im ganzen Bild setzen).
        var objectEditing = _showObjects && (_selectedOverlay != null || _penMode || ObjectsZoomCheck.IsChecked != true);
        var view = _timeline == null || editing || objectEditing || fw < 2 || fh < 2
            ? ZoomView.Full
            : _timeline.ZoomAt(at ?? Position);
        ApplyZoomTransform(view, fw, fh);

        if (!editing || key == null || fw < 2 || fh < 2)
        {
            if (ZoomPathCanvas.Children.Count > 0)
            {
                ZoomPathCanvas.Children.Clear();
            }

            return;
        }

        var plain = key.Advanced ? Visibility.Collapsed : Visibility.Visible;
        ZoomRect.Visibility = plain;
        ZoomGrip.Visibility = plain;
        ZoomDim.Visibility = plain;
        if (key.Advanced)
        {
            DrawZoomPath(key, (at ?? Position).TotalSeconds, fw, fh);
            return;
        }

        ZoomPathCanvas.Children.Clear();
        var frame = new ZoomView(key.Zoom, key.X, key.Y).Clamped();
        var (left, top) = frame.Corner;
        var w = fw * frame.Size;
        var h = fh * frame.Size;
        Canvas.SetLeft(ZoomRect, left * fw);
        Canvas.SetTop(ZoomRect, top * fh);
        ZoomRect.Width = Math.Max(4, w);
        ZoomRect.Height = Math.Max(4, h);
        Canvas.SetLeft(ZoomGrip, left * fw + w - 9);
        Canvas.SetTop(ZoomGrip, top * fh + h - 9);
        ZoomRectLabel.Text = frame.Zoom.ToString("0.0", German) + "×";
        ZoomDim.Data = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, fw, fh)),
            new RectangleGeometry(new Rect(left * fw, top * fh, w, h)));
    }

    private void ApplyZoomTransform(ZoomView view, double fw, double fh)
    {
        if (view.IsFull || fw < 2 || fh < 2)
        {
            if (_zoomTransformed)
            {
                Player.RenderTransform = Transform.Identity;
                OverlayCanvas.RenderTransform = Transform.Identity;
                OverlayEditCanvas.RenderTransform = Transform.Identity;
                VideoFrame.Clip = null;
                _zoomTransformed = false;
            }

            return;
        }

        var (left, top) = view.Corner;
        var z = view.Clamped().Zoom;
        var matrix = new MatrixTransform(z, 0, 0, z, -left * fw * z, -top * fh * z);
        matrix.Freeze();
        Player.RenderTransform = matrix;
        OverlayCanvas.RenderTransform = matrix;
        OverlayEditCanvas.RenderTransform = matrix; // Hover-Rahmen passt dann zum gezoomten Objekt
        if (!_zoomTransformed || VideoFrame.Clip is not RectangleGeometry { Rect: var r } || r.Width != fw || r.Height != fh)
        {
            VideoFrame.Clip = new RectangleGeometry(new Rect(0, 0, fw, fh));
        }

        _zoomTransformed = true;
    }

    private void ZoomRect_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginZoomDrag(ZoomDrag.Move, ZoomRect, e);

    private void ZoomGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginZoomDrag(ZoomDrag.Resize, ZoomGrip, e);

    private void BeginZoomDrag(ZoomDrag mode, UIElement element, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (SelectedZoomKey is not { } key || _timeline == null)
        {
            return;
        }

        _timeline.BeginChange();
        _zoomDrag = mode;
        _zoomDragStart = e.GetPosition(VideoFrame);
        _zoomDragOrig = key.Clone();
        _zoomMoved = false;
        element.CaptureMouse();
    }

    /// <summary>
    /// Klick neben den Rahmen: Bearbeitung beenden (Rahmen springt nicht dorthin, Kev 12.12.2026).
    /// Verschieben geht nur, indem man in den Rahmen klickt und zieht.
    /// </summary>
    private void ZoomEditCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (SelectedZoomKey is not { Advanced: true } key || _timeline == null || _selectedZoom == null || FrameW < 2 || FrameH < 2)
        {
            SelectZoom(null);
            return;
        }

        var p = e.GetPosition(VideoFrame);
        if (_zoomPickBox)
        {
            // Rahmen fürs Verfolgen aufziehen
            _zoomBoxStart = p;
            SetTrackBox(p, p);
            ZoomEditCanvas.CaptureMouse();
            return;
        }

        _timeline.BeginChange();
        _zoomMoved = false;
        var hit = HitZoomPoint(key, p);
        if (hit is { } point)
        {
            _zoomPointTime = point.Time;
            if (Math.Abs(Position.TotalSeconds - point.Time) > 0.001)
            {
                Seek(TimeSpan.FromSeconds(point.Time));
            }
        }
        else
        {
            // Neuer Punkt zur aktuellen Zeit (ersetzt einen Punkt zur selben Zeit)
            var t = Math.Round(Position.TotalSeconds, 3);
            var x = Math.Clamp(p.X / FrameW, 0, 1);
            var y = Math.Clamp(p.Y / FrameH, 0, 1);
            _timeline.UpdateZoom(_selectedZoom, k =>
            {
                k.Points.RemoveAll(q => Math.Abs(q.Time - t) < ZoomPath.SamePointTime);
                k.Points.Add(new ZoomPoint(t, x, y, k.Zoom));
            }, recordUndo: false);
            _zoomPointTime = t;
            _zoomMoved = true;
        }

        ZoomEditCanvas.CaptureMouse();
    }

    private void ZoomEditCanvas_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (SelectedZoomKey is not { Advanced: true } key || _selectedZoom == null || _timeline == null)
        {
            return;
        }

        e.Handled = true;
        if (HitZoomPoint(key, e.GetPosition(VideoFrame)) is { } point && key.Points.Count > 1)
        {
            _timeline.UpdateZoom(_selectedZoom, k => k.Points.RemoveAll(q => Math.Abs(q.Time - point.Time) < 1e-6));
        }
    }

    private void ZoomEditCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (SelectedZoomKey is not { Advanced: true } key || _selectedZoom == null || _timeline == null
            || HitZoomPoint(key, e.GetPosition(VideoFrame)) is not { } point)
        {
            return;
        }

        e.Handled = true;
        var zoom = Math.Clamp(Math.Round(point.Zoom + Math.Sign(e.Delta) * 0.1, 1), 1, ZoomPath.MaxZoom);
        _timeline.UpdateZoom(_selectedZoom, k =>
            k.Points = k.Points.Select(q => Math.Abs(q.Time - point.Time) < 1e-6 ? q with { Zoom = zoom } : q).ToList());
    }

    /// <summary>Punkt unter der Maus (bis 14 px daneben), sonst null.</summary>
    private ZoomPoint? HitZoomPoint(ZoomKey key, Point p)
    {
        ZoomPoint? best = null;
        var bestDist = 14.0;
        foreach (var q in key.Points)
        {
            var d = Math.Sqrt(Math.Pow(q.X * FrameW - p.X, 2) + Math.Pow(q.Y * FrameH - p.Y, 2));
            if (d <= bestDist)
            {
                best = q;
                bestDist = d;
            }
        }

        return best;
    }

    private void SetTrackBox(Point a, Point b)
    {
        Canvas.SetLeft(ZoomTrackBox, Math.Min(a.X, b.X));
        Canvas.SetTop(ZoomTrackBox, Math.Min(a.Y, b.Y));
        ZoomTrackBox.Width = Math.Abs(a.X - b.X);
        ZoomTrackBox.Height = Math.Abs(a.Y - b.Y);
        ZoomTrackBox.Visibility = Visibility.Visible;
    }

    /// <summary>Pfad, Punkte (Nummer, rot = unsicher, groß = aktuelle Zeit) und den gerade gezeigten Ausschnitt zeichnen.</summary>
    private void DrawZoomPath(ZoomKey key, double now, double fw, double fh)
    {
        ZoomPathCanvas.Children.Clear();
        ZoomPathCanvas.Children.Add(new Rectangle { Width = fw, Height = fh, Fill = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)) });
        var violet = Color.FromRgb(0xB4, 0x6B, 0xFF);
        var pts = key.Points;
        if (pts.Count > 1)
        {
            var line = new Polyline { Stroke = new SolidColorBrush(violet), StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round };
            var a = pts[0].Time;
            var b = pts[^1].Time;
            var steps = Math.Clamp((int)((b - a) * 30), 20, 600);
            for (var i = 0; i <= steps; i++)
            {
                var v = ZoomPath.PathCenter(key, a + (b - a) * i / steps);
                line.Points.Add(new Point(v.X * fw, v.Y * fh));
            }

            ZoomPathCanvas.Children.Add(line);
        }

        for (var i = 0; i < pts.Count; i++)
        {
            var q = pts[i];
            var current = Math.Abs(q.Time - now) < ZoomPath.SamePointTime;
            var size = current ? 26.0 : 18.0;
            var dot = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size / 2),
                Background = new SolidColorBrush(q.Unsure ? Color.FromRgb(0xE0, 0x40, 0x40) : current ? violet : Color.FromRgb(0x2A, 0x21, 0x40)),
                BorderBrush = new SolidColorBrush(current ? Color.FromRgb(0xFF, 0x9B, 0x6A) : Colors.White),
                BorderThickness = new Thickness(current ? 2.5 : 1.5),
                Child = new TextBlock
                {
                    Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                    FontSize = current ? 12 : 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                ToolTip = $"{ZoomTimeLabel(q.Time)} · {q.Zoom.ToString("0.0", German)}×",
            };
            Canvas.SetLeft(dot, q.X * fw - size / 2);
            Canvas.SetTop(dot, q.Y * fh - size / 2);
            ZoomPathCanvas.Children.Add(dot);
        }

        // Was zur aktuellen Zeit zu sehen ist (orange, gestrichelt)
        if (_timeline != null)
        {
            var view = _timeline.ZoomAt(TimeSpan.FromSeconds(now));
            if (!view.IsFull)
            {
                var (left, top) = view.Corner;
                var rect = new Rectangle
                {
                    Width = fw * view.Size,
                    Height = fh * view.Size,
                    Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0x9B, 0x6A)),
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 5, 4 },
                };
                Canvas.SetLeft(rect, left * fw);
                Canvas.SetTop(rect, top * fh);
                ZoomPathCanvas.Children.Add(rect);
            }
        }
    }

    private void ZoomAdvanced_Changed(object sender, RoutedEventArgs e)
    {
        if (_zoomPanelUpdating || _selectedZoom == null || _timeline == null)
        {
            return;
        }

        var on = ZoomAdvancedCheck.IsChecked == true;
        _timeline.UpdateZoom(_selectedZoom, k =>
        {
            k.Advanced = on;
            if (on && k.Points.Count == 0)
            {
                // Erster Punkt = bisheriger Ausschnitt, dort wo die Fahrt ankommt
                k.Points.Add(new ZoomPoint(ZoomPath.ArrivalTime(k), k.X, k.Y, k.Zoom));
            }
        });
        _zoomTrackStatus = null;
        if (on)
        {
            _zoomEditing = true;
            SetPlaying(false);
        }

        UpdateZoomPanel();
        UpdateZoomVisuals();
    }

    private void ZoomSmooth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_zoomPanelUpdating && _selectedZoom != null)
        {
            var value = Math.Round(e.NewValue, 2);
            _timeline?.UpdateZoom(_selectedZoom, k => k.Smooth = value, recordUndo: false);
        }
    }

    private void ZoomRampOut_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_zoomPanelUpdating && _selectedZoom != null)
        {
            var value = Math.Round(e.NewValue, 1);
            _timeline?.UpdateZoom(_selectedZoom, k => k.RampOut = value, recordUndo: false);
        }
    }

    // ---------- Verfolgen ----------

    private void ZoomTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_zoomTrackCts != null)
        {
            _zoomTrackCts.Cancel();
            return;
        }

        _zoomPickBox = !_zoomPickBox;
        _zoomTrackStatus = null;
        if (_zoomPickBox)
        {
            _zoomEditing = true;
            SetPlaying(false);
        }

        ZoomEditCanvas.Cursor = _zoomPickBox ? Cursors.Cross : null;
        UpdateZoomPanel();
        UpdateZoomVisuals();
    }

    private async Task TrackFromBoxAsync(Rect box)
    {
        _zoomPickBox = false;
        ZoomEditCanvas.Cursor = null;
        ZoomTrackBox.Visibility = Visibility.Collapsed;
        var id = _selectedZoom;
        var ffmpeg = App.LocateFfmpeg();
        if (id == null || _timeline == null || box.Width < 6 || box.Height < 6 || FrameW < 2 || FrameH < 2)
        {
            UpdateZoomPanel();
            return;
        }

        if (ffmpeg == null)
        {
            _zoomTrackStatus = "FFmpeg fehlt, Verfolgen geht nicht.";
            UpdateZoomPanel();
            return;
        }

        var start = Position.TotalSeconds;
        var max = Math.Min(20, _timeline.Duration.TotalSeconds - start);
        var frac = (box.X / FrameW, box.Y / FrameH, box.Width / FrameW, box.Height / FrameH);
        using var cts = new CancellationTokenSource();
        _zoomTrackCts = cts;
        _zoomTrackStatus = "Verfolge …";
        UpdateZoomPanel();
        try
        {
            var progress = new Progress<double>(s =>
            {
                if (_zoomTrackCts == cts)
                {
                    _zoomTrackStatus = $"Verfolge … {s.ToString("0.0", German)} s";
                    UpdateZoomPanel();
                }
            });
            var samples = await ClipManager.Core.Media.GrayFrameReader.TrackAsync(
                ffmpeg.Ffmpeg, _clip.Path, start, max, _info?.Width ?? 0, _info?.Height ?? 0, frac, progress, cts.Token);
            var zoom = _timeline.FindZoom(id)?.Zoom ?? 2;
            var points = ClipManager.Core.Media.ObjectTracker.ToPoints(samples, zoom);
            if (points.Count < 2 || _timeline.FindZoom(id) == null)
            {
                _zoomTrackStatus = "Nicht gefunden. Zieh den Rahmen etwas größer um das Objekt, oder setz die Punkte per Hand.";
                return;
            }

            var end = samples[^1].Time;
            _timeline.UpdateZoom(id, k =>
            {
                var keep = k.Points.Where(p => p.Time < start - 0.01 || p.Time > end + 0.01).ToList();
                keep.AddRange(points);
                k.Points = keep;
            });
            var unsure = points.Count(p => p.Unsure);
            var lost = !cts.IsCancellationRequested && end < start + max - 0.2;
            _zoomTrackStatus = $"{ZoomTimeLabel(start)} bis {ZoomTimeLabel(end)} verfolgt, {points.Count} Punkte"
                + (unsure > 0 ? $", {unsure} unsicher (rot, bitte prüfen)" : string.Empty) + "."
                + (lost ? $" Bei {ZoomTimeLabel(end)} verloren: dort einen Punkt per Hand setzen und von da neu verfolgen." : string.Empty);
        }
        catch (Exception ex)
        {
            Log.Error($"Verfolgen in \"{_clip.Path}\" fehlgeschlagen", ex);
            _zoomTrackStatus = "Verfolgen hat nicht geklappt (Details im Log).";
        }
        finally
        {
            if (_zoomTrackCts == cts)
            {
                _zoomTrackCts = null;
            }

            UpdateZoomPanel();
            UpdateZoomVisuals();
        }
    }

    private void ZoomEdit_MouseMove(object sender, MouseEventArgs e)
    {
        if (_zoomBoxStart is { } boxStart)
        {
            e.Handled = true;
            SetTrackBox(boxStart, e.GetPosition(VideoFrame));
            return;
        }

        if (_zoomPointTime is { } pointTime && _selectedZoom != null && _timeline != null && FrameW >= 2 && FrameH >= 2)
        {
            e.Handled = true;
            var mp = e.GetPosition(VideoFrame);
            var x = Math.Clamp(mp.X / FrameW, 0, 1);
            var y = Math.Clamp(mp.Y / FrameH, 0, 1);
            _zoomMoved = true;
            _timeline.UpdateZoom(_selectedZoom, k =>
                k.Points = k.Points.Select(q => Math.Abs(q.Time - pointTime) < 1e-6 ? q with { X = x, Y = y, Unsure = false } : q).ToList(),
                recordUndo: false);
            return;
        }

        if (_zoomDrag == ZoomDrag.None || _zoomDragOrig is not { } orig || _selectedZoom == null || _timeline == null)
        {
            return;
        }

        e.Handled = true;
        var fw = FrameW;
        var fh = FrameH;
        if (fw < 2 || fh < 2)
        {
            return;
        }

        var p = e.GetPosition(VideoFrame);
        if (Math.Abs(p.X - _zoomDragStart.X) + Math.Abs(p.Y - _zoomDragStart.Y) >= 2)
        {
            _zoomMoved = true;
        }

        var start = new ZoomView(orig.Zoom, orig.X, orig.Y).Clamped();
        if (_zoomDrag == ZoomDrag.Move)
        {
            var x = start.X + (p.X - _zoomDragStart.X) / fw;
            var y = start.Y + (p.Y - _zoomDragStart.Y) / fh;
            var moved = new ZoomView(start.Zoom, x, y).Clamped();
            _timeline.UpdateZoom(_selectedZoom, k =>
            {
                k.X = moved.X;
                k.Y = moved.Y;
            }, recordUndo: false);
        }
        else
        {
            // Linke obere Ecke bleibt, Seitenverhältnis bleibt wie das Video.
            var (left, top) = start.Corner;
            var size = Math.Max((p.X / fw) - left, (p.Y / fh) - top);
            size = Math.Clamp(size, 1 / ZoomPath.MaxZoom, Math.Min(1 - left, 1 - top));
            var zoom = Math.Round(1 / size, 2);
            _timeline.UpdateZoom(_selectedZoom, k =>
            {
                k.Zoom = Math.Clamp(zoom, 1, ZoomPath.MaxZoom);
                k.X = left + size / 2;
                k.Y = top + size / 2;
            }, recordUndo: false);
        }
    }

    private void ZoomEdit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_zoomBoxStart is { } boxStart)
        {
            e.Handled = true;
            var end = e.GetPosition(VideoFrame);
            _zoomBoxStart = null;
            ZoomEditCanvas.ReleaseMouseCapture();
            _ = TrackFromBoxAsync(new Rect(boxStart, end));
            return;
        }

        if (_zoomPointTime != null)
        {
            e.Handled = true;
            EndPointDrag();
            return;
        }

        if (_zoomDrag != ZoomDrag.None)
        {
            e.Handled = true;
            EndZoomDrag();
        }
    }

    private void ZoomEdit_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_zoomBoxStart != null)
        {
            // Rahmen abgebrochen (z. B. Fenster gewechselt)
            _zoomBoxStart = null;
            ZoomTrackBox.Visibility = Visibility.Collapsed;
        }

        EndPointDrag();
        EndZoomDrag();
    }

    private void EndPointDrag()
    {
        if (_zoomPointTime == null)
        {
            return;
        }

        _zoomPointTime = null;
        if (Mouse.Captured == ZoomEditCanvas)
        {
            ZoomEditCanvas.ReleaseMouseCapture();
        }

        if (!_zoomMoved)
        {
            // Nur angeklickt: leeren Rückgängig-Schritt wieder weg.
            _timeline?.Undo();
        }
    }

    private void EndZoomDrag()
    {
        if (_zoomDrag == ZoomDrag.None)
        {
            return;
        }

        var moved = _zoomMoved;
        _zoomDrag = ZoomDrag.None;
        _zoomDragOrig = null;
        if (Mouse.Captured is UIElement captured && (captured == ZoomRect || captured == ZoomGrip))
        {
            captured.ReleaseMouseCapture();
        }

        if (!moved)
        {
            // Nur geklickt: leeren Rückgängig-Schritt wieder weg.
            _timeline?.Undo();
        }
    }
}

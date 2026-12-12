using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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
            ZoomEditButton.Content = _zoomEditing ? "Ergebnis ansehen" : "Ausschnitt ändern";
            ZoomEditButton.ToolTip = _zoomEditing
                ? "Rahmen ausblenden und zeigen, wie es im Export aussieht"
                : "Ganzes Bild mit Rahmen zeigen: Rahmen ziehen = verschieben, Ecke = Größe";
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
        _timeline.UpdateZoom(_selectedZoom, k => k.Zoom = value, recordUndo: false);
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
            return;
        }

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
        SelectZoom(null);
    }

    private void ZoomEdit_MouseMove(object sender, MouseEventArgs e)
    {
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
        if (_zoomDrag != ZoomDrag.None)
        {
            e.Handled = true;
            EndZoomDrag();
        }
    }

    private void ZoomEdit_LostMouseCapture(object sender, MouseEventArgs e) => EndZoomDrag();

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

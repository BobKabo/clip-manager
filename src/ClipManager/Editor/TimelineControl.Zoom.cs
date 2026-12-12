using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ClipManager.Core.Editing;

namespace ClipManager.Editor;

/// <summary>
/// Zoom-Spur unter dem Filmstreifen: Linie = Zoom-Stärke über die Zeit, Rauten = Keyframes,
/// Balken oben = Dauer der Fahrt. Raute anklicken = auswählen, ziehen = Zeit ändern, Rechtsklick = Menü,
/// Rechtsklick daneben = neuer Zoom an der Stelle. Die Spur ist so hoch wie die Tonspuren; Rauten und Kurve
/// liegen im oberen Band, darunter ist Platz für die Einstellungs-Karte (<c>EditorView.Zoom.cs</c>).
/// </summary>
public sealed partial class TimelineControl
{
    public const double ZoomLaneHeight = 64;
    private const double DiamondSize = 20;

    /// <summary>Erst ab so vielen Pixeln wird eine Raute verschoben (Klick soll sie nicht versehentlich bewegen).</summary>
    private const double ZoomDragThreshold = 8;

    private static readonly Color ZoomColor = Color.FromRgb(0xB4, 0x6B, 0xFF);
    private static readonly Brush ZoomFillBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0xB4, 0x6B, 0xFF)));
    private static readonly Pen ZoomLinePen = Frozen(new Pen(new SolidColorBrush(ZoomColor), 2) { LineJoin = PenLineJoin.Round });
    private static readonly Brush ZoomBarBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0xB4, 0x6B, 0xFF)));
    private static readonly Brush ZoomDiamondBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x1C, 0x18, 0x24)));
    private static readonly Brush ZoomSelectedBrush = Frozen(new SolidColorBrush(ZoomColor));
    private static readonly Pen ZoomDiamondPen = Frozen(new Pen(Brushes.White, 1.6));
    private static readonly Pen ZoomHoverPen = Frozen(new Pen(new SolidColorBrush(ZoomColor), 3));
    private static readonly Brush ZoomGlowBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x50, 0xB4, 0x6B, 0xFF)));
    private static readonly Pen ZoomGuidePen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0xB4, 0x6B, 0xFF)), 1.5) { DashStyle = DashStyles.Dash });
    private static readonly Pen ZoomBandPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Brush ZoomPathBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xB4, 0x6B, 0xFF)));
    private static readonly Pen ZoomPathPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0xB4, 0x6B, 0xFF)), 1));
    private static readonly Brush ZoomUnsureBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5A)));
    private static readonly Brush ZoomLabelBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xD8, 0xD0, 0xE6)));

    private bool _showZoom;
    private string? _selectedZoom;
    private string? _hoverZoom;
    private string? _dragZoom;
    private double _dragZoomGrab;
    private bool _zoomDragArmed;

    /// <summary>Raute angeklickt (Id), oder null für Klick auf eine leere Stelle der Zoom-Spur.</summary>
    public event EventHandler<string?>? ZoomPressed;

    /// <summary>Rechtsklick auf eine Raute.</summary>
    public event EventHandler<string>? ZoomMenuRequested;

    /// <summary>Rechtsklick auf eine leere Stelle der Zoom-Spur: dort einen Zoom anlegen.</summary>
    public event EventHandler<TimeSpan>? ZoomAddRequested;

    /// <summary>Unterkante des Bands mit Kurve und Rauten (darunter ist die Spur frei).</summary>
    public static double ZoomBandBottom => LanesTop + ZoomLaneHeight;

    /// <summary>Mitte der Raute in Koordinaten der Zeitleiste, null wenn es sie nicht gibt.</summary>
    public Point? ZoomDiamondPoint(string id) =>
        _timeline?.FindZoom(id) is { } key ? DiamondCenter(key) : null;

    /// <summary>Unter dem Filmstreifen die Zoom-Spur zeigen (statt Tonspuren/Objekten).</summary>
    public bool ShowZoom
    {
        get => _showZoom;
        set
        {
            if (_showZoom != value)
            {
                _showZoom = value;
                UpdateHeight();
                InvalidateVisual();
            }
        }
    }

    public string? SelectedZoom
    {
        get => _selectedZoom;
        set
        {
            if (_selectedZoom != value)
            {
                _selectedZoom = value;
                InvalidateVisual();
            }
        }
    }

    private Rect ZoomLaneRect(Rect strip) => new(strip.Left, LanesTop, strip.Width, Math.Max(ZoomLaneHeight, LanesHeight) - 4);

    private Point DiamondCenter(ZoomKey key) => new(X(TimeSpan.FromSeconds(key.Time)), LanesTop + 32);

    private ZoomKey? ZoomKeyAt(Point p)
    {
        if (_timeline == null || p.Y < LanesTop)
        {
            return null;
        }

        // Großzügig: im ganzen oberen Band, links/rechts 14 px um die Raute.
        ZoomKey? best = null;
        var bestDist = 14.0;
        foreach (var key in _timeline.Zooms)
        {
            var c = DiamondCenter(key);
            var d = Math.Abs(c.X - p.X);
            if (d <= bestDist && p.Y <= ZoomBandBottom)
            {
                best = key;
                bestDist = d;
            }
        }

        return best;
    }

    private void DrawZoomLane(DrawingContext dc, EditTimeline tl, Rect strip, double inX, double outX)
    {
        var lane = ZoomLaneRect(strip);
        dc.DrawRoundedRectangle(LaneBrush, null, lane, 4, 4);
        dc.PushClip(new RectangleGeometry(lane, 4, 4));

        // Oberes Band (Kurve + Rauten) etwas abheben, darunter ist Platz für die Karte.
        var band = new Rect(lane.Left, lane.Top, lane.Width, ZoomLaneHeight - 4);
        if (lane.Height > band.Height + 2)
        {
            dc.DrawLine(ZoomBandPen, new Point(lane.Left, band.Bottom + 0.5), new Point(lane.Right, band.Bottom + 0.5));
        }

        // Zoom-Stärke als Linie (unten = 1×, oben = 4×)
        var bottom = band.Bottom - 3;
        var span = band.Height - 20;
        double YOf(double zoom) => bottom - (zoom - 1) / (ZoomPath.MaxZoom - 1) * span;
        var geo = new StreamGeometry();
        var fill = new StreamGeometry();
        using (var g = geo.Open())
        using (var f = fill.Open())
        {
            var first = true;
            for (var x = lane.Left; x <= lane.Right + 0.5; x += 2)
            {
                var z = tl.ZoomAt(TimeAt(x)).Zoom;
                var pt = new Point(x, YOf(z));
                if (first)
                {
                    g.BeginFigure(pt, false, false);
                    f.BeginFigure(new Point(x, band.Bottom), true, true);
                    f.LineTo(pt, false, false);
                    first = false;
                }
                else
                {
                    g.LineTo(pt, true, false);
                    f.LineTo(pt, false, false);
                }
            }

            if (!first)
            {
                f.LineTo(new Point(lane.Right, band.Bottom), false, false);
            }
        }

        geo.Freeze();
        fill.Freeze();
        dc.DrawGeometry(ZoomFillBrush, null, fill);
        dc.DrawGeometry(null, ZoomLinePen, geo);

        // Was nicht im Export ist, abdunkeln
        if (inX > lane.Left)
        {
            dc.DrawRectangle(OutsideBrush, null, new Rect(lane.Left, lane.Top, inX - lane.Left, lane.Height));
        }

        if (outX < lane.Right)
        {
            dc.DrawRectangle(OutsideBrush, null, new Rect(outX, lane.Top, lane.Right - outX, lane.Height));
        }

        // Fahrt-Balken + Rauten
        foreach (var key in tl.Zooms)
        {
            var c = DiamondCenter(key);
            var end = X(TimeSpan.FromSeconds(ZoomPath.ArrivalTime(key)));
            if (end - c.X > 1)
            {
                dc.DrawRoundedRectangle(ZoomBarBrush, null, new Rect(c.X, lane.Top + 4, end - c.X, 5), 2.5, 2.5);
            }

            if (key.HasPath)
            {
                // Erweitert: Band über die ganze Fahrt, Punkte als Kreise (rot = von der Verfolgung, unsicher)
                var pathEnd = X(TimeSpan.FromSeconds(ZoomPath.EndTime(key)));
                var bandTop = lane.Top + 2.5;
                if (pathEnd - end > 1)
                {
                    dc.DrawRoundedRectangle(ZoomPathBrush, ZoomPathPen, new Rect(end, bandTop, pathEnd - end, 8), 4, 4);
                }

                foreach (var p in key.Points)
                {
                    var px = X(TimeSpan.FromSeconds(p.Time));
                    dc.DrawEllipse(p.Unsure ? ZoomUnsureBrush : Brushes.White, null, new Point(px, bandTop + 4), 2.6, 2.6);
                }
            }

            var selected = key.Id == _selectedZoom || key.Id == _dragZoom;
            var r = DiamondSize / 2;
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(c.X, c.Y - r), true, true);
                g.LineTo(new Point(c.X + r, c.Y), true, false);
                g.LineTo(new Point(c.X, c.Y + r), true, false);
                g.LineTo(new Point(c.X - r, c.Y), true, false);
            }

            diamond.Freeze();
            if (selected)
            {
                // Ausgewählt: Leuchten + senkrechte Linie nach unten zur Karte
                dc.DrawLine(ZoomGuidePen, new Point(c.X, c.Y + r), new Point(c.X, lane.Bottom));
                dc.DrawEllipse(ZoomGlowBrush, null, c, r + 6, r + 6);
            }
            else if (key.Id == _hoverZoom)
            {
                dc.DrawEllipse(ZoomGlowBrush, null, c, r + 4, r + 4);
                dc.DrawGeometry(null, ZoomHoverPen, diamond);
            }

            dc.DrawGeometry(selected ? ZoomSelectedBrush : ZoomDiamondBrush, ZoomDiamondPen, diamond);
            var label = new FormattedText(
                key.Zoom.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + "×" + (key.HasPath ? " · Pfad" : string.Empty),
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Font,
                10.5,
                ZoomLabelBrush,
                1.0);
            dc.DrawText(label, new Point(c.X - label.Width / 2, c.Y + r + 2));
        }

        if (_selectedZoom == null && lane.Height > band.Height + 24)
        {
            var hint = new FormattedText(
                tl.Zooms.Count == 0
                    ? "Noch kein Zoom. Rechtsklick in die Spur = Zoom an dieser Stelle (oder links „+ Zoom hier“)."
                    : "Raute anklicken = einstellen · ziehen = Zeit ändern · Rechtsklick in die Spur = neuer Zoom",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Font,
                12,
                TickTextBrush,
                1.0);
            dc.DrawText(hint, new Point(lane.Left + 10, band.Bottom + (lane.Bottom - band.Bottom - hint.Height) / 2));
        }
        else if (tl.Zooms.Count == 0)
        {
            var hint = new FormattedText(
                "Noch kein Zoom. Rechtsklick in die Spur = Zoom an dieser Stelle.",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Font,
                12,
                TickTextBrush,
                1.0);
            dc.DrawText(hint, new Point(lane.Left + 10, band.Top + (band.Height - hint.Height) / 2));
        }

        dc.Pop();
    }

    /// <summary>Linke Maustaste in der Zoom-Spur. True = erledigt.</summary>
    private bool ZoomMouseDown(Point point, MouseButtonEventArgs e)
    {
        if (_timeline == null)
        {
            return false;
        }

        if (ZoomKeyAt(point) is { } key)
        {
            ZoomPressed?.Invoke(this, key.Id);
            _drag = DragMode.ZoomMove;
            _dragZoom = key.Id;
            _dragZoomGrab = key.Time - TimeAt(point.X).TotalSeconds;
            _zoomDragArmed = false;
            _timeline.BeginChange();
            CaptureMouse();
            ScrubbingChanged?.Invoke(this, true);
            e.Handled = true;
            return true;
        }

        // Leere Stelle: Auswahl weg, Abspielkopf dorthin (und weiterziehen wie im Filmstreifen).
        ZoomPressed?.Invoke(this, null);
        _drag = DragMode.Playhead;
        _dragValue = TimeAt(point.X);
        CaptureMouse();
        ScrubbingChanged?.Invoke(this, true);
        SeekRequested?.Invoke(this, _dragValue);
        e.Handled = true;
        return true;
    }

    private void ZoomDragTo(TimeSpan t)
    {
        if (_timeline == null || _dragZoom == null)
        {
            return;
        }

        if (!_zoomDragArmed)
        {
            if (Math.Abs(_lastDragX - _downX) < ZoomDragThreshold)
            {
                return; // nur angeklickt, nicht verschieben
            }

            _zoomDragArmed = true;
        }

        var time = Math.Clamp(t.TotalSeconds + _dragZoomGrab, 0, _timeline.Duration.TotalSeconds);
        _timeline.UpdateZoom(_dragZoom, k => k.MoveTo(time), recordUndo: false);
        SeekRequested?.Invoke(this, TimeSpan.FromSeconds(time));
    }

    private void FinishZoomDrag()
    {
        if (!_zoomDragArmed)
        {
            // Nur angeklickt: leeren Rückgängig-Schritt wieder weg.
            _timeline?.Undo();
        }

        _dragZoom = null;
        _zoomDragArmed = false;
        InvalidateVisual();
    }

    private void UpdateZoomHover(Point point)
    {
        var hover = _showZoom && point.Y >= LanesTop ? ZoomKeyAt(point)?.Id : null;
        if (hover != _hoverZoom)
        {
            _hoverZoom = hover;
            InvalidateVisual();
        }
    }
}

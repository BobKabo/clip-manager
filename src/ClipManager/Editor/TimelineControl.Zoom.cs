using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ClipManager.Core.Editing;

namespace ClipManager.Editor;

/// <summary>
/// Zoom-Spur unter dem Filmstreifen: Linie = Zoom-Stärke über die Zeit, Rauten = Keyframes,
/// Balken oben = Dauer der Fahrt. Raute anklicken = auswählen, ziehen = Zeit ändern, Rechtsklick = Menü.
/// </summary>
public sealed partial class TimelineControl
{
    public const double ZoomLaneHeight = 64;
    private const double DiamondSize = 12;

    private static readonly Color ZoomColor = Color.FromRgb(0xB4, 0x6B, 0xFF);
    private static readonly Brush ZoomFillBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0xB4, 0x6B, 0xFF)));
    private static readonly Pen ZoomLinePen = Frozen(new Pen(new SolidColorBrush(ZoomColor), 2) { LineJoin = PenLineJoin.Round });
    private static readonly Brush ZoomBarBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0xB4, 0x6B, 0xFF)));
    private static readonly Brush ZoomDiamondBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x1C, 0x18, 0x24)));
    private static readonly Brush ZoomSelectedBrush = Frozen(new SolidColorBrush(ZoomColor));
    private static readonly Pen ZoomDiamondPen = Frozen(new Pen(Brushes.White, 1.6));
    private static readonly Pen ZoomHoverPen = Frozen(new Pen(new SolidColorBrush(ZoomColor), 3));
    private static readonly Brush ZoomLabelBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xD8, 0xD0, 0xE6)));

    private bool _showZoom;
    private string? _selectedZoom;
    private string? _hoverZoom;
    private string? _dragZoom;
    private double _dragZoomGrab;

    /// <summary>Raute angeklickt (Id), oder null für Klick auf eine leere Stelle der Zoom-Spur.</summary>
    public event EventHandler<string?>? ZoomPressed;

    /// <summary>Rechtsklick auf eine Raute.</summary>
    public event EventHandler<string>? ZoomMenuRequested;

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

    private Rect ZoomLaneRect(Rect strip) => new(strip.Left, LanesTop, strip.Width, ZoomLaneHeight - 4);

    private Point DiamondCenter(ZoomKey key) => new(X(TimeSpan.FromSeconds(key.Time)), LanesTop + 30);

    private ZoomKey? ZoomKeyAt(Point p)
    {
        if (_timeline == null || p.Y < LanesTop)
        {
            return null;
        }

        ZoomKey? best = null;
        var bestDist = 10.0;
        foreach (var key in _timeline.Zooms)
        {
            var c = DiamondCenter(key);
            var d = Math.Abs(c.X - p.X);
            if (d <= bestDist && Math.Abs(c.Y - p.Y) <= 16)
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

        // Zoom-Stärke als Linie (unten = 1×, oben = 4×)
        var bottom = lane.Bottom - 3;
        var span = lane.Height - 20;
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
                    f.BeginFigure(new Point(x, lane.Bottom), true, true);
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
                f.LineTo(new Point(lane.Right, lane.Bottom), false, false);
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
            if (key.Id == _hoverZoom && !selected)
            {
                dc.DrawGeometry(null, ZoomHoverPen, diamond);
            }

            dc.DrawGeometry(selected ? ZoomSelectedBrush : ZoomDiamondBrush, ZoomDiamondPen, diamond);
            var label = new FormattedText(
                key.Zoom.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + "×",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Font,
                10.5,
                ZoomLabelBrush,
                1.0);
            dc.DrawText(label, new Point(c.X - label.Width / 2, c.Y + r + 2));
        }

        if (tl.Zooms.Count == 0)
        {
            var hint = new FormattedText(
                "Noch kein Zoom. Links auf „+ Zoom hier“ klicken.",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Font,
                12,
                TickTextBrush,
                1.0);
            dc.DrawText(hint, new Point(lane.Left + 10, lane.Top + (lane.Height - hint.Height) / 2));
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
        if (_timeline == null || _dragZoom == null || !_moved)
        {
            return;
        }

        var time = Math.Clamp(t.TotalSeconds + _dragZoomGrab, 0, _timeline.Duration.TotalSeconds);
        _timeline.UpdateZoom(_dragZoom, k => k.Time = time, recordUndo: false);
        SeekRequested?.Invoke(this, TimeSpan.FromSeconds(time));
    }

    private void FinishZoomDrag()
    {
        if (!_moved)
        {
            // Nur angeklickt: leeren Rückgängig-Schritt wieder weg.
            _timeline?.Undo();
        }

        _dragZoom = null;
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

using System.Windows;
using System.Windows.Media;
using ClipManager.Core.Editing;
using ClipManager.Core.Settings;

namespace ClipManager.Editor;

/// <summary>
/// Spul-Leiste im Vollbild. Zeigt wie die große Zeitleiste, was geschnitten ist:
/// Striche in Signalfarbe an Anfang/Ende, abgeschnittene und rausgeschnittene Teile dunkel und rot schraffiert,
/// der behaltene Teil hell, der gespielte in Signalfarbe. Die Maus wird im Editor ausgewertet (x / Breite = Anteil).
/// </summary>
public sealed class SeekBar : FrameworkElement
{
    private const double BarHeight = 6;

    private static Brush TrackBrush => EditorColors.Brush(EditorColors.Bone, 0.3);
    private static Brush KeptBrush => EditorColors.Brush(EditorColors.Bone, 0.7);
    private static Brush PlayedBrush => EditorColors.Brush(EditorColors.Signal);
    private static Brush TrimmedBrush => EditorColors.Brush(EditorColors.Ink, 0.4);
    private static Brush RemovedBrush => EditorColors.Brush(SiteColors.Danger, 0.8);
    private static Brush HandleBrush => EditorColors.Brush(EditorColors.Signal);
    private static Brush KnobBrush => EditorColors.Brush(EditorColors.Signal);
    private static Pen KnobPen => EditorColors.Pen(EditorColors.Ink, 1, 0.6);

    private TimeSpan _duration;
    private TimeSpan _position;
    private TimeSpan _in;
    private TimeSpan _out;
    private IReadOnlyList<TimelineSegment> _segments = Array.Empty<TimelineSegment>();

    public SeekBar()
    {
        Height = 22;
        Cursor = System.Windows.Input.Cursors.Hand;
    }

    public TimeSpan Position
    {
        get => _position;
        set
        {
            if (_position != value)
            {
                _position = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Schnitte übernehmen (Dauer, Anfang/Ende, Teile mit "rausgeschnitten").</summary>
    public void SetCuts(TimeSpan duration, TimeSpan start, TimeSpan end, IReadOnlyList<TimelineSegment> segments)
    {
        _duration = duration;
        _in = start;
        _out = end;
        _segments = segments;
        InvalidateVisual();
    }

    // Hintergrund durchsichtig, aber klickbar über die volle Höhe
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters.HitPoint);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var total = Math.Max(0.001, _duration.TotalSeconds);
        double X(TimeSpan t) => Math.Clamp(t.TotalSeconds / total, 0, 1) * w;
        var y = (h - BarHeight) / 2;

        // Ganze Leiste, dann behaltene Teile hell, rausgeschnittene rot
        dc.DrawRectangle(TrackBrush, null, new Rect(0, y, w, BarHeight));
        if (_duration > TimeSpan.Zero)
        {
            foreach (var segment in _segments)
            {
                var x1 = X(segment.Start);
                var x2 = X(segment.End);
                if (x2 - x1 < 0.5)
                {
                    continue;
                }

                dc.DrawRectangle(segment.Removed ? RemovedBrush : KeptBrush, null, new Rect(x1, y, x2 - x1, BarHeight));
            }

            // Abgeschnittener Anfang/Ende abdunkeln
            var xi = X(_in);
            var xo = X(_out);
            dc.DrawRectangle(TrimmedBrush, null, new Rect(0, y, xi, BarHeight));
            dc.DrawRectangle(TrimmedBrush, null, new Rect(xo, y, Math.Max(0, w - xo), BarHeight));

            // Gespielter Teil (nur innerhalb des Behaltenen gut sichtbar)
            var xp = X(_position);
            if (xp > xi)
            {
                var playedEnd = Math.Min(xp, xo);
                foreach (var segment in _segments.Where(s => !s.Removed))
                {
                    var x1 = X(segment.Start);
                    var x2 = Math.Min(X(segment.End), playedEnd);
                    if (x2 > x1)
                    {
                        dc.DrawRectangle(PlayedBrush, null, new Rect(x1, y, x2 - x1, BarHeight));
                    }
                }
            }

            // Griffe an Anfang und Ende (nur wenn gekürzt)
            if (_in > TimeSpan.Zero)
            {
                dc.DrawRectangle(HandleBrush, null, new Rect(xi - 2, y - 5, 4, BarHeight + 10));
            }

            if (_out < _duration)
            {
                dc.DrawRectangle(HandleBrush, null, new Rect(xo - 2, y - 5, 4, BarHeight + 10));
            }

            // Abspielkopf
            dc.DrawRoundedRectangle(KnobBrush, KnobPen, new Rect(xp - 5, 1, 10, h - 2), 3, 3);
        }
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClipManager.Core.Editing;
using ClipManager.Theme;

namespace ClipManager.Editor;

/// <summary>
/// Blauer Bereich im Filmstreifen, solange die GIF-Karte offen ist: daraus wird das GIF. Ränder ziehen ändert die Länge,
/// in der Mitte ziehen verschiebt ihn, ein einfacher Klick springt wie immer an die Stelle.
/// Die Karte für Discord-Sounds benutzt denselben Bereich, dann ist er grün (<see cref="GifRangeIsSound"/>).
/// </summary>
public partial class TimelineControl
{
    private static string GifColor(bool sound) => sound ? EditorColors.Sound : EditorColors.Gif;
    private static Brush GifTextBrush => EditorColors.Brush(EditorColors.Ink);
    private static Typeface GifFont => new(SiteTheme.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private TimeRange? _gifRange;
    private bool _gifRangeIsSound;
    private string _gifLabel = "GIF";
    private int _gifDragEdge; // -1 = Anfang, 1 = Ende, 0 = ganzer Bereich
    private TimeSpan _gifDragGrab; // Abstand Maus ↔ gezogener Rand (bzw. Anfang)
    private TimeRange _gifDragFrom;

    /// <summary>Bereich gezogen (Zeiten im Original).</summary>
    public event EventHandler<TimeRange>? GifRangeChanged;

    /// <summary>Stelle fürs GIF, null = keine Karte offen.</summary>
    public TimeRange? GifRange
    {
        get => _gifRange;
        set
        {
            if (_gifRange != value)
            {
                _gifRange = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Schild unten links im Bereich, z.B. "GIF · 4,0 s".</summary>
    public string GifLabel
    {
        get => _gifLabel;
        set
        {
            if (_gifLabel != value)
            {
                _gifLabel = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Der Bereich gehört zur Karte für Discord-Sounds.</summary>
    public bool GifRangeIsSound
    {
        get => _gifRangeIsSound;
        set
        {
            if (_gifRangeIsSound != value)
            {
                _gifRangeIsSound = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Das GIF wird gerade gemacht: Bereich nur anzeigen, nicht ziehen.</summary>
    public bool GifRangeLocked { get; set; }

    /// <summary>Sichtbarer Filmstreifen (in Koordinaten der Zeitleiste).</summary>
    public Rect StripRect => new(Pad, StripTop, Math.Max(1, ActualWidth - 2 * Pad), StripHeight);

    /// <summary>Wo eine Zeit in der Zeitleiste liegt (reingezoomt auch außerhalb des sichtbaren Teils).</summary>
    public double XOf(TimeSpan time) => X(time);

    /// <summary>Der Bereich im Filmstreifen (in Koordinaten der Zeitleiste).</summary>
    private Rect? GifRangeRect =>
        _gifRange is { } r ? new Rect(new Point(X(r.Start), StripTop), new Point(Math.Max(X(r.End), X(r.Start) + 1), StripTop + StripHeight)) : null;

    /// <summary>Rand (−1/1) oder Mitte (0) des Bereichs unter der Maus, sonst null.</summary>
    private int? GifPartAt(Point p)
    {
        if (GifRangeLocked || _timeline is not { } tl || GifRangeRect is not { } rect || p.Y < StripTop || p.Y > StripTop + StripHeight)
        {
            return null;
        }

        // Liegt der Rand am Griff (Anfang/Ende des Clips), gehört alles außerhalb davon dem Griff.
        var first = X(tl.In);
        var last = X(tl.Out);
        if (p.X < first || p.X > last)
        {
            return null;
        }

        // Schmaler Bereich: die Mitte bleibt zum Verschieben, die Ränder greift man eher von außen.
        var inside = Math.Min(EdgeGrab, rect.Width / 4);
        if (p.X >= rect.Left - EdgeGrab && p.X <= rect.Left + inside)
        {
            return -1;
        }

        if (p.X >= rect.Right - inside && p.X <= rect.Right + EdgeGrab)
        {
            return 1;
        }

        // Ränder von rausgeschnittenen Teilen mitten in der Stelle bleiben ziehbar.
        return p.X > rect.Left && p.X < rect.Right && RemovedEdgeAt(p.X) == null ? 0 : null;
    }

    /// <summary>Ziehen am Bereich beginnen (true = die Maus gehört jetzt dem GIF-Bereich).</summary>
    private bool GifMouseDown(Point point)
    {
        if (GifPartAt(point) is not { } part || _gifRange is not { } range)
        {
            return false;
        }

        _drag = DragMode.GifRange;
        _gifDragEdge = part;
        _gifDragFrom = range;
        _gifDragGrab = TimeAt(point.X) - (part == 1 ? range.End : range.Start);
        return true;
    }

    private void GifDragTo(TimeSpan t)
    {
        // Erst ab ein paar Pixeln, ein Klick soll nur hinspringen.
        if (_timeline is not { } tl || !_moved)
        {
            return;
        }

        var at = t - _gifDragGrab;
        var range = _gifDragEdge switch
        {
            -1 => ClipSelection.MoveStart(_gifDragFrom, at, tl.In, tl.KeptRanges, tl.Speeds),
            1 => ClipSelection.MoveEnd(_gifDragFrom, at, tl.Out, tl.KeptRanges, tl.Speeds),
            _ => ClipSelection.Shift(_gifDragFrom, at, tl.In, tl.Out),
        };
        if (range == _gifRange)
        {
            return;
        }

        GifRange = range;
        GifRangeChanged?.Invoke(this, range);
        SeekRequested?.Invoke(this, _gifDragEdge == 1 ? range.End : range.Start);
    }

    private void DrawGifRange(DrawingContext dc, Rect strip)
    {
        if (GifRangeRect is not { } rect || rect.Right < strip.Left || rect.Left > strip.Right)
        {
            return;
        }

        dc.PushClip(new RectangleGeometry(new Rect(strip.Left - 1, strip.Top, strip.Width + 2, strip.Height)));
        var frame = new Rect(rect.Left + 1, rect.Top + 1, Math.Max(1, rect.Width - 2), rect.Height - 2);
        var color = GifColor(_gifRangeIsSound);
        dc.DrawRectangle(EditorColors.Brush(color, 0.28), EditorColors.Pen(color, 2), frame);

        var text = new FormattedText(
            _gifLabel, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, GifFont, 11, GifTextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var width = text.Width + 12;

        // Kurze Bereiche sind schmaler als das Schild: es darf rechts rausschauen, aber nicht aus dem Filmstreifen.
        var left = Math.Clamp(rect.Left + 5, strip.Left + 3, Math.Max(strip.Left + 3, strip.Right - width - 3));
        var chip = new Rect(left, rect.Bottom - 5 - 17, width, 17);
        dc.DrawRectangle(EditorColors.Brush(color), null, chip);
        dc.DrawText(text, new Point(chip.Left + 6, chip.Top + (chip.Height - text.Height) / 2));
        dc.Pop();
    }
}

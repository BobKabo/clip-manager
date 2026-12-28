using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipManager.Recording;

/// <summary>Lautstärke-Regler mit Pegel daneben, geteilt und gefärbt wie im Mixer von OBS (grün, ab −20 dB gelb, ab −9 dB rot).</summary>
internal sealed class MeterFader : FrameworkElement
{
    private const double Bottom = -60, EdgeSpace = 10, BarWidth = 9, FallPerSecond = 24;
    private static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(2);

    private static readonly (double From, double To, Brush Off, Brush On)[] Zones =
    [
        (-60, -20, Frozen(0x1C, 0x6B, 0x34), Frozen(0x45, 0xDD, 0x74)),
        (-20, -9, Frozen(0x6D, 0x5A, 0x16), Frozen(0xF2, 0xC5, 0x3D)),
        (-9, 0, Frozen(0x6D, 0x1F, 0x28), Frozen(0xFF, 0x4B, 0x58)),
    ];

    private static readonly Brush MutedOff = Frozen(0x4C, 0x45, 0x50), MutedOn = Frozen(0x8C, 0x86, 0x91);

    private static Typeface Font => new(Theme.SiteTheme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(MeterFader),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Knopf, Schiene und Spitze: Schriftfarbe des Designs, damit man sie auch auf hellem Grund sieht.</summary>
    private static readonly DependencyProperty KnobProperty = DependencyProperty.Register("Knob", typeof(Brush), typeof(MeterFader),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty ScaleProperty = DependencyProperty.Register("Scale", typeof(Brush), typeof(MeterFader),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly double[] _shown = [-100, -100];
    private double _peak = -100, _value;
    private DateTime _peakAt, _last = DateTime.UtcNow;
    private bool _muted, _moving;

    /// <summary>Wo man den Knopf angefasst hat (Maus und Regler), damit er beim Ziehen nicht zur Maus springt.</summary>
    private double _grabbedAt, _grabbedKnob;

    public MeterFader()
    {
        Height = 190;
        SetResourceReference(KnobProperty, "SiteBoneBrush");
        SetResourceReference(ScaleProperty, "SiteMutedBrush");
        Focusable = true;
        FocusVisualStyle = null;
        SetResourceReference(AccentProperty, "SiteSignalBrush");
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    /// <summary>Regler wurde bewegt.</summary>
    public event Action<double>? Moved;

    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    /// <summary>In dB, ganz unten = −∞.</summary>
    public double Value
    {
        get => _value;
        set
        {
            _value = value;
            InvalidateVisual();
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            _muted = value;
            InvalidateVisual();
        }
    }

    /// <summary>Neue Spitzen links und rechts in dB. Rauf sofort, runter langsam, sonst flackert es nur.</summary>
    public void Show(double left, double right)
    {
        var now = DateTime.UtcNow;
        var fall = Math.Min(1, (now - _last).TotalSeconds) * FallPerSecond;
        _last = now;
        var before = (_shown[0], _shown[1], _peak);
        for (var i = 0; i < 2; i++)
        {
            _shown[i] = Math.Max(i == 0 ? left : right, _shown[i] - fall);
        }

        var top = Math.Max(_shown[0], _shown[1]);
        if (top >= _peak || now - _peakAt > HoldTime)
        {
            (_peak, _peakAt) = (top, now);
        }

        // In Ruhe nichts neu zeichnen
        if (before != (_shown[0], _shown[1], _peak) && (Math.Max(before.Item1, before.Item2) > Bottom || top > Bottom || before._peak > Bottom))
        {
            InvalidateVisual();
        }
    }

    private double Y(double db) => EdgeSpace + (ActualHeight - 2 * EdgeSpace) * (Math.Clamp(db, Bottom, 0) / Bottom);

    protected override void OnRender(DrawingContext d)
    {
        var (knob, scale) = ((Brush)GetValue(KnobProperty), (Brush)GetValue(ScaleProperty));
        d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var x = ActualWidth / 2 - 6;
        for (var i = 0; i < 2; i++)
        {
            foreach (var (from, to, off, on) in Zones)
            {
                var left = x + i * (BarWidth + 2);
                d.DrawRectangle(_muted ? MutedOff : off, null, new Rect(left, Y(to), BarWidth, Y(from) - Y(to) - 1));
                var top = Math.Min(to, _shown[i]);
                if (top > from)
                {
                    d.DrawRectangle(_muted ? MutedOn : on, null, new Rect(left, Y(top), BarWidth, Math.Max(0, Y(from) - Y(top) - 1)));
                }
            }
        }

        if (_peak > Bottom + 1)
        {
            d.DrawRectangle(knob, null, new Rect(x, Y(_peak) - 1, 2 * BarWidth + 2, 2));
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var db = 0; db >= Bottom; db -= 12)
        {
            var text = new FormattedText(db == 0 ? "0" : "−" + -db, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, 11, scale, dpi);
            d.DrawText(text, new Point(x + 2 * BarWidth + 10, Y(db) - text.Height / 2));
        }

        var rail = RailX;
        d.PushOpacity(0.2);
        d.DrawRectangle(knob, null, new Rect(rail - 1.5, EdgeSpace, 3, Math.Max(0, ActualHeight - 2 * EdgeSpace)));
        d.Pop();
        d.DrawRectangle(Accent, null, new Rect(rail - 1.5, Y(_value), 3, Math.Max(0, ActualHeight - EdgeSpace - Y(_value))));
        var place = new Rect(rail - 7, Y(_value) - 10, 14, 20);
        if (IsKeyboardFocused)
        {
            d.PushOpacity(0.5);
            d.DrawRoundedRectangle(null, new Pen(knob, 4), place, 2, 2);
            d.Pop();
        }

        d.DrawRoundedRectangle(knob, null, place, 2, 2);
    }

    /// <summary>Mitte der Schiene, auf der der Knopf sitzt.</summary>
    private double RailX => Math.Max(12, ActualWidth / 2 - 34);

    /// <summary>Nur der weiße Knopf lässt sich anfassen (mit etwas Rand), sonst verstellt man beim Klicken daneben die Lautstärke.</summary>
    private bool IsOnKnob(Point mouse) => Math.Abs(mouse.X - RailX) <= 11 && Math.Abs(mouse.Y - Y(_value)) <= 13;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var mouse = e.GetPosition(this);
        if (!IsOnKnob(mouse))
        {
            return;
        }

        Focus();
        if (e.ClickCount == 2)
        {
            Move(0); // Doppelklick = Standard, wie in OBS
        }
        else if (CaptureMouse())
        {
            (_grabbedAt, _grabbedKnob, _moving) = (mouse.Y, Y(_value), false);
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var mouse = e.GetPosition(this);
        if (!IsMouseCaptured)
        {
            Cursor = IsOnKnob(mouse) ? Cursors.SizeNS : null;
            return;
        }

        // Nur anklicken ändert noch nichts
        _moving |= Math.Abs(mouse.Y - _grabbedAt) >= 2;
        if (_moving)
        {
            Move(FromY(_grabbedKnob + mouse.Y - _grabbedAt));
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = e.Key switch { Key.Up or Key.Add => 0.5, Key.Down or Key.Subtract => -0.5, Key.PageUp => 3, Key.PageDown => -3, _ => 0.0 };
        if (step != 0)
        {
            Move(Math.Max(Bottom, _value) + step);
            e.Handled = true;
        }
    }

    private double FromY(double y) => Math.Round((y - EdgeSpace) / Math.Max(1, ActualHeight - 2 * EdgeSpace) * Bottom, 1);

    private void Move(double db)
    {
        db = Math.Min(0, db);
        Value = db <= Bottom ? double.NegativeInfinity : db;
        Moved?.Invoke(_value);
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

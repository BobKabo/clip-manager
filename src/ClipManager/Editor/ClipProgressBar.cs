using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipManager.Core.Media;
using ClipManager.Core.Settings;
using ClipManager.Splash;
using static ClipManager.Splash.SplashPainter;

namespace ClipManager.Editor;

/// <summary>
/// Ladebalken beim Exportieren und Hochladen: der Clip als kleine Zeitleiste, der Wolf reitet auf dem Abspielkopf,
/// hinter ihm leuchtet alles in Signalfarbe (Kev, 23.12.2026).
/// </summary>
public sealed class ClipProgressBar : FrameworkElement
{
    private const double WolfRoom = 62;
    private const double StripHeight = 40;
    private const double WaveHeight = 34;
    private const double Side = 24;

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ClipProgressBar), new PropertyMetadata(0.0, (d, _) => ((ClipProgressBar)d).ValueChanged()));

    private readonly SplashPainter _painter = new();
    private readonly Stopwatch _clock = new();
    private readonly bool _animate = SystemParameters.ClientAreaAnimation;
    private double _last;
    private double _shown;
    private bool _ticking;
    private ImageSource? _strip;
    private float[]? _peaks;
    private string _color = SiteColors.DefaultSignal;
    private string? _wolfColor;

    public ClipProgressBar()
    {
        Height = WolfRoom + StripHeight + 6 + WaveHeight + 4;
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Tick(IsVisible);
        Unloaded += (_, _) => Tick(false);
    }

    /// <summary>Fortschritt 0–1.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Filmstreifen (16 Bilder nebeneinander) und Lautstärke-Spitzen des Clips; ohne geht es auch.</summary>
    public void SetClip(ImageSource? strip, float[]? peaks)
    {
        _strip = strip ?? _strip;
        _peaks = peaks ?? _peaks;
        InvalidateVisual();
    }

    private void ValueChanged()
    {
        // Zurück auf Anfang (z.B. nach dem Export kommt das Hochladen): nicht rückwärts laufen
        if (Value < _shown || !_animate)
        {
            _shown = Math.Clamp(Value, 0, 1);
            InvalidateVisual();
        }
    }

    private void Tick(bool on)
    {
        if (on)
        {
            _color = App.Colors.Signal;
        }

        if (on == _ticking || (on && !_animate))
        {
            return;
        }

        _ticking = on;
        if (on)
        {
            _clock.Restart();
            _last = 0;
            _shown = Math.Clamp(Value, 0, 1);
            CompositionTarget.Rendering += OnFrame;
        }
        else
        {
            CompositionTarget.Rendering -= OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        // 30 Bilder pro Sekunde reichen, der Rechner hat beim Export genug zu tun.
        var now = _clock.Elapsed.TotalSeconds;
        var dt = now - _last;
        if (dt < 0.03)
        {
            return;
        }

        _last = now;
        _shown += (Math.Clamp(Value, 0, 1) - _shown) * (1 - Math.Exp(-Math.Min(dt, 0.2) * 6));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth - (2 * Side);
        if (width <= 10)
        {
            return;
        }

        var p = _painter;
        p.Begin(dc, VisualTreeHelper.GetDpi(this).DpiScaleX);
        var t = _clock.Elapsed.TotalSeconds;
        var head = Side + (width * _shown);
        var height = StripHeight + 6 + WaveHeight;
        var area = new Rect(Side, WolfRoom, width, height);

        Track(p, area, head, t, colored: false);
        if (_shown > 0.001)
        {
            using (p.Clip(Frozen(new RectangleGeometry(new Rect(Side, WolfRoom, head - Side, height)))))
            {
                Track(p, area, head, t, colored: true);
            }
        }

        p.Dc.DrawLine(Stroke(Solid(SiteColors.Bone), 2.5), new Point(head, WolfRoom - 6), new Point(head, WolfRoom + height));

        // Der Wolf schaut nach rechts (gespiegelt) und hüpft, solange es läuft.
        var running = _animate && Value < 1;
        var hop = running ? Math.Abs(Math.Sin(t * 7)) * 7 : 0;
        if (_color != _wolfColor)
        {
            _wolfColor = _color;
            p.Forget();
        }

        using (p.At(head, WolfRoom - 31 - hop, -1, 1, running ? Math.Sin(t * 7) * -4 : 0))
        {
            p.Sprite("wolf", 0, 0, 76, 76, new SplashPainter.Layer(
                s =>
                {
                    using (s.Logo(0, 0, 50))
                    {
                        s.Line(Outline, Solid(SiteColors.Ink), 46);
                        s.Fill(Outline, Solid(SiteColors.Ink));
                    }
                }), new SplashPainter.Layer(s =>
                {
                    using (s.Logo(0, 0, 50))
                    {
                        s.Fill(AllWolf, Solid(_color));
                    }
                }));
        }
    }

    private void Track(SplashPainter p, Rect area, double head, double t, bool colored)
    {
        var strip = new Rect(area.X, area.Y, area.Width, StripHeight);
        using (p.Clip(Frozen(new RectangleGeometry(strip))))
        {
            p.Dc.DrawRectangle(Solid(App.Colors.Well), null, strip);
            if (_strip != null)
            {
                p.Dc.DrawImage(_strip, strip);
            }
            else if (colored)
            {
                p.Dc.DrawRectangle(Solid(_color, 0.55), null, strip);
            }

            if (!colored)
            {
                p.Dc.DrawRectangle(Solid(SiteColors.Ink, 0.78), null, strip);
            }
        }

        var brush = Solid(colored ? _color : App.Colors.Line);
        var bars = (int)(area.Width / 4.5);
        var middle = area.Bottom - (WaveHeight / 2);
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            for (var i = 0; i < bars; i++)
            {
                var x = area.X + (i * area.Width / bars);
                var loud = _peaks is { Length: > 0 }
                    ? Waveform.DisplayHeight(_peaks[(int)((long)i * _peaks.Length / bars)])
                    : (0.15 + (0.85 * Math.Abs(Math.Sin(i * 0.21) * Math.Sin(i * 0.67)))) * (0.5 + (0.5 * Rnd(i)));
                // Rund um den Abspielkopf zappeln die Balken
                var near = colored && _animate ? 1 + (0.4 * Math.Exp(-Math.Pow((x - head) / 30, 2)) * Math.Sin((t * 22) + i)) : 1;
                var h = Math.Clamp(loud * near, 0.05, 1) * WaveHeight / 2;
                g.BeginFigure(new Point(x, middle - h), true, true);
                g.LineTo(new Point(x + 3, middle - h), false, false);
                g.LineTo(new Point(x + 3, middle + h), false, false);
                g.LineTo(new Point(x, middle + h), false, false);
            }
        }

        p.Fill(Frozen(shape), brush);
    }

    /// <summary>Filmstreifen-Datei laden, ohne sie offen zu halten.</summary>
    public static ImageSource? LoadStrip(string? path)
    {
        if (path == null)
        {
            return null;
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path);
        image.EndInit();
        return Frozen(image);
    }
}

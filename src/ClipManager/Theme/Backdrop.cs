using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipManager.Core.Settings;
using ClipManager.Core.Theme;

namespace ClipManager.Theme;

/// <summary>
/// Hintergrund wie auf eyt.to: zwei weiche Lichtflecken und darüber ein Raster aus kleinen Zeichen, das langsam wandert,
/// der Maus folgt und Schrift ausweicht (<see cref="CalmProperty"/>). Gezeichnet wird nur, was sich ändert:
/// jedes Zeichen gibt es einmal als fertiges Bild, geänderte Felder werden daraus kopiert.
/// </summary>
public sealed class Backdrop : FrameworkElement
{
    /// <summary>Kantenlänge eines Felds.</summary>
    private const double Cell = 24;

    private static readonly List<WeakReference<FrameworkElement>> CalmElements = new();

    /// <summary>Um dieses Element herum bleibt der Hintergrund ruhig (für Schrift, die direkt darauf steht).</summary>
    public static readonly DependencyProperty CalmProperty = DependencyProperty.RegisterAttached(
        "Calm", typeof(bool), typeof(Backdrop), new PropertyMetadata(false, OnCalmChanged));

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _restTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(12) };
    private GlyphField? _field;
    private WriteableBitmap? _image;
    private byte[][] _glyphs = Array.Empty<byte[]>();
    private int _pixels;
    private double _dpi = 1;
    private Window? _window;
    private DateTime _lastCalm;
    private DateTime _lastTick;
    private SiteColors _colors = SiteColors.From(null);
    private bool _moving = true;
    private bool _glow = true;
    private bool _grid = true;

    public Backdrop()
    {
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => Step();
        // Ohne Maus oder Tastatur kommt das Raster zur Ruhe, sonst rechnet Clippy die ganze Zeit nebenher
        _restTimer.Tick += (_, _) =>
        {
            _restTimer.Stop();
            _timer.Stop();
        };
        Loaded += (_, _) => Attach(Window.GetWindow(this));
        Unloaded += (_, _) => Attach(null);
        IsVisibleChanged += (_, _) => UpdateTimer();
    }

    public static bool GetCalm(DependencyObject element) => (bool)element.GetValue(CalmProperty);

    public static void SetCalm(DependencyObject element, bool value) => element.SetValue(CalmProperty, value);

    /// <summary>Aus = Standbild (im Editor, damit das Video die ganze Rechenzeit bekommt).</summary>
    public bool Moving
    {
        get => _moving;
        set
        {
            _moving = value;
            UpdateTimer();
            // Auch das Standbild muss der neuen Seite ausweichen, sobald sie steht
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_field != null && !_moving)
                {
                    MarkCalm();
                    _field.Step(0);
                    Copy();
                }
            }), DispatcherPriority.ContextIdle);
        }
    }

    /// <summary>Lichtflecken zeigen (aus, wenn ein eigener Farbverlauf dahinter liegt).</summary>
    public bool Glow
    {
        get => _glow;
        set
        {
            _glow = value;
            InvalidateVisual();
        }
    }

    /// <summary>Raster aus Zeichen zeigen.</summary>
    public bool Grid
    {
        get => _grid;
        set
        {
            _grid = value;
            InvalidateVisual();
        }
    }

    public void SetColors(SiteColors colors)
    {
        _colors = colors;
        Rebuild();
    }

    private static void OnCalmChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        CalmElements.RemoveAll(r => !r.TryGetTarget(out var target) || ReferenceEquals(target, element));
        if (e.NewValue is true)
        {
            CalmElements.Add(new WeakReference<FrameworkElement>(element));
        }
    }

    private void Attach(Window? window)
    {
        if (_window != null)
        {
            _window.Activated -= OnWindowActive;
            _window.Deactivated -= OnWindowActive;
            _window.PreviewMouseMove -= OnMouseMove;
            _window.PreviewKeyDown -= OnWindowActive;
            _window.PreviewMouseWheel -= OnWindowActive;
        }

        _window = window;
        if (window != null)
        {
            window.Activated += OnWindowActive;
            window.Deactivated += OnWindowActive;
            window.PreviewMouseMove += OnMouseMove;
            window.PreviewKeyDown += OnWindowActive;
            window.PreviewMouseWheel += OnWindowActive;
        }

        UpdateTimer();
    }

    private void OnWindowActive(object? sender, EventArgs e) => UpdateTimer();

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        UpdateTimer();
        if (_timer.IsEnabled)
        {
            var p = e.GetPosition(this);
            _field?.Heat(p.X / Cell, p.Y / Cell);
        }
    }

    /// <summary>Bewegt sich nur im aktiven Fenster, solange man etwas tut, und nur, wenn Windows-Animationen an sind.</summary>
    private void UpdateTimer()
    {
        var run = _moving && IsVisible && _window is { IsActive: true } && SystemParameters.ClientAreaAnimation;
        _restTimer.Stop();
        _restTimer.IsEnabled = run;
        if (run != _timer.IsEnabled)
        {
            _timer.IsEnabled = run;
            _lastTick = DateTime.UtcNow;
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Rebuild();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Rebuild();
    }

    private void Rebuild()
    {
        if (ActualWidth < 1 || ActualHeight < 1)
        {
            return;
        }

        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _pixels = Math.Max(8, (int)Math.Round(Cell * _dpi));
        var columns = (int)Math.Ceiling(ActualWidth / Cell);
        var rows = (int)Math.Ceiling(ActualHeight / Cell);
        _field = new GlyphField(columns, rows, _field?.Time ?? GlyphField.StartTime);
        _glyphs = RenderGlyphs();
        var dpi = 96.0 * _pixels / Cell;
        _image = new WriteableBitmap(columns * _pixels, rows * _pixels, dpi, dpi, PixelFormats.Pbgra32, null);
        MarkCalm();
        _field.Step(0);
        Copy();
        InvalidateVisual();
    }

    private void Step()
    {
        if (_field == null)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastCalm).TotalSeconds > 0.2)
        {
            MarkCalm();
        }

        _field.Step(Math.Min(0.1, (now - _lastTick).TotalSeconds));
        _lastTick = now;
        Copy();
    }

    private void MarkCalm()
    {
        _lastCalm = DateTime.UtcNow;
        _field!.ClearCalm();
        foreach (var reference in CalmElements)
        {
            if (!reference.TryGetTarget(out var element) || !element.IsVisible || element.ActualWidth <= 0 || !IsUnder(element))
            {
                continue;
            }

            var box = element.TransformToVisual(this).TransformBounds(new Rect(element.RenderSize));
            _field.Calm(box.Left / Cell, box.Top / Cell, box.Right / Cell, box.Bottom / Cell);
        }
    }

    private bool IsUnder(Visual element) => _window != null && _window.IsAncestorOf(element) && _window.IsAncestorOf(this);

    private void Copy()
    {
        var stride = _pixels * 4;
        foreach (var (column, row, glyph) in _field!.Changes)
        {
            _image!.WritePixels(new Int32Rect(column * _pixels, row * _pixels, _pixels, _pixels), _glyphs[glyph], stride, 0);
        }
    }

    /// <summary>Jedes Zeichen einmal in der richtigen Farbe und Bildschirmauflösung. Nummer 0 ist das leere Feld.</summary>
    private byte[][] RenderGlyphs()
    {
        var stride = _pixels * 4;
        var result = new List<byte[]> { new byte[stride * _pixels] };
        var scale = _pixels * 0.72 / 16;
        var offset = _pixels * 0.14;
        for (var i = 0; i < GlyphField.Glyphs.Count; i++)
        {
            var (path, line) = GlyphField.Glyphs[i];
            var strength = Math.Min(1, (double)i / GlyphField.Levels);
            var brush = SiteTheme.Brush(SiteColors.Mix(_colors.Ink, _colors.Signal, 0.3 + (0.36 * strength)));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, offset, offset));
                var shape = Geometry.Parse(path);
                dc.DrawGeometry(line > 0 ? null : brush, line > 0 ? new Pen(brush, line) : null, shape);
            }

            var bitmap = new RenderTargetBitmap(_pixels, _pixels, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var bytes = new byte[stride * _pixels];
            bitmap.CopyPixels(bytes, stride, 0);
            result.Add(bytes);
        }

        return result.ToArray();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        if (_glow)
        {
            var max = Math.Max(w, h);
            var light = LightBrush();
            dc.DrawEllipse(light, null, new Point(0.30 * max, 0.10 * max), 0.65 * max, 0.55 * max);
            dc.DrawEllipse(light, null, new Point(w - (0.25 * max), h - (0.05 * max)), 0.65 * max, 0.55 * max);
        }

        if (_grid && _image != null)
        {
            dc.DrawImage(_image, new Rect(0, 0, _image.Width, _image.Height));
        }

        dc.Pop();
    }

    private RadialGradientBrush LightBrush()
    {
        var signal = (Color)ColorConverter.ConvertFromString(_colors.Signal);
        Color At(double alpha) => Color.FromArgb((byte)Math.Round(alpha * 255), signal.R, signal.G, signal.B);
        var brush = new RadialGradientBrush(new GradientStopCollection
        {
            new(At(0.13), 0), new(At(0.06), 0.48), new(At(0), 1),
        });
        brush.Freeze();
        return brush;
    }
}

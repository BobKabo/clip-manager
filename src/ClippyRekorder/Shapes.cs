using System.Windows;
using System.Windows.Media;

namespace ClippyRekorder;

/// <summary>Balken aus einzelnen Strichen. Zeichnet nur neu, wenn sich <see cref="Value"/> ändert.</summary>
internal sealed class SegmentBar : FrameworkElement
{
    private const double Dash = 5;
    private const double Gap = 3;

    public static readonly DependencyProperty ValueProperty = Register<double>(nameof(Value));
    public static readonly DependencyProperty FillProperty = Register<Brush>(nameof(Fill));
    public static readonly DependencyProperty TrackProperty = Register<Brush>(nameof(Track));

    /// <summary>0 bis 1.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        // Auf ganze Bildschirmpunkte runden, sonst werden die Striche bei 125 % und 150 % verschieden breit
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var dash = Math.Round(Dash * scale) / scale;
        var step = dash + Math.Round(Gap * scale) / scale;
        var count = (int)((ActualWidth + step - dash) / step);
        var filled = (int)Math.Round(Value * count);
        for (var i = 0; i < count; i++)
        {
            dc.DrawRectangle(i < filled ? Fill : Track, null, new Rect(i * step, 0, dash, ActualHeight));
        }
    }

    private static DependencyProperty Register<T>(string name) =>
        DependencyProperty.Register(name, typeof(T), typeof(SegmentBar), new FrameworkPropertyMetadata(default(T), FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>Vier Ecken wie im Sucher einer Kamera: um den Zustand und als Tastatur-Fokus.</summary>
internal sealed class CornerBrackets : FrameworkElement
{
    private const double Thickness = 3;

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(CornerBrackets), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    /// <summary>Länge der Schenkel.</summary>
    public double Arm { get; set; } = 10;

    protected override void OnRender(DrawingContext dc)
    {
        var pen = new Pen(Stroke, Thickness);
        pen.Freeze();
        var (right, bottom) = (ActualWidth - Thickness / 2, ActualHeight - Thickness / 2);
        const double near = Thickness / 2;
        Corner(near, near, 1, 1);
        Corner(right, near, -1, 1);
        Corner(near, bottom, 1, -1);
        Corner(right, bottom, -1, -1);

        void Corner(double x, double y, int inX, int inY)
        {
            var angle = new StreamGeometry();
            using (var path = angle.Open())
            {
                path.BeginFigure(new Point(x + inX * Arm, y), isFilled: false, isClosed: false);
                path.PolyLineTo([new Point(x, y), new Point(x, y + inY * Arm)], isStroked: true, isSmoothJoin: false);
            }

            angle.Freeze();
            dc.DrawGeometry(null, pen, angle);
        }
    }
}

/// <summary>Das Zeichen-Raster von eyt.to als stehendes Bild: wird einmal gezeichnet und kostet danach nichts.</summary>
internal sealed class GlyphRaster : FrameworkElement
{
    private const double Cell = 24;

    // Von leise nach laut, jeweils in einem Kästchen von -4 bis 4
    private static readonly Geometry[] Glyphs =
    [
        Geometry.Parse("M0,-1 V1"),
        Geometry.Parse("M0,-4 V-2 M0,2 V4"),
        Geometry.Parse("M-3,3 L3,-3"),
        Geometry.Parse("M-4,0 H4 M0,-4 V4"),
        Geometry.Parse("M-4,-2 L0,3 L4,-2"),
        Geometry.Parse("M-4,-4 H4 V4 H-4 Z"),
    ];

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(GlyphRaster), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var pen = new Pen(Stroke, 1.5);
        pen.Freeze();
        for (var row = 0; row * Cell < ActualHeight; row++)
        {
            // Von rechts gezählt, damit das Muster beim Verbreitern in der Ecke bleibt
            for (var column = 0; column * Cell < ActualWidth; column++)
            {
                var wave = Math.Sin(column * 0.55 + 0.6) * Math.Cos(row * 0.7 - 0.4) + Math.Sin((column + row) * 0.35) * 0.5;
                var level = (int)Math.Floor(wave * 5);
                if (level < 0)
                {
                    continue;
                }

                dc.PushTransform(new TranslateTransform(ActualWidth - (column + 0.5) * Cell, (row + 0.5) * Cell));
                dc.DrawGeometry(null, pen, Glyphs[Math.Min(level, Glyphs.Length - 1)]);
                dc.Pop();
            }
        }
    }
}

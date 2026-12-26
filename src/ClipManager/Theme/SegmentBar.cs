using System.Windows;
using System.Windows.Media;

namespace ClipManager.Theme;

/// <summary>Balken aus kleinen senkrechten Strichen wie die Bewertungen auf eyt.to. Der gefüllte Teil leuchtet im Signal.</summary>
public sealed class SegmentBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(SegmentBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(SegmentBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RestProperty = DependencyProperty.Register(
        nameof(Rest), typeof(Brush), typeof(SegmentBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Tick = 4;
    private const double Gap = 2;

    public SegmentBar()
    {
        SetResourceReference(FillProperty, "SiteSignalBrush");
        SetResourceReference(RestProperty, "SiteLineBrush");
        Height = 12;
        SnapsToDevicePixels = true;
    }

    /// <summary>Wie viel davon gefüllt ist (0–1).</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? Rest
    {
        get => (Brush?)GetValue(RestProperty);
        set => SetValue(RestProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var count = (int)((ActualWidth + Gap) / (Tick + Gap));
        var value = double.IsFinite(Value) ? Math.Clamp(Value, 0, 1) : 0;
        // Ist überhaupt etwas da, leuchtet mindestens ein Strich
        var lit = value > 0 ? Math.Max(1, (int)Math.Round(value * count)) : 0;
        for (var i = 0; i < count; i++)
        {
            dc.DrawRectangle(i < lit ? Fill : Rest, null, new Rect(i * (Tick + Gap), 0, Tick, ActualHeight));
        }
    }
}

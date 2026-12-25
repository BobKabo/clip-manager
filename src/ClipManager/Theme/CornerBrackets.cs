using System.Windows;
using System.Windows.Media;

namespace ClipManager.Theme;

/// <summary>Vier Ecken in Signalfarbe rund um ein Element, wie der Mauszeiger auf eyt.to, wenn er einrastet.</summary>
public sealed class CornerBrackets : FrameworkElement
{
    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(
        nameof(Brush), typeof(Brush), typeof(CornerBrackets), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public CornerBrackets()
    {
        SetResourceReference(BrushProperty, "SiteSignalBrush");
        IsHitTestVisible = false;
    }

    public Brush? Brush
    {
        get => (Brush?)GetValue(BrushProperty);
        set => SetValue(BrushProperty, value);
    }

    public double Arm { get; set; } = 18;

    public double Line { get; set; } = 3;

    protected override void OnRender(DrawingContext dc)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        var arm = Math.Min(Arm, Math.Min(w, h) / 2);
        foreach (var (x, y) in new[] { (0.0, 0.0), (1.0, 0.0), (0.0, 1.0), (1.0, 1.0) })
        {
            dc.DrawRectangle(Brush, null, new Rect(x * (w - arm), y * (h - Line), arm, Line));
            dc.DrawRectangle(Brush, null, new Rect(x * (w - Line), y * (h - arm), Line, arm));
        }
    }
}

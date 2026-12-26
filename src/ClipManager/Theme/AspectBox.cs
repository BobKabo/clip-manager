using System.Windows;
using System.Windows.Controls;

namespace ClipManager.Theme;

/// <summary>Nimmt die ganze Breite und macht sich im festen Verhältnis dazu hoch (für Vorschaubilder in 16:9).</summary>
public sealed class AspectBox : Decorator
{
    public double Ratio { get; set; } = 16.0 / 9;

    protected override Size MeasureOverride(Size constraint)
    {
        var size = new Size(constraint.Width, constraint.Width / Ratio);
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }
}

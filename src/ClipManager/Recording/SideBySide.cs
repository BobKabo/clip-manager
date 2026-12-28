using System.Windows;
using System.Windows.Controls;

namespace ClipManager.Recording;

/// <summary>
/// Zwei Spalten, wenn genug Platz ist, sonst alles untereinander. Das erste Element steht links, jedes weitere kommt in die Spalte, die gerade
/// kürzer ist. Mit <see cref="RightWidth"/> steht nur das zweite rechts.
/// </summary>
internal sealed class SideBySide : Panel
{
    private readonly List<Rect> _places = [];

    /// <summary>Ab dieser Breite nebeneinander.</summary>
    public double Threshold { get; set; } = 1000;

    /// <summary>Feste Breite der rechten Spalte, 0 = beide gleich breit.</summary>
    public double RightWidth { get; set; }

    public double Gap { get; set; } = 12;

    protected override Size MeasureOverride(Size available)
    {
        _places.Clear();
        var width = double.IsInfinity(available.Width) ? Threshold - 1 : available.Width;
        var wide = width >= Threshold && InternalChildren.OfType<UIElement>().Count(c => c.Visibility != Visibility.Collapsed) > 1;
        var right = !wide ? 0 : RightWidth > 0 ? RightWidth : Math.Floor((width - Gap) / 2);
        var left = wide ? width - Gap - right : width;
        double leftHeight = 0, rightHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                _places.Add(default);
                continue;
            }

            var atRight = wide && (RightWidth > 0 ? child == InternalChildren[1] : leftHeight > rightHeight);
            child.Measure(new Size(atRight ? right : left, double.PositiveInfinity));
            var height = child.DesiredSize.Height;
            _places.Add(atRight ? new Rect(left + Gap, rightHeight, right, height) : new Rect(0, leftHeight, left, height));
            if (atRight)
            {
                rightHeight += height;
            }
            else
            {
                leftHeight += height;
            }
        }

        return new Size(width, Math.Max(leftHeight, rightHeight));
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(i < _places.Count ? _places[i] : default);
        }

        return final;
    }
}

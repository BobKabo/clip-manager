using System.Windows;
using System.Windows.Controls;

namespace ClipManager.Views;

/// <summary>
/// Karten in zwei Spalten, wenn genug Platz ist, sonst untereinander in der Reihenfolge aus dem XAML.
/// Die Spalte steht fest (<c>Column</c>), damit beim Auf- und Zuklappen keine Karte auf die andere Seite springt.
/// </summary>
public sealed class ColumnsPanel : Panel
{
    public static readonly DependencyProperty ColumnProperty = DependencyProperty.RegisterAttached(
        "Column", typeof(int), typeof(ColumnsPanel), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty WideProperty = DependencyProperty.RegisterAttached(
        "Wide", typeof(bool), typeof(ColumnsPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>Ab dieser Breite nebeneinander.</summary>
    public double TwoFrom { get; set; } = 1000;

    public double Gap { get; set; } = 18;

    public static int GetColumn(DependencyObject element) => (int)element.GetValue(ColumnProperty);

    public static void SetColumn(DependencyObject element, int value) => element.SetValue(ColumnProperty, value);

    /// <summary>Über beide Spalten; was danach kommt, beginnt darunter.</summary>
    public static bool GetWide(DependencyObject element) => (bool)element.GetValue(WideProperty);

    public static void SetWide(DependencyObject element, bool value) => element.SetValue(WideProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? TwoFrom : availableSize.Width;
        return new Size(width, Place(width, (child, slot) =>
        {
            child.Measure(new Size(slot, double.PositiveInfinity));
        }, null));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, null, (child, place) => child.Arrange(place));
        return finalSize;
    }

    /// <summary>Verteilt die Karten und gibt die Gesamthöhe zurück.</summary>
    private double Place(double width, Action<UIElement, double>? measure, Action<UIElement, Rect>? arrange)
    {
        var two = width >= TwoFrom;
        var half = Math.Max(0, (width - Gap) / 2);
        var (left, right) = (0.0, 0.0);
        foreach (UIElement child in InternalChildren)
        {
            var wide = !two || GetWide(child);
            var second = !wide && GetColumn(child) == 1;
            var slot = wide ? width : half;
            measure?.Invoke(child, slot);
            var height = child.DesiredSize.Height;
            var top = wide ? Math.Max(left, right) : second ? right : left;
            // Ausgeblendetes darf die Spalten nicht auf gleiche Höhe ziehen
            if (child.Visibility == Visibility.Collapsed)
            {
                arrange?.Invoke(child, new Rect(0, top, slot, 0));
                continue;
            }

            arrange?.Invoke(child, new Rect(second ? half + Gap : 0, top, slot, height));
            if (wide || !second)
            {
                left = top + height;
            }

            if (wide || second)
            {
                right = top + height;
            }
        }

        return Math.Max(left, right);
    }
}

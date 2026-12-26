using System.Windows;
using System.Windows.Media;

namespace ClipManager.Theme;

/// <summary>Zusatz-Eigenschaften für die Knopf-Stile: Farbe und Höhe der dicken Unterkante.</summary>
public static class Look
{
    public static readonly DependencyProperty EdgeProperty = DependencyProperty.RegisterAttached(
        "Edge", typeof(Brush), typeof(Look), new PropertyMetadata(null));

    /// <summary>
    /// Abstand der Unterkante. Unten negativ: sie ragt unter den Knopf und braucht im Layout keinen Platz (wie ein CSS-Schatten).
    /// Oben eingerückt, damit sie beim Drücken nicht über dem Knopf herausschaut.
    /// </summary>
    public static readonly DependencyProperty DepthProperty = DependencyProperty.RegisterAttached(
        "Depth", typeof(Thickness), typeof(Look), new PropertyMetadata(new Thickness(0, 10, 0, -4)));

    public static Brush? GetEdge(DependencyObject element) => (Brush?)element.GetValue(EdgeProperty);

    public static void SetEdge(DependencyObject element, Brush? value) => element.SetValue(EdgeProperty, value);

    public static Thickness GetDepth(DependencyObject element) => (Thickness)element.GetValue(DepthProperty);

    public static void SetDepth(DependencyObject element, Thickness value) => element.SetValue(DepthProperty, value);
}

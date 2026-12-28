using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClipManager.Theme;

namespace ClipManager.Views;

/// <summary>Vorlagen für Farbfelder in den Einstellungen: eckig, gewählt = Ecken im Signal drumherum.</summary>
internal static class Swatches
{
    public static ControlTemplate Template(Brush brush, bool selected = false)
    {
        var root = new FrameworkElementFactory(typeof(Grid));
        root.AppendChild(Field(brush));
        if (selected)
        {
            var corners = new FrameworkElementFactory(typeof(CornerBrackets));
            corners.SetValue(FrameworkElement.MarginProperty, new Thickness(-5));
            root.AppendChild(corners);
        }

        return WithHover(new ControlTemplate(typeof(Button)) { VisualTree = root });
    }

    /// <summary>Breites Feld (Farbverlauf, Mischung) mit dem Namen darunter.</summary>
    public static ControlTemplate Named(Brush brush, string name, double width, double height)
    {
        var field = Field(brush);
        field.SetValue(FrameworkElement.WidthProperty, width);
        field.SetValue(FrameworkElement.HeightProperty, height);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetValue(TextBlock.TextProperty, name);
        label.SetValue(TextBlock.FontSizeProperty, 12.0);
        label.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 5, 0, 0));
        label.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        label.SetResourceReference(TextBlock.ForegroundProperty, "SiteMutedBrush");
        var root = new FrameworkElementFactory(typeof(StackPanel));
        root.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
        root.AppendChild(field);
        root.AppendChild(label);
        return WithHover(new ControlTemplate(typeof(Button)) { VisualTree = root });
    }

    /// <summary>Feld, das seinen Inhalt zeigt (Icon, Vorschau eines Designs); gewählt = Ecken ringsum.</summary>
    public static ControlTemplate Tile(bool selected)
    {
        var field = Field(Brushes.Transparent);
        field.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var root = new FrameworkElementFactory(typeof(Grid));
        root.AppendChild(field);
        if (selected)
        {
            var corners = new FrameworkElementFactory(typeof(CornerBrackets));
            corners.SetValue(FrameworkElement.MarginProperty, new Thickness(-5));
            root.AppendChild(corners);
        }

        return WithHover(new ControlTemplate(typeof(Button)) { VisualTree = root });
    }

    private static FrameworkElementFactory Field(Brush brush)
    {
        var field = new FrameworkElementFactory(typeof(Border), "Field");
        field.SetValue(Border.BackgroundProperty, brush);
        field.SetResourceReference(Border.CornerRadiusProperty, "SiteCorner4");
        field.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        field.SetResourceReference(Border.BorderBrushProperty, "SiteSideBrush");
        return field;
    }

    private static ControlTemplate WithHover(ControlTemplate template)
    {
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("SiteBoneBrush"), "Field"));
        over.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "Field"));
        template.Triggers.Add(over);
        return template;
    }
}

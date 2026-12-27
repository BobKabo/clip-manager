using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ClipManager.Recording;

/// <summary>Große Kachel zum Auswählen, Aussehen in ChoiceTile.xaml.</summary>
internal static class ChoiceTile
{
    public static void Add(UniformGrid grid, string group, string title, string hint, string extra, bool selected, Action chosen)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text(title, "TileTitle"));
        panel.Children.Add(Text(hint, "TileHint"));
        if (extra.Length > 0)
        {
            var line = Text(extra, "TileHint");
            line.Margin = new Thickness(0, 6, 0, 0);
            line.SetResourceReference(TextBlock.ForegroundProperty, "AccentFillColorDefaultBrush");
            panel.Children.Add(line);
        }

        var tile = new RadioButton { GroupName = group, Content = panel, IsChecked = selected };
        tile.SetResourceReference(FrameworkElement.StyleProperty, "ChoiceTile");
        System.Windows.Automation.AutomationProperties.SetName(tile, title);
        tile.Click += (_, _) => chosen();
        grid.Children.Add(tile);
    }

    private static TextBlock Text(string text, string style)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }
}

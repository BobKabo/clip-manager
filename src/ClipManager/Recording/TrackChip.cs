using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClipManager.Recording;

/// <summary>Eine Tonspur als kleines Kästchen mit Nummer in der Farbe aus dem Editor.</summary>
internal static class TrackChip
{
    /// <param name="track">Ab 0.</param>
    /// <param name="note">Steht blass dahinter, z. B. „Ton da“.</param>
    public static Border Create(int track, string name, string note = "")
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(App.Settings.TrackColor(track))),
            Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock
            {
                Text = (track + 1).ToString(),
                Foreground = Brushes.Black,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        if (note.Length > 0)
        {
            row.Children.Add(new TextBlock { Text = note, Margin = new Thickness(8, 0, 0, 0), Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });
        }

        var chip = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 12, 6), Margin = new Thickness(0, 0, 8, 8), Child = row };
        chip.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        return chip;
    }
}

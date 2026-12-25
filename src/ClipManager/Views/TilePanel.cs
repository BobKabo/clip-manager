using System.Windows;
using System.Windows.Controls;
using ClipManager.Core.Library;

namespace ClipManager.Views;

/// <summary>
/// Raster für die Clip-Kacheln: so viele Spalten wie passen, die Kacheln werden so breit, dass sie die ganze Zeile
/// füllen und links und rechts bündig mit der Überschrift abschließen. Die Höhe bestimmt die Kachel selbst.
/// </summary>
public sealed class TilePanel : Panel
{
    /// <summary>Mindestplatz pro Kachel inkl. Abstand.</summary>
    public const double SlotWidth = 280;

    public const double Gap = 24;

    /// <summary>Abstand zwischen den Reihen.</summary>
    public const double RowGap = 32;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? SlotWidth * Math.Max(1, InternalChildren.Count) : availableSize.Width;
        var (columns, tileWidth) = LibraryQuery.FillColumns(width, SlotWidth, Gap);
        double height = 0, rowHeight = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(tileWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if ((i + 1) % columns == 0 || i == InternalChildren.Count - 1)
            {
                height += rowHeight + RowGap;
                rowHeight = 0;
            }
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, tileWidth) = LibraryQuery.FillColumns(finalSize.Width, SlotWidth, Gap);
        double y = 0;
        for (var rowStart = 0; rowStart < InternalChildren.Count; rowStart += columns)
        {
            var row = InternalChildren.Cast<UIElement>().Skip(rowStart).Take(columns).ToList();
            var rowHeight = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Count; i++)
            {
                row[i].Arrange(new Rect(i * (tileWidth + Gap), y, tileWidth, rowHeight));
            }

            y += rowHeight + RowGap;
        }

        return finalSize;
    }
}

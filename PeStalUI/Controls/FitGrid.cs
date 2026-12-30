using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace PeStalUI.Controls;

/// <summary>
/// Equal tiles that all fit in the space there is, without scrolling: it picks the number of columns that leaves them
/// largest. When they get too low for a picture the items control gets the class "names" and shows only the names.
/// </summary>
public sealed class FitGrid : Panel
{
    const double Gap = 4, WidestTile = 150, TallestTile = 92, LowestPicture = 38;
    // The narrowest tile that still reads well: long names shrink to fit

    const double NarrowestTile = 64;

    // A tile's width counts for less than its height: names are short, pictures are wide
    const double Shape = 1.7;

    int columns = 1;
    Size tile;

    protected override Size MeasureOverride(Size availableSize)
    {
        int count = Children.Count;
        if (count == 0) return default;

        double width = double.IsInfinity(availableSize.Width) ? WidestTile * 4 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? TallestTile * count : availableSize.Height;
        double best = 0;

        for (int tried = 2; tried <= 8; tried++)
        {
            int rows = (count + tried - 1) / tried;
            Size size = new(Math.Floor(Math.Min(WidestTile, (width - Gap * (tried - 1)) / tried)),
                Math.Floor(Math.Min(TallestTile, (height - Gap * (rows - 1)) / rows)));
            if (tried > 2 && size.Width < NarrowestTile) break;
            double score = Math.Min(size.Width / Shape, size.Height);

            if (score <= best) continue;
            (best, columns, tile) = (score, tried, size);
        }

        if (this.FindAncestorOfType<ItemsControl>() is { } list) list.Classes.Set("names", tile.Height < LowestPicture);
        foreach (Control child in Children) child.Measure(tile);

        int filled = (count + columns - 1) / columns;
        return new Size(Math.Min(count, columns) * (tile.Width + Gap) - Gap, filled * (tile.Height + Gap) - Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int i = 0; i < Children.Count; i++)
            Children[i].Arrange(new Rect(new Point(i % columns * (tile.Width + Gap), i / columns * (tile.Height + Gap)), tile));

        return finalSize;
    }
}

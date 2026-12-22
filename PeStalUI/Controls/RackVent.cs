using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>Two offset rows of recessed slots along the EQ and effects panels.</summary>
public sealed class RackVent : Control
{
    static readonly IBrush Shadow = Brush.Parse("#101013");
    static readonly IBrush Edge = Brush.Parse("#4B4B4E");

    public override void Render(DrawingContext context)
    {
        for (int row = 0; row < 2; row++)
        {
            double y = 1 + row * 5;
            for (double x = 1 + row * 7; x + 10 < Bounds.Width; x += 14)
            {
                context.DrawRectangle(Edge, null, new Rect(x, y + 1, 10, 3), 1.5, 1.5);
                context.DrawRectangle(Shadow, null, new Rect(x, y, 10, 3), 1.5, 1.5);
            }
        }
    }
}

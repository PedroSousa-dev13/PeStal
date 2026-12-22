using System.Collections.Concurrent;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>
/// The hardware artwork behind a tab: an original, procedurally drawn faceplate (gunmetal frame, mesh grille,
/// glowing red valves, rivets) so PeStal's "rig" has the presence of a real amp head without reusing any
/// third-party art. One control, several faces: amp, cab, tone, tuner, fx.
/// </summary>
public class Faceplate : Control
{
    public static readonly StyledProperty<string?> VariantProperty =
        AvaloniaProperty.Register<Faceplate, string?>(nameof(Variant), "amp");

    public string? Variant
    {
        get => GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    static Faceplate()
    {
        AffectsRender<Faceplate>(VariantProperty);
    }

    // ---- palette ----

    static readonly Color Amber = Color.Parse("#FF3942");
    static readonly Color AmberLight = Color.Parse("#FFE0A8");
    static readonly Color AmberDeep = Color.Parse("#8F4A12");

    static Color Alpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
    static Color Hex(string hex) => Color.Parse(hex);

    // Brushes are cached so a Render does not allocate new gradient/solid brushes every draw (A7).
    static readonly ConcurrentDictionary<string, IBrush> BrushCache = new();

    static IBrush Solid(Color color) =>
        BrushCache.GetOrAdd("S" + color.ToString(), _ => new SolidColorBrush(color));

    static IBrush Solid(Color color, byte alpha) =>
        BrushCache.GetOrAdd("S" + color.ToString() + ":" + alpha, _ => new SolidColorBrush(Alpha(color, alpha)));

    static IBrush VerticalGradient(Color top, Color bottom) =>
        BrushCache.GetOrAdd("V" + top + ":" + bottom, _ =>
        {
            LinearGradientBrush brush = new();
            brush.GradientStops.Add(new GradientStop(top, 0));
            brush.GradientStops.Add(new GradientStop(bottom, 1));
            return brush;
        });

    static IBrush HorizontalGradient(Color left, Color right) =>
        BrushCache.GetOrAdd("H" + left + ":" + right, _ =>
        {
            LinearGradientBrush brush = new()
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            };
            brush.GradientStops.Add(new GradientStop(left, 0));
            brush.GradientStops.Add(new GradientStop(right, 1));
            return brush;
        });

    static IBrush DiagonalGradient(Color a, Color b) =>
        BrushCache.GetOrAdd("D" + a + ":" + b, _ =>
        {
            LinearGradientBrush brush = new()
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            };
            brush.GradientStops.Add(new GradientStop(a, 0));
            brush.GradientStops.Add(new GradientStop(b, 1));
            return brush;
        });

    static IBrush ThreeStopGradient(Color top, Color mid, Color bottom) =>
        BrushCache.GetOrAdd("T" + top + ":" + mid + ":" + bottom, _ =>
        {
            LinearGradientBrush brush = new();
            brush.GradientStops.Add(new GradientStop(top, 0));
            brush.GradientStops.Add(new GradientStop(mid, 0.5));
            brush.GradientStops.Add(new GradientStop(bottom, 1));
            return brush;
        });

    static void FillRound(DrawingContext ctx, Rect rect, double radius, IBrush? fill, IPen? pen = null) =>
        ctx.DrawRectangle(fill, pen, new RoundedRect(rect, radius), default);

    // ---- drawing ----

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double w = Bounds.Width;
        double h = Bounds.Height;

        if (w < 60 || h < 60) return;

        Rect full = new(0, 0, w, h);
        string variant = (Variant ?? "amp").ToLowerInvariant();

        // Compact page banner (the layout's 56–72 px art band): keep the same forged frame and
        // material language as the full faceplate, but draw a composition that stays legible at
        // this height instead of squeezing the tall tube / speaker / console scene into a strip.
        if (h < 100)
        {
            DrawCompactBanner(context, full, variant);
            return;
        }

        // The room: near-black with a warm halo behind the rig
        context.DrawRectangle(VerticalGradient(Hex("#0D0D10"), Hex("#1B1B1E")), null, full, 0, 0, default);
        context.DrawEllipse(Solid(Amber, 16), null, new Point(w * 0.5, h * 0.45), w * 0.42, h * 0.78);
        context.DrawEllipse(Solid(Amber, 18), null, new Point(w * 0.5, h * 0.5), w * 0.28, h * 0.56);

        // The forged metal frame
        Rect frame = new(12, 8, w - 24, h - 16);
        context.DrawRectangle(
            ThreeStopGradient(Hex("#424245"), Hex("#28282B"), Hex("#363639")),
            new Pen(Solid(Hex("#636366")), 1.5),
            new RoundedRect(frame, 20), default);

        // A hairline highlight on the frame's inner edge
        Rect frameLine = frame.Deflate(3);
        context.DrawRectangle(null, new Pen(Solid(Colors.White, 24), 1), new RoundedRect(frameLine, 17), default);

        // The recessed grille chred
        Rect inner = frame.Deflate(16);
        inner = new Rect(inner.X, inner.Y + 2, inner.Width, inner.Height - 4);
        context.DrawRectangle(
            VerticalGradient(Hex("#0C0C0F"), Hex("#18181B")),
            new Pen(Solid(Hex("#242427")), 1),
            new RoundedRect(inner, 13), default);

        using (context.PushClip(inner))
        {
            switch (variant)
            {
                case "cab": DrawCabinet(context, inner); break;
                case "tone": DrawConsole(context, inner); break;
                case "tuner": DrawTuner(context, inner); break;
                default: DrawAmp(context, inner); break;
            }
        }

        // Rivets on the frame corners (all faces)
        DrawRivet(context, frame.X + 9, frame.Y + 9);
        DrawRivet(context, frame.Right - 9, frame.Y + 9);
        DrawRivet(context, frame.X + 9, frame.Bottom - 9);
        DrawRivet(context, frame.Right - 9, frame.Bottom - 9);
    }

    // ---- compact page banner: the same forged-metal identity at strip height ----

    void DrawCompactBanner(DrawingContext context, Rect full, string variant)
    {
        double w = full.Width;
        double h = full.Height;

        context.DrawRectangle(VerticalGradient(Hex("#0D0D10"), Hex("#1A1A1D")), null, full, 0, 0, default);

        Rect frame = new(6, 5, w - 12, h - 10);
        context.DrawRectangle(
            ThreeStopGradient(Hex("#3B3B3E"), Hex("#232326"), Hex("#101011")),
            new Pen(Solid(Hex("#565659")), 1),
            new RoundedRect(frame, 12), default);

        Rect inner = frame.Deflate(5);
        context.DrawRectangle(
            VerticalGradient(Hex("#0C0C0F"), Hex("#18181B")),
            new Pen(Solid(Hex("#2A2A2D")), 1),
            new RoundedRect(inner, 8), default);

        using (context.PushClip(inner))
        {
            // A single soft red wash behind the material, dimmer than the full faceplate so
            // the page title and header buttons stay readable on top.
            context.DrawEllipse(Solid(Amber, 22), null, new Point(inner.Center.X, inner.Center.Y),
                inner.Width * 0.30, inner.Height * 0.95);

            switch (variant)
            {
                case "cab":
                    DrawCompactCabinet(context, inner);
                    break;
                case "tone":
                    DrawCompactConsole(context, inner);
                    break;
                case "tuner":
                    DrawCompactTuner(context, inner);
                    break;
                default:
                    DrawCompactAmp(context, inner);
                    break;
            }
        }

        DrawRivet(context, frame.X + 9, frame.Y + 9);
        DrawRivet(context, frame.Right - 9, frame.Y + 9);
        DrawRivet(context, frame.X + 9, frame.Bottom - 9);
        DrawRivet(context, frame.Right - 9, frame.Bottom - 9);
    }

    void DrawCompactAmp(DrawingContext context, Rect inner)
    {
        DrawMesh(context, inner, 11, Solid(Colors.White, 13), 1);
        DrawMesh(context, inner, 11, Solid(Colors.Black, 34), 1, -1);
        for (double y = inner.Y + 5; y < inner.Bottom; y += 6)
            context.DrawLine(new Pen(Solid(Colors.Black, 20), 1), new Point(inner.X, y), new Point(inner.Right, y));

        double radius = Math.Min(inner.Height * 0.30, 16);
        Point center = new(inner.Center.X, inner.Center.Y);
        context.DrawEllipse(DiagonalGradient(Hex("#606063"), Hex("#202023")), new Pen(Solid(Hex("#77839A")), 1), center, radius, radius);
        context.DrawEllipse(Solid(Hex("#0F0F12")), new Pen(Solid(Amber, 110), 1.1), center, radius * 0.72, radius * 0.72);
        DrawCenteredText(context, "P", center.X, center.Y, radius * 1.05, Solid(Amber), FontWeight.Bold);
    }

    static void DrawCompactCabinet(DrawingContext context, Rect inner)
    {
        context.DrawRectangle(VerticalGradient(Hex("#1C1C1F"), Hex("#0C0C0F")), null, inner, 0, 0, default);
        DrawMesh(context, inner, 7, Solid(Colors.White, 11), 1);
        DrawMesh(context, inner, 7, Solid(Colors.Black, 34), 1, -1);

        double radius = Math.Min(inner.Height * 0.29, 15);
        double spacing = radius * 3.6;
        int count = Math.Max(4, (int)(inner.Width / spacing));
        double start = inner.Center.X - (count - 1) * spacing / 2;
        for (int i = 0; i < count; i++)
        {
            Point center = new(start + i * spacing, inner.Center.Y);
            context.DrawEllipse(Solid(Hex("#0B0B0E")), new Pen(Solid(Hex("#3B3B3E")), 1.4), center, radius, radius);
            context.DrawEllipse(VerticalGradient(Hex("#2B2B2E"), Hex("#111114")), new Pen(Solid(Hex("#313134")), 1), center, radius * 0.72, radius * 0.72);
            context.DrawEllipse(Solid(Hex("#1E1E21")), new Pen(Solid(Amber, 70), 1), center, radius * 0.20, radius * 0.20);

            // Woven cloth passes in front of each cone
            context.DrawLine(new Pen(Solid(Colors.Black, 38), 1), new Point(center.X - radius, center.Y - radius * 0.6), new Point(center.X + radius, center.Y + radius * 0.6));
            context.DrawLine(new Pen(Solid(Colors.Black, 38), 1), new Point(center.X - radius, center.Y + radius * 0.6), new Point(center.X + radius, center.Y - radius * 0.6));
        }
    }

    static void DrawCompactConsole(DrawingContext context, Rect inner)
    {
        for (double y = inner.Y + 4; y < inner.Bottom; y += 4)
            context.DrawLine(new Pen(Solid(Colors.White, 8), 1), new Point(inner.X + 6, y), new Point(inner.Right - 6, y));

        double radius = Math.Min(inner.Height * 0.24, 11);
        double spacing = Math.Max(radius * 3.8, 34);
        int count = Math.Max(4, (int)(inner.Width / spacing));
        double start = inner.Center.X - (count - 1) * spacing / 2;
        for (int i = 0; i < count; i++)
        {
            Point center = new(start + i * spacing, inner.Center.Y + 1);
            context.DrawEllipse(VerticalGradient(Hex("#0D0D10"), Hex("#19191C")), new Pen(Solid(Hex("#414144")), 1.2), center, radius, radius);
            context.DrawEllipse(VerticalGradient(Hex("#313134"), Hex("#151518")), new Pen(Solid(Hex("#48484B")), 1), center, radius * 0.74, radius * 0.74);
            context.DrawEllipse(Solid(Hex("#0F0F12")), new Pen(Solid(Amber, 100), 1), center, radius * 0.20, radius * 0.20);
        }
    }

    static void DrawCompactTuner(DrawingContext context, Rect inner)
    {
        double yTop = inner.Y + inner.Height * 0.30;
        double yBottom = inner.Bottom - inner.Height * 0.24;
        double margin = Math.Max(60, inner.Width * 0.18);
        double x0 = inner.X + margin;
        double x1 = inner.Right - margin;
        int ticks = 65;

        for (int i = 0; i <= ticks; i++)
        {
            double t = i / (double)ticks;
            bool major = i % 8 == 0;
            bool center = i == ticks / 2;
            double x = x0 + (x1 - x0) * t;
            IPen pen = new Pen(center ? Solid(Amber) : Solid(Colors.White, major ? (byte)110 : (byte)42), center ? 2 : 1);
            context.DrawLine(pen, new Point(x, center ? yTop - 3 : major ? yTop : yTop + (yBottom - yTop) * 0.42), new Point(x, yBottom));
        }

        context.DrawLine(new Pen(Solid(Amber, 70), 4), new Point(inner.Center.X, yTop - 4), new Point(inner.Center.X, yBottom));
        context.DrawLine(new Pen(Solid(Hex("#FFD489")), 1.6), new Point(inner.Center.X, yTop - 4), new Point(inner.Center.X, yBottom));
        context.DrawEllipse(Solid(Amber), null, new Point(inner.Center.X, yTop - 4), 2.6, 2.6);
    }

    // ---- the amp face: glowing valves behind a hex mesh, blank centre medallion ----

    void DrawAmp(DrawingContext context, Rect inner)
    {
        double tubeHeight = inner.Height * 0.72;
        double tubeWidth = Math.Clamp(inner.Height * 0.21, 18, 30);
        double tubeTop = inner.Y + (inner.Height - tubeHeight) / 2;

        // The glow pools first, so the valves sit in light
        foreach (double fraction in new[] { 0.20, 0.31, 0.69, 0.80 })
        {
            Point glow = new(inner.X + inner.Width * fraction, inner.Y + inner.Height * 0.55);
            context.DrawEllipse(Solid(Amber, 18), null, glow, tubeWidth * 3.2, tubeHeight * 0.85);
            context.DrawEllipse(Solid(Amber, 26), null, glow, tubeWidth * 1.9, tubeHeight * 0.62);
        }

        foreach (double fraction in new[] { 0.20, 0.31, 0.69, 0.80 })
            DrawTube(context, inner.X + inner.Width * fraction, tubeTop, tubeHeight, tubeWidth);

        // The mesh grille in front of the valves
        DrawMesh(context, inner, 13, Solid(Colors.White, 15), 1);
        DrawMesh(context, inner, 13, Solid(Colors.Black, 40), 1, -1);
        for (double y = inner.Y + 6; y < inner.Bottom; y += 7)
            context.DrawLine(new Pen(Solid(Colors.Black, 18), 1), new Point(inner.X, y), new Point(inner.Right, y));

        // The centre medallion: a blank metal ring with PeStal's initial
        double radius = Math.Min(inner.Height * 0.34, 50);
        Point center = new(inner.Center.X, inner.Center.Y);
        context.DrawEllipse(DiagonalGradient(Hex("#68686B"), Hex("#232326")), new Pen(Solid(Hex("#87878A")), 1.5), center, radius, radius);
        context.DrawEllipse(VerticalGradient(Hex("#1A1A1D"), Hex("#0C0C0F")), new Pen(Solid(Amber, 110), 1.4), center, radius * 0.76, radius * 0.76);
        DrawCenteredText(context, "P", center.X, center.Y, radius * 0.98, Solid(Amber), FontWeight.Bold);
    }

    static readonly IBrush TubeGlass = MakeTubeGlass();

    static IBrush MakeTubeGlass()
    {
        LinearGradientBrush glass = new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        };
        glass.GradientStops.Add(new GradientStop(Color.Parse("#FFE0A8"), 0));
        glass.GradientStops.Add(new GradientStop(Color.Parse("#F0A63F"), 0.36));
        glass.GradientStops.Add(new GradientStop(Color.Parse("#9A5214"), 0.72));
        glass.GradientStops.Add(new GradientStop(Color.Parse("#3B2008"), 1));
        return glass;
    }

    void DrawTube(DrawingContext context, double cx, double top, double height, double width)
    {
        Rect body = new(cx - width / 2, top, width, height);

        FillRound(context, body, width / 2, TubeGlass, new Pen(Solid(Amber, 130), 1.2));

        // The filament's bright core
        context.DrawLine(new Pen(Solid(Hex("#FFF0D2"), 200), 2.0), new Point(cx, top + height * 0.16), new Point(cx, top + height * 0.84));

        foreach (double fraction in new[] { 0.34, 0.78 })
            context.DrawLine(new Pen(Solid(Amber, 170), 1.2),
                new Point(cx - width * 0.30, top + height * fraction),
                new Point(cx + width * 0.30, top + height * fraction));

        // Metal caps top and bottom
        FillRound(context, new Rect(cx - width * 0.60, top - 6, width * 1.20, 12), 3,
            VerticalGradient(Hex("#565659"), Hex("#242427")), new Pen(Solid(Hex("#666669")), 1));
        FillRound(context, new Rect(cx - width * 0.60, top + height - 6, width * 1.20, 12), 3,
            VerticalGradient(Hex("#424245"), Hex("#1C1C1F")), new Pen(Solid(Hex("#555558")), 1));
    }

    static void DrawMesh(DrawingContext context, Rect area, double spacing, IBrush brush, double width, int direction = 1)
    {
        IPen pen = new Pen(brush, width);

        for (double x = area.X - area.Height; x < area.Right + area.Height; x += spacing)
        {
            Point from = new(x, area.Y);
            Point to = new(x + direction * area.Height, area.Bottom);
            context.DrawLine(pen, from, to);
        }
    }

    // ---- the cabinet face: four speakers behind a woven cloth ----

    void DrawCabinet(DrawingContext context, Rect inner)
    {
        double cy = inner.Center.Y;
        double radius = Math.Min(inner.Height * 0.37, inner.Width / 9.2);

        foreach (double fraction in new[] { 0.14, 0.38, 0.62, 0.86 })
        {
            double cx = inner.X + inner.Width * fraction;
            Point center = new(cx, cy);

            context.DrawEllipse(Solid(Hex("#0A0A0D")), new Pen(Solid(Hex("#414144")), 2), center, radius * 1.06, radius * 1.06);
            context.DrawEllipse(VerticalGradient(Hex("#2B2B2E"), Hex("#0E0E11")), new Pen(Solid(Hex("#101011")), 1.5), center, radius * 0.92, radius * 0.92);
            context.DrawEllipse(VerticalGradient(Hex("#555558"), Hex("#1D1D20")), new Pen(Solid(Hex("#212124")), 1.2), center, radius * 0.24, radius * 0.24);
            // A warm glint on the top edge of the cone
            context.DrawEllipse(null, new Pen(Solid(Amber, 70), 1.4), new Rect(center.X - radius * 0.80, center.Y - radius * 0.80, radius * 1.6, radius * 1.6));
        }

        // The woven cloth in front
        DrawMesh(context, inner, 8, Solid(Colors.White, 12), 1);
        DrawMesh(context, inner, 8, Solid(Colors.Black, 46), 1, -1);
        for (double y = inner.Y; y < inner.Bottom; y += 5)
            context.DrawLine(new Pen(Solid(Colors.Black, 20), 1), new Point(inner.X, y), new Point(inner.Right, y));
    }

    // ---- the tone face: a brushed metal console with a row of blank wells and pilot lamps ----

    void DrawConsole(DrawingContext context, Rect inner)
    {
        Rect panel = inner.Deflate(14);
        context.DrawRectangle(
            ThreeStopGradient(Hex("#101011"), Hex("#1F1F22"), Hex("#2B2B2E")),
            new Pen(Solid(Hex("#4E4E51")), 1.2),
            new RoundedRect(panel, 11), default);

        // A brushed line across the metal
        for (double y = panel.Y + 5; y < panel.Bottom; y += 4)
            context.DrawLine(new Pen(Solid(Colors.White, 8), 1), new Point(panel.X + 8, y), new Point(panel.Right - 8, y));

        int count = 8;
        double wellRadius = Math.Min(panel.Height * 0.23, 24);

        for (int i = 0; i < count; i++)
        {
            double cx = panel.X + panel.Width * (i + 0.5) / count;
            double cy = panel.Center.Y + panel.Height * 0.10;
            Point center = new(cx, cy);

            // The recessed well
            context.DrawEllipse(VerticalGradient(Hex("#0D0D10"), Hex("#19191C")), new Pen(Solid(Hex("#414144")), 1.4), center, wellRadius, wellRadius);
            context.DrawEllipse(VerticalGradient(Hex("#313134"), Hex("#151518")), new Pen(Solid(Hex("#48484B")), 1), center, wellRadius * 0.76, wellRadius * 0.76);
            context.DrawEllipse(Solid(Hex("#0F0F12")), new Pen(Solid(Amber, 120), 1), center, wellRadius * 0.22, wellRadius * 0.22);

            // The pilot lamp above it
            Point lamp = new(cx, cy - wellRadius * 1.75);
            context.DrawEllipse(Solid(Amber, 34), null, lamp, 11, 11);
            context.DrawEllipse(Solid(Hex("#FFD489")), new Pen(Solid(Amber, 180), 1), lamp, 3.2, 3.2);
        }

        // Screws at the panel corners
        DrawScrew(context, panel.X + 12, panel.Y + 12);
        DrawScrew(context, panel.Right - 12, panel.Y + 12);
        DrawScrew(context, panel.X + 12, panel.Bottom - 12);
        DrawScrew(context, panel.Right - 12, panel.Bottom - 12);
    }

    // ---- the tuner face: a dark instrument display with tick marks and a centre needle ----

    void DrawTuner(DrawingContext context, Rect inner)
    {
        double width = inner.Width * 0.56;
        double height = inner.Height * 0.62;
        Rect screen = new(inner.Center.X - width / 2, inner.Center.Y - height / 2, width, height);

        context.DrawRectangle(
            VerticalGradient(Hex("#0A0F0D"), Hex("#0D1512")),
            new Pen(Solid(Amber, 110), 1.5),
            new RoundedRect(screen, 12), default);

        // Ticks along the lower half, long ticks at the centre and quarters
        double yTop = screen.Y + height * 0.44;
        double yBottom = screen.Bottom - height * 0.16;
        int ticks = 41;

        for (int i = 0; i <= ticks; i++)
        {
            double t = i / (double)ticks;
            double x = screen.X + 18 + (screen.Width - 36) * t;
            bool major = i % 5 == 0;
            bool center = i == ticks / 2;
            double tickTop = center ? yTop - 8 : major ? yTop : yTop + (yBottom - yTop) * 0.45;
            IPen pen = new Pen(center ? Solid(Amber) : Solid(Colors.White, major ? (byte)130 : (byte)58), center ? 2 : 1);
            context.DrawLine(pen, new Point(x, tickTop), new Point(x, yBottom));
        }

        // The centre needle
        context.DrawLine(new Pen(Solid(Amber, 90), 6), new Point(screen.Center.X, yTop - 10), new Point(screen.Center.X, yBottom));
        context.DrawLine(new Pen(Solid(Hex("#FFD489")), 2), new Point(screen.Center.X, yTop - 10), new Point(screen.Center.X, yBottom));
        context.DrawEllipse(Solid(Amber), null, new Point(screen.Center.X, yTop - 10), 4, 4);

        DrawCenteredText(context, "A4  440 Hz", screen.Center.X, screen.Y + height * 0.24, 13, Solid(Colors.White, 120), FontWeight.Normal);
    }

    // ---- small hardware details ----

    static void DrawRivet(DrawingContext context, double x, double y)
    {
        context.DrawEllipse(Solid(Hex("#0D0D10")), null, new Point(x, y), 5.6, 5.6);
        context.DrawEllipse(DiagonalGradient(Hex("#99999C"), Hex("#101011")), new Pen(Solid(Hex("#141417")), 1), new Point(x, y), 4.0, 4.0);
        context.DrawEllipse(Solid(Colors.White, 70), null, new Point(x - 1.1, y - 1.1), 1.1, 1.1);
    }

    static void DrawScrew(DrawingContext context, double x, double y)
    {
        context.DrawEllipse(DiagonalGradient(Hex("#848487"), Hex("#212124")), new Pen(Solid(Hex("#0F0F12")), 1), new Point(x, y), 4.2, 4.2);
        context.DrawLine(new Pen(Solid(Hex("#0F0F12")), 1.2), new Point(x - 2.6, y - 2.6), new Point(x + 2.6, y + 2.6));
    }

    static void DrawCenteredText(DrawingContext context, string text, double cx, double cy, double size, IBrush brush, FontWeight weight)
    {
        FormattedText formatted = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

        context.DrawText(formatted, new Point(cx - formatted.Width / 2, cy - formatted.Height / 2));
    }
}

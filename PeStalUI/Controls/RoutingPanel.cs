using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;
using PeStalUI.Services;
using PeStalUI.ViewModels;

namespace PeStalUI.Controls;

/// <summary>
/// One geometry for the whole signal strip: shared PRE columns, one row per amp lane (its PRE pedals, the amp
/// card, its POST pedals), shared POST columns. The same geometry drives the audio path drawing and the drag
/// targets — shared gaps on the vertical columns and per-lane gaps on the horizontal rows. Amps are fixed in
/// the middle: they have no drop gap of their own. The amps of a parallel rig line up in one column, whatever
/// pedals each lane has around them.
/// </summary>
public sealed class RoutingPanel : Panel
{
    const double Lead = 20, HeadWidth = 426, FxWidth = 158, WideGap = 22, TightGap = 12, RowGap = 6;
    // The narrowest effect tiles: name under the picture, or one line of icon, name and switch in short windows
    const double StackedFxWidth = 78, LineFxWidth = 124;
    // A single amp without its blend slider, which only matters next to another amp
    const double SlimHeadWidth = 288;
    static readonly Pen Glow = new(Brush.Parse("#37FF2538"), 6);
    static readonly Pen Cable = new(Brush.Parse("#FA4049"), 2);
    static readonly IBrush Contact = Brush.Parse("#FF8383");

    public static readonly StyledProperty<bool> CompactProperty =
        AvaloniaProperty.Register<RoutingPanel, bool>(nameof(Compact));

    public bool Compact
    {
        get => GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public static readonly StyledProperty<double> FitWidthProperty =
        AvaloniaProperty.Register<RoutingPanel, double>(nameof(FitWidth), double.PositiveInfinity);

    /// <summary>The width there is before the strip scrolls: effect tiles get narrower to stay inside it.</summary>
    public double FitWidth
    {
        get => GetValue(FitWidthProperty);
        set => SetValue(FitWidthProperty, value);
    }

    static RoutingPanel() => AffectsMeasure<RoutingPanel>(CompactProperty, FitWidthProperty);

    // ---- geometry of the last layout pass ----

    sealed class Zone
    {
        public FxZone Kind;
        public List<Rect> Items = new();
    }

    sealed class LaneRow
    {
        public int Slot;
        public Rect Row;
        public Rect Amp;
        public Zone Pre = new() { Kind = FxZone.LanePre };
        public Zone Post = new() { Kind = FxZone.LanePost };
    }

    readonly List<Rect> preItems = new();
    readonly List<Rect> postItems = new();
    readonly List<LaneRow> lanes = new();
    double contentHeight, contentTop, signalMid, groupLeft, groupRight;
    double rowHeight = 58, laneGap = 6, gap = WideGap, fxWidth = FxWidth, headWidth = HeadWidth;

    static RigChipViewModel? ChipOf(Control child) =>
        child.DataContext as RigChipViewModel ?? (child as ContentPresenter)?.Content as RigChipViewModel;

    protected override Size MeasureOverride(Size availableSize) => Layout(null);

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Height);
        DrawWires(finalSize);
        return finalSize;
    }

    Size Layout(double? height)
    {
        rowHeight = Compact ? 34 : 58;
        laneGap = Compact ? 4 : 6;

        preItems.Clear();
        postItems.Clear();
        lanes.Clear();

        int count = Children.Count;
        List<RigChipViewModel?> chips = new(count);
        for (int i = 0; i < count; i++) chips.Add(ChipOf(Children[i]));

        // The widest lane sets how much room every lane keeps on each side of its amp
        int MostInLane(RigChipStage stage) => chips.Where(c => c?.Stage == stage)
            .GroupBy(c => c!.LaneSlot).Select(g => g.Count()).DefaultIfEmpty(0).Max();
        int lanePre = MostInLane(RigChipStage.LanePre), lanePost = MostInLane(RigChipStage.LanePost);
        FitTiles(chips.Count(c => c?.Stage is RigChipStage.SharedPre or RigChipStage.SharedPost), lanePre + lanePost,
            chips.Count(c => c?.Stage == RigChipStage.Amp));

        // Pass 1 — horizontal placement (independent of the final height)
        List<(int Child, double X, double Y, double W, double H, RigChipViewModel? Chip, int Lane)> placed = new();
        List<int> laneSlots = new();

        double x = Lead;
        int idx = 0;

        // Shared input columns
        while (idx < count && chips[idx] is { Stage: RigChipStage.SharedPre })
        {
            placed.Add((idx, x, 0, fxWidth, rowHeight, chips[idx], -1));
            x += fxWidth + gap;
            idx++;
        }

        // Amp group: one row per lane (PRE chips, the amp, POST chips)
        groupLeft = x;
        double ampLeft = groupLeft + lanePre * (fxWidth + laneGap);
        groupRight = ampLeft + headWidth + lanePost * (laneGap + fxWidth);

        while (idx < count && chips[idx] is { Stage: RigChipStage.LanePre or RigChipStage.Amp or RigChipStage.LanePost })
        {
            int slot = chips[idx]!.LaneSlot;
            int lane = laneSlots.Count;
            laneSlots.Add(slot);

            int before = 0;
            while (idx + before < count && chips[idx + before] is { Stage: RigChipStage.LanePre } pedal && pedal.LaneSlot == slot) before++;

            double rowX = ampLeft - before * (fxWidth + laneGap);
            while (idx < count && chips[idx] is { } chip && chip.LaneSlot == slot
                   && chip.Stage is RigChipStage.LanePre or RigChipStage.Amp or RigChipStage.LanePost)
            {
                double w = chip.Stage == RigChipStage.Amp ? headWidth : fxWidth;
                placed.Add((idx, rowX, 0, w, rowHeight, chip, lane));
                rowX += w + laneGap;
                idx++;
            }
        }

        // Shared output columns
        double postX = laneSlots.Count > 0 ? groupRight + gap : groupLeft;

        while (idx < count)
        {
            placed.Add((idx, postX, 0, fxWidth, rowHeight, chips[idx], -1));
            postX += fxWidth + gap;
            idx++;
        }

        // Pass 2 — vertical placement: shared columns sit on the signal line, lanes stack as rows
        int laneCount = laneSlots.Count;
        double lanesHeight = laneCount > 0 ? laneCount * rowHeight + (laneCount - 1) * RowGap : 0;
        contentHeight = Math.Max(lanesHeight, rowHeight);
        contentTop = height.HasValue ? Math.Max(0, (height.Value - contentHeight) / 2) : 0;
        signalMid = contentTop + contentHeight / 2;

        for (int i = 0; i < placed.Count; i++)
        {
            var p = placed[i];
            double y = p.Lane >= 0
                ? contentTop + p.Lane * (rowHeight + RowGap)
                : contentTop + (contentHeight - rowHeight) / 2;

            placed[i] = (p.Child, p.X, y, p.W, p.H, p.Chip, p.Lane);

            if (height == null)
                Children[p.Child].Measure(new Size(p.W, p.H));
            else
                Children[p.Child].Arrange(new Rect(p.X, y, p.W, p.H));
        }

        // Pass 3 — zones for wires and drop targets (arrange coordinates)
        for (int i = 0; i < placed.Count; i++)
        {
            var p = placed[i];
            Rect rect = new(p.X, p.Y, p.W, p.H);

            switch (p.Chip?.Stage)
            {
                case RigChipStage.SharedPre:
                    preItems.Add(rect);
                    break;

                case RigChipStage.SharedPost:
                    postItems.Add(rect);
                    break;

                case RigChipStage.LanePre or RigChipStage.Amp or RigChipStage.LanePost when p.Lane >= 0:
                {
                    while (lanes.Count <= p.Lane)
                        lanes.Add(new LaneRow { Slot = laneSlots[p.Lane] });

                    LaneRow lane = lanes[p.Lane];

                    if (p.Chip.Stage == RigChipStage.Amp)
                        lane.Amp = rect;
                    else if (p.Chip.Stage == RigChipStage.LanePre)
                        lane.Pre.Items.Add(rect);
                    else
                        lane.Post.Items.Add(rect);

                    lane.Row = lane.Row == default
                        ? rect
                        : lane.Row.Union(rect);

                    break;
                }
            }
        }

        // The row rect must span the whole lane (pre + amp + post); rebuild it from the placed items
        for (int i = 0; i < lanes.Count; i++)
        {
            LaneRow lane = lanes[i];
            double left = lane.Amp != default ? lane.Amp.Left : groupLeft;
            double right = lane.Amp != default ? lane.Amp.Right : groupLeft;

            foreach (Rect r in lane.Pre.Items) { left = Math.Min(left, r.Left); right = Math.Max(right, r.Right); }
            foreach (Rect r in lane.Post.Items) { left = Math.Min(left, r.Left); right = Math.Max(right, r.Right); }

            double top = lane.Amp != default ? lane.Amp.Top : contentTop;
            lane.Row = new Rect(left, top, Math.Max(0, right - left), rowHeight);
        }

        double width = placed.Count == 0 ? Lead : (lanes.Count > 0 || postItems.Count > 0 ? postX - gap : preItems[^1].Right) + Lead;
        return new Size(width, contentHeight + 6);
    }

    /// <summary>Full tiles while they fit. Then narrower ones, down to the narrowest, before any scrolling.</summary>
    void FitTiles(int shared, int inLanes, int amps)
    {
        double Width(double tile, double space) =>
            2 * Lead + headWidth + shared * (tile + space) + inLanes * (tile + laneGap);

        (fxWidth, gap, headWidth) = (FxWidth, WideGap, HeadWidth);

        if (shared + inLanes > 0 && Width(fxWidth, gap) > FitWidth)
        {
            gap = TightGap;
            if (amps == 1) headWidth = SlimHeadWidth;
            fxWidth = Math.Clamp(Math.Floor(FxWidth - (Width(FxWidth, gap) - FitWidth) / (shared + inLanes)),
                Compact ? LineFxWidth : StackedFxWidth, FxWidth);
        }

        SetClass("stacked", !Compact && fxWidth < LineFxWidth);
        SetClass("slim", headWidth < HeadWidth);
    }

    // On the items control: it is the tiles' logical parent, so it is what their styles can see (the panel is not)
    void SetClass(string name, bool on)
    {
        if (this.FindAncestorOfType<ItemsControl>() is { } strip && strip.Classes.Contains(name) != on)
            strip.Classes.Set(name, on);
    }

    void DrawWires(Size size)
    {
        // Panel renders its background behind the child presenters.
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(Brushes.Transparent, null, new Rect(size));
            Connect(context, size);
        }
        Background = new DrawingBrush { Drawing = drawing, Stretch = Stretch.Fill };
    }

    void Connect(DrawingContext context, Size size)
    {
        double mid = signalMid, start = 0;

        void Wire(double x1, double y1, double x2, double y2)
        {
            context.DrawLine(Glow, new Point(x1, y1), new Point(x2, y2));
            context.DrawLine(Cable, new Point(x1, y1), new Point(x2, y2));
        }

        // Shared input columns
        foreach (Rect r in preItems)
        {
            Wire(start, mid, r.Left, r.Center.Y);
            start = r.Right;
        }

        // Amp group: split into every lane row, run through the row, merge back
        if (lanes.Count > 0)
        {
            double a = groupLeft - gap / 2, b = groupRight + gap / 2;
            Wire(start, mid, a, mid);

            double topY = lanes[0].Row.Center.Y, bottomY = lanes[^1].Row.Center.Y;
            Wire(a, topY, a, bottomY);
            Wire(b, topY, b, bottomY);

            foreach (LaneRow lane in lanes)
            {
                double y = lane.Row.Center.Y;

                // The row's horizontal line runs behind its chips: entry → PRE chips → amp → POST chips → exit
                List<Rect> row = new();
                row.AddRange(lane.Pre.Items);
                if (lane.Amp != default) row.Add(lane.Amp);
                row.AddRange(lane.Post.Items);
                row.Sort((p, q) => p.Left.CompareTo(q.Left));

                double cursor = a;
                foreach (Rect r in row)
                {
                    Wire(cursor, y, r.Left, y);
                    cursor = r.Right;
                }
                Wire(cursor, y, b, y);
            }

            // Where the signal splits and where it is summed again
            if (lanes.Count > 1)
            {
                context.DrawEllipse(Contact, Cable, new Point(a, mid), 3, 3);
                context.DrawEllipse(Contact, Cable, new Point(b, mid), 3, 3);
            }
            start = b;
        }

        // Shared output columns
        foreach (Rect r in postItems)
        {
            Wire(start, mid, r.Left, mid);
            start = r.Right;
        }

        Wire(start, mid, size.Width, mid);
    }

    /// <summary>
    /// The drop target under a point, in strip coordinates: a shared input/output gap or one side of an amp
    /// lane (its PRE or POST gap). Points over an amp card snap to the nearer side of that lane; points in
    /// the lead margins snap to the outer shared gaps. Null when the strip has no chips at all.
    /// </summary>
    public FxTarget? DropTargetAt(Point point)
    {
        if (preItems.Count == 0 && postItems.Count == 0 && lanes.Count == 0) return null;

        if (lanes.Count == 0 || point.X < groupLeft)
            return FxTarget.SharedPre(HorizontalGap(preItems, point.X));

        if (point.X > groupRight)
            return FxTarget.SharedPost(HorizontalGap(postItems, point.X));

        LaneRow lane = lanes[0];

        for (int i = 0; i < lanes.Count; i++)
        {
            Rect row = lanes[i].Row;
            if (point.Y >= row.Top - RowGap / 2 && point.Y <= row.Bottom + RowGap / 2) { lane = lanes[i]; break; }
            if (i == lanes.Count - 1 || point.Y < lanes[i + 1].Row.Top) { lane = lanes[i]; break; }
        }

        Rect amp = lane.Amp == default ? lane.Row : lane.Amp;

        if (point.X < amp.Left) return FxTarget.LanePre(lane.Slot, HorizontalGap(lane.Pre.Items, point.X));
        if (point.X > amp.Right) return FxTarget.LanePost(lane.Slot, HorizontalGap(lane.Post.Items, point.X));

        // Over the amp card itself: the nearer side of the lane
        return point.X < amp.Center.X
            ? FxTarget.LanePre(lane.Slot, lane.Pre.Items.Count)
            : FxTarget.LanePost(lane.Slot, 0);
    }

    static int HorizontalGap(List<Rect> items, double x)
    {
        int index = 0;
        foreach (Rect r in items)
            if (x > r.Center.X) index++;
        return index;
    }

    /// <summary>The marker rectangle for a drop target: a vertical bar in the gap the effect will land in.</summary>
    public Rect DropMarker(FxTarget target)
    {
        switch (target.Zone)
        {
            case FxZone.SharedPre:
                return ColumnMarker(preItems, target.Index);

            case FxZone.SharedPost:
                return ColumnMarker(postItems, target.Index);

            case FxZone.LanePre:
            case FxZone.LanePost:
            {
                LaneRow lane = lanes.FirstOrDefault(l => l.Slot == target.Slot) ?? lanes.FirstOrDefault()!;
                if (lane == null) return default;

                bool post = target.Zone == FxZone.LanePost;
                List<Rect> items = post ? lane.Post.Items : lane.Pre.Items;
                double edge = post
                    ? (lane.Amp != default ? lane.Amp.Right : lane.Row.Right)
                    : (lane.Amp != default ? lane.Amp.Left : lane.Row.Left);

                double x;

                // Between two blocks the marker is centred in their gap; at an open end it sits beside the last one
                if (items.Count == 0)
                    x = post ? edge + 8 : edge - 8;
                else if (target.Index <= 0)
                    x = post ? (edge + items[0].Left) / 2 : items[0].Left - 5;
                else if (target.Index >= items.Count)
                    x = post ? items[^1].Right + 5 : (items[^1].Right + edge) / 2;
                else
                    x = (items[target.Index - 1].Right + items[target.Index].Left) / 2;

                return new Rect(x - 1.5, lane.Row.Top + 2, 3, Math.Max(0, lane.Row.Height - 4));
            }
        }

        return default;
    }

    Rect ColumnMarker(List<Rect> items, int gap)
    {
        double x;

        if (items.Count == 0)
            x = items == postItems ? groupRight + Lead / 2 : Lead / 2;
        else if (gap <= 0)
            x = items[0].Left - gap / 2;
        else if (gap >= items.Count)
            x = items[^1].Right + gap / 2;
        else
            x = (items[gap - 1].Right + items[gap].Left) / 2;

        return new Rect(x - 1.5, 2, 3, Math.Max(0, Bounds.Height - 4));
    }
}

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A panel that arranges children in a flowing layout, wrapping to the next line when needed.
/// </summary>
public class WrapPanel : Panel, INavigablePanel
{
    /// <summary>The axis along which items flow before wrapping; the default is <see cref="Orientation.Horizontal"/>.</summary>
    public static readonly MewProperty<Orientation> OrientationProperty =
        MewProperty<Orientation>.Register<WrapPanel>(nameof(Orientation), Orientation.Horizontal, MewPropertyOptions.AffectsLayout);

    /// <summary>The spacing between items and between lines in DIPs.</summary>
    public static readonly MewProperty<double> SpacingProperty =
        MewProperty<double>.Register<WrapPanel>(nameof(Spacing), 0.0, MewPropertyOptions.AffectsLayout);

    /// <summary>A fixed width for all items in DIPs; NaN sizes each item to its content.</summary>
    public static readonly MewProperty<double> ItemWidthProperty =
        MewProperty<double>.Register<WrapPanel>(nameof(ItemWidth), double.NaN, MewPropertyOptions.AffectsLayout);

    /// <summary>A fixed height for all items in DIPs; NaN sizes each item to its content.</summary>
    public static readonly MewProperty<double> ItemHeightProperty =
        MewProperty<double>.Register<WrapPanel>(nameof(ItemHeight), double.NaN, MewPropertyOptions.AffectsLayout);

    /// <summary>
    /// Gets or sets the axis along which items flow before wrapping; the default is <see cref="Orientation.Horizontal"/>.
    /// </summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>
    /// Gets or sets the spacing between items and between lines in DIPs.
    /// </summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>
    /// Gets or sets a fixed width for all items in DIPs; NaN (the default) sizes each item to its content.
    /// </summary>
    public double ItemWidth
    {
        get => GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    /// <summary>
    /// Gets or sets a fixed height for all items in DIPs; NaN (the default) sizes each item to its content.
    /// </summary>
    public double ItemHeight
    {
        get => GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    int INavigablePanel.GetNavigationTarget(NavigationDirection direction, int index, int count)
        => PanelNavigation.AcrossLines(Children, Orientation, direction, index, count);

    protected override Size MeasureContent(Size availableSize)
    {
        var paddedSize = availableSize.Deflate(Padding);

        bool horizontal = Orientation == Orientation.Horizontal;
        var measuredMain = horizontal ? paddedSize.Width : paddedSize.Height;
        measuredMain = RoundMainToPixels(measuredMain);

        var items = CollectVisibleChildren(paddedSize, measureChildren: true);
        var lines = BuildLines(items, measuredMain);

        double totalMain = 0;
        double totalCross = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            totalMain = Math.Max(totalMain, lines[i].main);
            totalCross += lines[i].size;
            if (i < lines.Count - 1)
            {
                totalCross += Spacing;
            }
        }

        CollectionPool.Return(items);
        CollectionPool.Return(lines);

        var contentSize = horizontal
            ? new Size(totalMain, totalCross)
            : new Size(totalCross, totalMain);

        return contentSize.Inflate(Padding);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        var contentBounds = bounds.Deflate(Padding);

        bool horizontal = Orientation == Orientation.Horizontal;
        var arrangedMain = horizontal ? contentBounds.Width : contentBounds.Height;
        arrangedMain = RoundMainToPixels(arrangedMain);
        var items = CollectVisibleChildren(contentBounds.Size, measureChildren: false);
        var lines = BuildLines(items, arrangedMain);

        double crossOffset = 0;
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            double mainOffset = 0;

            for (int i = 0; i < line.count; i++)
            {
                var item = items[line.start + i];
                var child = item.child;

                var childRect = horizontal
                    ? new Rect(contentBounds.X + mainOffset, contentBounds.Y + crossOffset, item.width, line.size)
                    : new Rect(contentBounds.X + crossOffset, contentBounds.Y + mainOffset, line.size, item.height);

                child.Arrange(childRect);
                mainOffset += item.main;
                if (i < line.count - 1)
                {
                    mainOffset += Spacing;
                }
            }

            crossOffset += line.size;
            if (lineIndex < lines.Count - 1)
            {
                crossOffset += Spacing;
            }
        }

        CollectionPool.Return(items);
        CollectionPool.Return(lines);
    }


    private List<ChildInfo> CollectVisibleChildren(Size constraintSize, bool measureChildren)
    {
        var items = CollectionPool<List<ChildInfo>>.Rent();
        foreach (var child in ChildrenList)
        {
            if (child is UIElement ui && !ui.IsVisible)
            {
                continue;
            }

            if (measureChildren)
            {
                // Children see the panel constraint on both axes, not infinity along the wrap
                // axis: a child that wraps its own content needs the line width to report a
                // height, otherwise it measures as one line and overflows once arranged.
                var measureSize = new Size(
                    double.IsNaN(ItemWidth) ? constraintSize.Width : ItemWidth,
                    double.IsNaN(ItemHeight) ? constraintSize.Height : ItemHeight
                );
                child.Measure(measureSize);
            }

            double width = double.IsNaN(ItemWidth) ? child.DesiredSize.Width : ItemWidth;
            double height = double.IsNaN(ItemHeight) ? child.DesiredSize.Height : ItemHeight;
            double main = Orientation == Orientation.Horizontal ? width : height;
            double cross = Orientation == Orientation.Horizontal ? height : width;

            items.Add(new ChildInfo(child, width, height, main, cross));
        }

        return items;
    }

    private List<LineInfo> BuildLines(List<ChildInfo> items, double maxMain)
    {
        var lines = CollectionPool<List<LineInfo>>.Rent();

        double lineSize = 0;
        double lineOffset = 0;
        int lineStart = 0;
        int lineCount = 0;

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            double addSpacing = lineCount > 0 ? Spacing : 0;
            double nextOffset = lineOffset + addSpacing + item.main;

            if (lineCount > 0 && nextOffset > maxMain)
            {
                lines.Add(new LineInfo(lineStart, lineCount, lineSize, lineOffset));
                lineStart = i;
                lineCount = 1;
                lineSize = item.cross;
                lineOffset = item.main;
            }
            else
            {
                lineOffset = nextOffset;
                lineCount++;
                lineSize = Math.Max(lineSize, item.cross);
            }
        }

        if (lineCount > 0)
        {
            lines.Add(new LineInfo(lineStart, lineCount, lineSize, lineOffset));
        }

        return lines;
    }

    private double RoundMainToPixels(double value)
    {
        var dpiScale = GetDpi() / 96.0;
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return value;
        }

        return LayoutRounding.RoundToPixel(value, dpiScale);
    }

    private readonly record struct ChildInfo(Element child, double width, double height, double main, double cross);

    private readonly record struct LineInfo(int start, int count, double size, double main);
}

using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The container of one segment of a <see cref="SegmentedControl"/> or a <see cref="ButtonGroup"/>: it draws the
/// segment's background and, on every segment but the first, a divider on its leading edge.
/// </summary>
/// <remarks>
/// The divider takes <see cref="Control.BorderBrush"/> and <see cref="Control.BorderThickness"/>, and takes no
/// space from the content; a thickness of zero leaves it out. A template on the container replaces the background
/// and the divider alike.
/// </remarks>
public sealed class SegmentedItem : ItemContainer
{
    // Removes beforefieldinit so the registration below does not depend on some other static field being read.
    static SegmentedItem() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<SegmentedItem>(DefaultStyles.CreateSegmentedItemStyle);

    private bool _isFirst = true;
    private bool _stacksVertically;

    /// <summary>Whether this is the first segment, which has no divider.</summary>
    internal bool IsFirst
    {
        get => _isFirst;
        set
        {
            if (_isFirst != value)
            {
                _isFirst = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Whether the segments run top to bottom, which puts the divider on the top edge.</summary>
    internal bool StacksVertically
    {
        get => _stacksVertically;
        set
        {
            if (_stacksVertically != value)
            {
                _stacksVertically = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Whether the content keeps its own height and sits in the middle, instead of filling the segment.</summary>
    internal bool CentersContent { get; set; }

    /// <summary>Takes the place in the strip the owner gives this segment.</summary>
    internal void SetStripPlace(int index, Panel? panel)
    {
        IsFirst = index <= 0;
        StacksVertically = panel is StackPanel stack && stack.Orientation == Orientation.Vertical;
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (IsTemplateApplied)
        {
            return base.MeasureContent(availableSize);
        }

        var displayed = EffectiveContent;
        if (displayed == null)
        {
            return Size.Empty;
        }

        // The divider is drawn over the leading edge, so the border thickness takes nothing from the content.
        displayed.Measure(availableSize.Deflate(Padding));
        return displayed.DesiredSize.Inflate(Padding);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (IsTemplateApplied)
        {
            base.ArrangeContent(bounds);
            return;
        }

        var displayed = EffectiveContent;
        if (displayed == null)
        {
            return;
        }

        var contentBounds = bounds.Deflate(Padding);
        var desired = displayed.DesiredSize;
        if (CentersContent && desired.Height > 0 && contentBounds.Height > desired.Height + 0.5)
        {
            double top = contentBounds.Y + (contentBounds.Height - desired.Height) / 2;
            displayed.Arrange(new Rect(contentBounds.X, top, contentBounds.Width, desired.Height));
        }
        else
        {
            displayed.Arrange(contentBounds);
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the container's entire visuals; the segment fill would double-render.
        if (IsTemplateApplied)
        {
            return;
        }

        DrawBackgroundAndBorder(context, GetSnappedBorderBounds(Bounds), Background, default, 0, CornerRadius);
    }

    protected override void OnRenderOverlay(IGraphicsContext context)
    {
        double thickness = BorderThickness;
        if (IsTemplateApplied || _isFirst || thickness <= 0)
        {
            return;
        }

        // Neighbours snap their edges independently, so the divider goes on this segment's own snapped edge,
        // over its content: a hovered button inside would otherwise cover it.
        var edge = LayoutRounding.SnapBoundsRectToPixels(Bounds, GetDpi() / 96.0);
        if (edge.Width <= 0 || edge.Height <= 0)
        {
            return;
        }

        if (_stacksVertically)
        {
            context.DrawLine(new Point(edge.Left, edge.Top), new Point(edge.Right, edge.Top), BorderBrush, thickness, true);
        }
        else
        {
            context.DrawLine(new Point(edge.Left, edge.Top), new Point(edge.Left, edge.Bottom), BorderBrush, thickness, true);
        }
    }
}

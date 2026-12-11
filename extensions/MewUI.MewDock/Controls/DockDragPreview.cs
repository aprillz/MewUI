using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>The labelled chip that follows the pointer while a tab or a group is dragged.</summary>
public sealed class DockDragPreview : ContentControl
{
    static DockDragPreview() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockDragPreview>(DockStyles.CreateDragPreviewStyle);

    private DockDragPreview(string title)
    {
        Content = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis };
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (IsTemplateApplied || Content is not UIElement content)
        {
            return base.MeasureContent(availableSize);
        }

        // The border takes its set thickness, not the whole-pixel one, so the chip keeps one size at every scale.
        var border = new Thickness(BorderThickness);
        content.Measure(availableSize.Deflate(border).Deflate(Padding));
        return content.DesiredSize.Inflate(Padding).Inflate(border);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (IsTemplateApplied || Content is not UIElement content)
        {
            base.ArrangeContent(bounds);
        }
        else
        {
            content.Arrange(GetSnappedBorderBounds(bounds).Deflate(new Thickness(BorderThickness)).Deflate(Padding));
        }
    }

    /// <summary>
    /// A chip for a whole group: the lead tab's name and the count of the other tabs that travel with it, or the
    /// name alone for a group of one.
    /// </summary>
    internal static UIElement BuildGroup(string name, int totalTabs)
    {
        int extra = totalTabs - 1;
        string title = extra switch
        {
            <= 0 => name,
            1 => $"{name} {MewUIDockString.DragChipOneMore.Value}",
            _ => $"{name} {string.Format(MewUIDockString.DragChipManyMore.Value, extra)}",
        };
        return Build(title);
    }

    internal static UIElement Build(string title) => new DockDragPreview(title);
}

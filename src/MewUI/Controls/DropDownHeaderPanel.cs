namespace Aprillz.MewUI.Controls;

/// <summary>
/// The root of the default drop-down templates: the chrome fills the control, the selection display and
/// placeholder fill the header row minus the arrow column and the owner's padding, and the arrow sits in
/// the column at the right. The row asks for the owner's selection-independent width, so a selection
/// never resizes the control.
/// </summary>
internal sealed class DropDownHeaderPanel : Panel
{
    public static readonly MewProperty<Thickness> ContentPaddingProperty =
        MewProperty<Thickness>.Register<DropDownHeaderPanel>(nameof(ContentPadding), Thickness.Zero, MewPropertyOptions.AffectsLayout);

    private readonly DropDownBase _owner;
    private readonly UIElement _chrome;
    private readonly UIElement? _content;
    private readonly UIElement? _placeholder;
    private readonly GlyphElement _chevron;

    public DropDownHeaderPanel(DropDownBase owner, UIElement chrome, UIElement? content, UIElement? placeholder, GlyphElement chevron, Popup popup)
    {
        _owner = owner;
        _chrome = chrome;
        _content = content;
        _placeholder = placeholder;
        _chevron = chevron;

        Add(chrome);
        if (content != null)
        {
            Add(content);
        }

        if (placeholder != null)
        {
            Add(placeholder);
        }

        Add(chevron);
        Add(popup);
    }

    /// <summary>The inset of the selection display inside its area, which the owner's padding sets.</summary>
    public Thickness ContentPadding
    {
        get => GetValue(ContentPaddingProperty);
        set => SetValue(ContentPaddingProperty, value);
    }

    protected override Size MeasureContent(Size availableSize)
    {
        var padding = ContentPadding;
        double band = _owner.ResolveHeaderBandHeight();
        // The row sits inside the pixel-snapped border, which the chrome draws but does not lay out with.
        double borderInset = (_owner.ResolveHeaderHeight() - band) / 2;
        var contentSize = new Size(
            Math.Max(0, availableSize.Width - borderInset * 2 - DropDownBase.ARROW_AREA_WIDTH - padding.HorizontalThickness),
            Math.Max(0, band - padding.VerticalThickness));

        foreach (var child in Children)
        {
            if (child is not UIElement element)
            {
                continue;
            }

            if (ReferenceEquals(element, _chrome))
            {
                element.Measure(availableSize);
            }
            else if (ReferenceEquals(element, _chevron))
            {
                element.Measure(new Size(DropDownBase.ARROW_AREA_WIDTH, band));
            }
            else
            {
                element.Measure(contentSize);
            }
        }

        // With an explicit width the control arranges its template root at that width.
        double width = availableSize.Width;
        if (!double.IsFinite(_owner.Width) || !ReferenceEquals(Parent, _owner))
        {
            width = _owner.MeasureHeaderContentWidth() + DropDownBase.ARROW_AREA_WIDTH + padding.HorizontalThickness + borderInset * 2;
        }
        return new Size(width, _owner.ResolveHeaderHeight());
    }

    protected override void ArrangeContent(Rect bounds)
    {
        // The row comes from the owner's snapped border rather than a rounded child slot, so the
        // selection and arrow sit where the border leaves room for them.
        var header = _owner.GetHeaderBandRect();
        var contentRect = GetContentRect(header);

        foreach (var child in Children)
        {
            if (child is not UIElement element)
            {
                continue;
            }

            if (ReferenceEquals(element, _chrome))
            {
                element.Arrange(bounds);
            }
            else if (ReferenceEquals(element, _chevron))
            {
                element.Arrange(new Rect(header.Right - DropDownBase.ARROW_AREA_WIDTH, header.Y, DropDownBase.ARROW_AREA_WIDTH, header.Height));
                // The arrow is centred in its column exactly, not on the column's rounded slot.
                _chevron.SetExactCenter(new Point(header.Right - DropDownBase.ARROW_AREA_WIDTH / 2, header.Y + header.Height / 2));
            }
            else if (ReferenceEquals(element, _content) || ReferenceEquals(element, _placeholder))
            {
                element.Arrange(contentRect);
            }
            else
            {
                element.Arrange(new Rect(bounds.X, bounds.Y, 0, 0));
            }
        }
    }

    private Rect GetContentRect(Rect header)
    {
        var area = new Rect(header.X, header.Y, Math.Max(0, header.Width - DropDownBase.ARROW_AREA_WIDTH), header.Height);
        return area.Deflate(ContentPadding);
    }

    // A view built from a template is clipped to the selection area; text clips itself only when it overflows,
    // so its antialiased edge is kept when it fits.
    protected override ChildClip? GetChildClip(UIElement child)
        => ReferenceEquals(child, _content) && child is ContentPresenter { ContentTemplate: not null }
            ? new ChildClip(GetContentRect(_owner.GetHeaderBandRect()))
            : null;
}

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Default visual tree for <see cref="SplitButton"/>, applied through its default style
/// (see <see cref="DefaultStyles"/>). One chrome border holds both faces so the control reads as a
/// single button; each face is a real flat button, so hover, press and disabled visuals apply to
/// the half the pointer is on.
/// </summary>
internal static class SplitButtonTemplate
{
    // The width a ComboBox reserves for its arrow, so both controls place the glyph alike.
    private const double GLYPH_AREA_WIDTH = 22;

    private static DelegateControlTemplate<SplitButton>? _instance;

    /// <summary>Gets the shared template definition; each control that applies it builds its own tree.</summary>
    public static DelegateControlTemplate<SplitButton> Instance => _instance ??= new(Build);

    private static Element Build(SplitButton owner, ControlTemplateContext ctx)
    {
        // Only the outer corners round; the shared edge stays square so the two fills meet flush and
        // the pair still reads as one button.
        var primary = new DropDownFaceButton
        {
            Focusable = false,
            IsTabStop = false,
            FaceSide = DropDownFaceSide.Left,
            Content = new ContentPresenter().CenterVertical(),
        }.Column(0);
        ctx.Register(SplitButton.PART_PRIMARY_BUTTON, primary);
        ctx.Bind(primary, UIElement.IsEnabledProperty, SplitButton.IsPrimaryEnabledProperty);
        ctx.Bind(primary, Control.PaddingProperty);
        ctx.Bind(primary, Control.CornerRadiusProperty);

        // The rule is what tells a split button from a plain drop-down button: it marks where the
        // primary action ends and the menu begins. It rides the right edge of the primary column rather
        // than holding a column of its own, so the two faces stay flush. Its colour and width come from
        // its own style and from the owner's style, which names it.
        var splitter = new Separator
        {
            Margin = new(0, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
            // It overlays the primary face, which owns the pointer along that edge.
            IsHitTestVisible = false,
        }.Column(0);
        ctx.Register(SplitButton.NAME_SEPARATOR, splitter);

        var dropDown = new DropDownFaceButton
        {
            Focusable = false,
            IsTabStop = false,
            FaceSide = DropDownFaceSide.Right,
            Padding = Thickness.Zero,
            Content = new GlyphElement { Kind = GlyphKind.ChevronDown }.Center(),
        }.Column(1);
        ctx.Register(SplitButton.PART_DROP_DOWN_BUTTON, dropDown);
        ctx.Bind(dropDown, Control.CornerRadiusProperty);

        var chrome = new Border
        {
            Child = new Grid()
                .Columns(GridLength.Star, GridLength.Pixels(GLYPH_AREA_WIDTH))
                .Children(primary, splitter, dropDown),
            ClipToBounds = true,
        };
        ctx.BindChrome(chrome);

        return chrome;
    }
}

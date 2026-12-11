namespace Aprillz.MewUI.Controls;

/// <summary>
/// Default visual tree for <see cref="Expander"/>, applied through its default style
/// (see <see cref="DefaultStyles"/>). A header toggle row with a chevron, then the content below it.
/// </summary>
internal static class ExpanderTemplate
{
    // Width of the chevron column left of the header.
    private const double GLYPH_AREA_WIDTH = 20;

    private const string HEADER_TOGGLE_STYLE = "expander-header-toggle";

    // Without a static constructor the type is beforefieldinit, and nothing reads the field below,
    // so the registration could still be pending when the header row resolves its style name.
    static ExpanderTemplate() { }

    private static readonly bool _headerToggleStyleRegistered =
        FrameworkNamedStyles.Register(HEADER_TOGGLE_STYLE, CreateHeaderToggleStyle);

    private static DelegateControlTemplate<Expander>? _instance;

    /// <summary>Gets the shared template definition; each control that applies it builds its own tree.</summary>
    public static DelegateControlTemplate<Expander> Instance
        => _instance ??= new DelegateControlTemplate<Expander>(Build);

    private static Element Build(Expander owner, ControlTemplateContext ctx)
    {
        var glyph = new GlyphElement
        {
            Width = GLYPH_AREA_WIDTH,
            MinHeight = GLYPH_AREA_WIDTH,
            VerticalAlignment = VerticalAlignment.Center,
        }.DockLeft();
        ctx.Bind(glyph, GlyphElement.KindProperty, Expander.IsExpandedProperty,
            static expanded => expanded ? GlyphKind.ChevronDown : GlyphKind.ChevronRight);
        ctx.Bind(glyph, GlyphElement.GlyphSizeProperty, Expander.GlyphSizeProperty);

        var headerPresenter = new ContentPresenter
        {
            ContentSource = HeaderedContentControl.HeaderProperty,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // The header text and chevron take the Expander's own foreground, not the toggle's state colors.
        var headerRow = new DockPanel().Children(glyph, headerPresenter);
        ctx.Bind(headerRow, TextElement.ForegroundProperty);

        var toggle = new ToggleButton
        {
            StyleName = HEADER_TOGGLE_STYLE,
            // The Expander is the focus target and the tab stop; the row only takes the click.
            Focusable = false,
            IsTabStop = false,
            Content = headerRow,
        }.DockTop();
        ctx.Register(Expander.PART_HEADER_TOGGLE, toggle);

        var contentPresenter = new ContentPresenter();
        ctx.Bind(contentPresenter, UIElement.IsVisibleProperty, Expander.IsExpandedProperty);
        ctx.Bind(contentPresenter, FrameworkElement.MarginProperty, HeaderedContentControl.HeaderSpacingProperty,
            static spacing => new Thickness(0, Math.Max(0, spacing), 0, 0));

        var chrome = new Border
        {
            Child = new DockPanel { LastChildFill = true }.Children(toggle, contentPresenter),
        };
        ctx.BindChrome(chrome);
        ctx.Bind(chrome, Control.PaddingProperty);
        return chrome;
    }

    // The header row draws no button face in any state; the Expander's own style carries the look.
    private static Style CreateHeaderToggleStyle() =>
        new(typeof(ToggleButton))
        {
            Setters =
            [
                Setter.Create(Control.BorderThicknessProperty, 0.0),
                Setter.Create(Control.CornerRadiusProperty, 0.0),
                Setter.Create(Control.PaddingProperty, Thickness.Zero),
                Setter.Create(FrameworkElement.MinHeightProperty, 0.0),
                Setter.Create(FrameworkElement.MinWidthProperty, 0.0),
            ],
            Triggers =
            [
                // No condition: the toggle button's own states would otherwise show through.
                new StateTrigger
                {
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, Color.Transparent),
                        Setter.Create(Control.BorderBrushProperty, Color.Transparent),
                    ],
                },
            ],
        };
}

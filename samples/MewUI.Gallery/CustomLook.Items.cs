using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private static void DefineItems(StyleSheet sheet)
    {
        sheet.Define<ListBox>(Style.DeriveFromDefault<ListBox>(
            setters: [.. ListSetters(), Setter.Create(ListBox.ZebraStripingProperty, false), TemplateOf<ListBox>(static (_, ctx) => BuildList(ctx, ItemsControl.PART_ITEMS_HOST))],
            triggers: ListTriggers()));
        sheet.Define<TreeView>(Style.DeriveFromDefault<TreeView>(
            setters: [.. ListSetters(), TemplateOf<TreeView>(static (_, ctx) => BuildList(ctx, TreeView.PART_ITEMS_HOST))],
            triggers: ListTriggers()));
        sheet.Define<GridView>(Style.DeriveFromDefault<GridView>(
            setters: [.. ListSetters(), Setter.Create(GridView.ZebraStripingProperty, false), TemplateOf<GridView>(static (_, ctx) => BuildList(ctx, GridView.PART_ITEMS_HOST))],
            triggers: ListTriggers()));

        // The list in a NavigationView pane lies on the pane's own panel, so it draws no chrome.
        sheet.Define<NavigationList>(NavigationListStyle());

        // The lists a ComboBox and a NavigationView create carry framework style names, which win over type rules.
        sheet.Define(BuiltInStyles.ComboBoxPopup, static () => Style.DeriveFromDefault<ListBox>(
            setters:
            [
                Background(Panel),
                BorderThickness(0),
                Foreground(Ink),
                TemplateOf<ListBox>(static (_, ctx) => BuildList(ctx, ItemsControl.PART_ITEMS_HOST)),
            ],
            triggers: [WhenDisabled(Foreground(DisabledInk))]));
        sheet.Define(NAVIGATION_PANE_LIST, NavigationListStyle);
        sheet.Define(NAVIGATION_ITEM, static () => Style.DeriveFromDefault<ItemContainer>(
            setters: [Background(Color.Transparent), Corners(ROW_RADIUS), Foreground(Ink), MinHeight(36)],
            triggers: RowTriggers(),
            transitions: ColorTransitions));

        sheet.Define<ItemContainer>(Style.DeriveFromDefault<ItemContainer>(
            setters: [Background(Color.Transparent), Corners(ROW_RADIUS)],
            triggers: RowTriggers(),
            transitions: ColorTransitions));
        sheet.Define<GridViewRow>(Style.DeriveFromDefault<GridViewRow>(
            setters: [Background(Color.Transparent), BorderBrush(Color.Transparent), Corners(ROW_RADIUS)],
            triggers: RowTriggers(),
            transitions: ColorTransitions));
        // The header row stays a square band; the header under the pointer shows a rounded face inside it.
        sheet.Define<GridViewColumnHeader>(Style.DeriveFromDefault<GridViewColumnHeader>(
            setters:
            [
                Background(SurfaceHot.WithAlpha(0)),
                BorderBrush(Line),
                Corners(ROW_RADIUS - 2),
                Foreground(InkMuted),
                Padding(new Thickness(8, 2, 8, 2)),
                TemplateOf<GridViewColumnHeader>(BuildColumnHeader),
            ],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot), Foreground(Ink)),
                WhenDisabled(Foreground(DisabledInk)),
            ],
            transitions: ColorTransitions));

        sheet.Define<TabControl>(Style.DeriveFromDefault<TabControl>(
            setters:
            [
                Background(Panel),
                BorderBrush(Line),
                BorderThickness(1),
                Corners(PANEL_RADIUS),
                Foreground(Ink),
                Padding(new Thickness(14)),
                TemplateOf<TabControl>(BuildTabControl),
            ],
            triggers: [When(VisualStateFlags.FocusVisible, BorderBrush(Accent)), PanelDisabled()]));
        sheet.Define<TabHeaderButton>(Style.DeriveFromDefault<TabHeaderButton>(
            setters:
            [
                Background(Color.Transparent),
                BorderThickness(0),
                Corners(TAB_HEIGHT / 2),
                Foreground(InkMuted),
                Padding(new Thickness(14, 0, 14, 0)),
                MinHeight(TAB_HEIGHT),
                TemplateOf<TabHeaderButton>(BuildFace),
            ],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot), Foreground(Ink)),
                When(VisualStateFlags.Pressed, Background(SurfacePressed), Foreground(Ink)),
                WhenDisabled(Foreground(DisabledInk)),
                .. MarkedTriggers(VisualStateFlags.Selected),
            ],
            transitions: ColorTransitions));

        sheet.Define<SegmentedControl>(Style.DeriveFromDefault<SegmentedControl>(
            setters: [.. StripSetters(), TemplateOf<SegmentedControl>(static (_, ctx) => BuildStrip(ctx))],
            triggers: [When(VisualStateFlags.FocusVisible, BorderBrush(Accent)), PanelDisabled()]));
        sheet.Define<ButtonGroup>(Style.DeriveFromDefault<ButtonGroup>(
            setters: [.. StripSetters(), TemplateOf<ButtonGroup>(static (_, ctx) => BuildStrip(ctx))],
            triggers: [PanelDisabled()]));
        // One segment of either strip: a pill with a gap to its neighbours and no divider.
        sheet.Define<SegmentedItem>(Style.DeriveFromDefault<SegmentedItem>(
            setters:
            [
                Background(Color.Transparent),
                BorderThickness(0),
                Corners(PILL_RADIUS - 4),
                Foreground(Ink),
                Setter.Create(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0)),
                TemplateOf<SegmentedItem>(BuildFace),
            ],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot)),
                WhenDisabled(Foreground(DisabledInk)),
                .. MarkedTriggers(VisualStateFlags.Selected),
            ],
            transitions: ColorTransitions));

        // The buttons of a ButtonGroup carry framework style names, which win over the Button and ToggleButton rules.
        sheet.Define(BuiltInStyles.ButtonGroupButton, static () => Style.DeriveFromDefault<Button>(
            setters: [.. GroupButtonSetters(), TemplateOf<Button>(BuildFace)],
            triggers: GroupButtonTriggers(),
            transitions: ColorTransitions));
        sheet.Define(BuiltInStyles.ButtonGroupToggleButton, static () => Style.DeriveFromDefault<ToggleButton>(
            setters: [.. GroupButtonSetters(), TemplateOf<ToggleButton>(BuildFace)],
            triggers: [.. GroupButtonTriggers(), .. MarkedTriggers(VisualStateFlags.Checked)],
            transitions: ColorTransitions));
    }

    private static SetterBase[] GroupButtonSetters() =>
    [
        Background(SurfaceHot.WithAlpha(0)),
        BorderBrush(Accent.WithAlpha(0)),
        BorderThickness(1),
        Corners(PILL_RADIUS - 4),
        Foreground(Ink),
        MinHeight(0),
    ];

    private static StateTrigger[] GroupButtonTriggers() =>
    [
        When(VisualStateFlags.Hot, Background(SurfaceHot)),
        When(VisualStateFlags.Pressed, Background(SurfacePressed)),
        When(VisualStateFlags.FocusVisible, BorderBrush(Accent)),
        WhenDisabled(Background(SurfaceHot.WithAlpha(0)), Foreground(DisabledInk)),
    ];

    // Tab headers are pills inside a pill strip, so the strip is TAB_HEIGHT plus its padding and border.
    private const double TAB_HEIGHT = 26;

    // The style names a NavigationView gives its pane lists and their rows; they are not public, so the sample repeats them.
    private const string NAVIGATION_PANE_LIST = "navigation-view-pane-list";
    private const string NAVIGATION_ITEM = "navigation-view-item";

    private static Style NavigationListStyle() => Style.DeriveFromDefault<NavigationList>(
        setters:
        [
            Background(Color.Transparent),
            BorderThickness(0),
            Foreground(Ink),
            RingBrush(Color.Transparent),
            TemplateOf<NavigationList>(BuildNavigationList),
        ],
        triggers: [When(VisualStateFlags.FocusVisible, RingBrush(Accent)), WhenDisabled(Foreground(DisabledInk))]);

    private static SetterBase[] ListSetters() =>
    [
        Background(Panel),
        BorderBrush(Line),
        BorderThickness(1),
        Corners(PANEL_RADIUS),
        Foreground(Ink),
        Padding(new Thickness(6)),
    ];

    private static StateTrigger[] ListTriggers() =>
    [
        When(VisualStateFlags.Focused, BorderBrush(Accent)),
        PanelDisabled(),
    ];

    private static StateTrigger[] RowTriggers() =>
    [
        When(VisualStateFlags.Hot, Background(SurfaceHot)),
        WhenDisabled(Foreground(DisabledInk)),
        .. MarkedTriggers(VisualStateFlags.Selected),
    ];

    private static SetterBase[] StripSetters() =>
    [
        Background(Panel),
        BorderBrush(Line),
        BorderThickness(1),
        Corners(PILL_RADIUS),
        Foreground(Ink),
        Padding(new Thickness(3)),
        MinHeight(FIELD_HEIGHT),
    ];

    // The host is the frame itself: the items take the control's padding on their own.
    private static Element BuildStrip(ControlTemplateContext ctx)
    {
        var frame = Host(ctx, ItemsControl.PART_ITEMS_HOST);
        ctx.BindChrome(frame);
        return frame;
    }

    private static Element BuildNavigationList(NavigationList owner, ControlTemplateContext ctx)
    {
        // The pane sets the list's own border and background, so the keyboard focus shows on a ring of the template's.
        var ring = new Border { BorderThickness = 1, CornerRadius = ROW_RADIUS + 2, Child = Host(ctx, ItemsControl.PART_ITEMS_HOST) };
        ctx.Register(NAME_RING, ring);
        return ring;
    }

    private static Element BuildList(ControlTemplateContext ctx, string hostPart)
    {
        // The list insets its items by its padding inside the host, so the chrome takes none.
        return Chrome(ctx, RowHost(ctx, hostPart), bindPadding: false);
    }

    private static Border RowHost(ControlTemplateContext ctx, string hostPart)
    {
        var host = Host(ctx, hostPart);

        // A list rounds its rows to the corner of the border around them, so the host carries the row radius.
        host.CornerRadius = ROW_RADIUS;
        return host;
    }

    private static Element BuildColumnHeader(GridViewColumnHeader owner, ControlTemplateContext ctx)
    {
        var sortMark = new GlyphElement { Margin = new Thickness(6, 0, 0, 0) }.Center().DockRight();
        ctx.Bind(sortMark, GlyphElement.KindProperty, GridViewColumnHeader.SortDirectionProperty,
            static direction => direction == GridViewSortDirection.Ascending ? GlyphKind.ChevronUp : GlyphKind.ChevronDown);
        ctx.Bind(sortMark, UIElement.IsVisibleProperty, GridViewColumnHeader.SortDirectionProperty,
            static direction => direction != GridViewSortDirection.None);

        var face = new Border
        {
            Margin = new Thickness(2),
            Child = new DockPanel().Children(sortMark, new ContentPresenter { VerticalAlignment = VerticalAlignment.Center }),
        };
        ctx.Bind(face, Control.BackgroundProperty);
        ctx.Bind(face, Control.CornerRadiusProperty);
        ctx.Bind(face, Control.PaddingProperty);

        // The rule along the bottom parts the header row from the rows, in the header's border colour.
        var rule = new Border { Height = 1 }.DockBottom();
        ctx.Bind(rule, Control.BackgroundProperty, Control.BorderBrushProperty);
        var band = new DockPanel().Children(rule);

        // A templated header draws the divider at its trailing edge itself; the filler past the last column has none.
        if (owner.Column != null)
        {
            var divider = new Border { Width = 1, Margin = new Thickness(0, 6, 0, 6) }.DockRight();
            ctx.Bind(divider, Control.BackgroundProperty, Control.BorderBrushProperty);
            band.Add(divider);
        }

        band.Add(face);
        return new Border { Background = Surface, Child = band };
    }

    private static Element BuildTabControl(TabControl owner, ControlTemplateContext ctx)
    {
        var strip = new Border
        {
            Child = Host(ctx, TabControl.PART_HEADERS_HOST),
            Background = Panel,
            BorderBrush = Line,
            BorderThickness = 1,
            CornerRadius = TAB_HEIGHT / 2 + 4,
            Padding = new Thickness(3),
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        var page = new Border { Child = new ContentPresenter() };
        ctx.BindChrome(page);
        ctx.Bind(page, Control.PaddingProperty);

        return new DockPanel().Children(strip.DockTop(), page);
    }
}

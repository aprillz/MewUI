using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private static void DefineContainers(StyleSheet sheet)
    {
        sheet.Define<Expander>(Look<Expander>(
            setters: [.. PanelSetters(), BadgeFill(Accent), TemplateOf<Expander>(BuildExpander)],
            triggers: [When(VisualStateFlags.FocusVisible, BorderBrush(Accent)), PanelDisabled(BadgeFill(DisabledInk))]));
        sheet.Define<GroupBox>(Look<GroupBox>(
            setters: [.. PanelSetters(), BadgeFill(Accent), TemplateOf<GroupBox>(BuildGroupBox)],
            triggers: [PanelDisabled(BadgeFill(DisabledInk))]));
        sheet.Define<ScrollViewer>(Look<ScrollViewer>(
            setters: [.. PanelSetters(), Padding(new Thickness(4)), TemplateOf<ScrollViewer>(BuildScrollViewer)],
            triggers: [PanelDisabled()]));
        sheet.Define<Calendar>(Look<Calendar>(
            setters: [.. PanelSetters(), Padding(new Thickness(10)), TemplateOf<Calendar>(BuildCalendar)],
            triggers: [When(VisualStateFlags.FocusVisible, BorderBrush(Accent)), PanelDisabled()]));
        sheet.Define(DatePicker.PopupStyleName, static () => Look<Calendar>(
            setters: [.. PanelSetters(), BorderThickness(0), Padding(new Thickness(6)), TemplateOf<Calendar>(BuildCalendar)],
            triggers: [PanelDisabled()]));
        sheet.Define<CalendarCell>(Look<CalendarCell>(
            setters: [Background(Color.Transparent), BorderBrush(Color.Transparent), Corners(PILL_RADIUS), Foreground(Ink)],
            triggers:
            [
                new StateTrigger { MatchCustom = (uint)CalendarCellStates.OtherMonth, Setters = [Foreground(InkMuted)] },
                new StateTrigger { MatchCustom = (uint)CalendarCellStates.DayOfWeek, Setters = [Foreground(Accent)] },
                new StateTrigger { MatchCustom = (uint)CalendarCellStates.Today, Setters = [BorderBrush(Accent)] },
                When(VisualStateFlags.Hot, Background(SurfaceHot)),
                WhenDisabled(Foreground(DisabledInk)),
                new StateTrigger { MatchCustom = (uint)CalendarCellStates.Today, Exclude = VisualStateFlags.Enabled, Setters = [BorderBrush(DisabledInk)] },
                .. MarkedTriggers(VisualStateFlags.Selected),
            ],
            transitions: ColorTransitions));
        sheet.Define<NavigationView>(Look<NavigationView>(
            setters:
            [
                .. PanelSetters(),
                Padding(Thickness.Zero),
                // The rail holds a square row inside the inset its list gives its rows.
                Setter.Create(NavigationView.CompactPaneWidthProperty, 48.0),
                TemplateOf<NavigationView>(BuildNavigationView),
            ],
            triggers: [PanelDisabled()]));
        sheet.Define<Label>(Look<Label>(
            setters:
            [
                Background(Accent.WithAlpha(48)),
                // A hairline inset around the text; no line shows, since the style sets no border brush.
                BorderThickness(0.5),
                Corners(10),
                Foreground(Accent),
                Padding(new Thickness(10, 3, 10, 3)),
                TemplateOf<Label>(BuildLabel),
            ],
            triggers: [WhenDisabled(Background(DisabledSurface), Foreground(DisabledInk))]));
        sheet.Define<ToolTip>(Look<ToolTip>(
            setters:
            [
                Background(Accent),
                BorderThickness(0),
                Corners(PANEL_RADIUS),
                Foreground(InkOnAccent),
                Padding(new Thickness(12, 6, 12, 6)),
                .. PopupFontSetters(),
                TemplateOf<ToolTip>(static (_, ctx) => Chrome(ctx, new ContentPresenter())),
            ]));
    }

    private static SetterBase[] PanelSetters() =>
    [
        Background(Panel),
        BorderBrush(Line),
        BorderThickness(1),
        Corners(PANEL_RADIUS),
        Foreground(Ink),
        Padding(new Thickness(12)),
    ];

    private static Element BuildExpander(Expander owner, ControlTemplateContext ctx)
    {
        var glyph = new GlyphElement().Center();
        ctx.Bind(glyph, GlyphElement.KindProperty, Expander.IsExpandedProperty,
            static expanded => expanded ? GlyphKind.ChevronDown : GlyphKind.ChevronRight);
        var badge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = 11,
            Margin = new Thickness(0, 0, 10, 0),
            Child = glyph,
        }.DockLeft();
        Paint(badge, InkOnAccent);
        ctx.Register(NAME_BADGE, badge);

        var header = new ContentPresenter { ContentSource = HeaderedContentControl.HeaderProperty, VerticalAlignment = VerticalAlignment.Center };
        var toggle = new ToggleButton
        {
            StyleName = PLAIN_TOGGLE,
            Focusable = false,
            IsTabStop = false,
            Content = new DockPanel().Children(badge, header),
        }.DockTop();
        ctx.Register(Expander.PART_HEADER_TOGGLE, toggle);

        var content = new ContentPresenter { Margin = new Thickness(32, 10, 0, 0) };
        ctx.Bind(content, UIElement.IsVisibleProperty, Expander.IsExpandedProperty);

        return Chrome(ctx, new DockPanel { LastChildFill = true }.Children(toggle, content));
    }

    private static Element BuildGroupBox(GroupBox owner, ControlTemplateContext ctx)
    {
        var header = new Border
        {
            CornerRadius = 10,
            Padding = new Thickness(10, 2, 10, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 10),
            Child = new ContentPresenter { ContentSource = HeaderedContentControl.HeaderProperty },
        }.DockTop();
        Paint(header, InkOnAccent);
        ctx.Register(NAME_BADGE, header);

        return Chrome(ctx, new DockPanel { LastChildFill = true }.Children(header, new ContentPresenter()));
    }

    private static Element BuildScrollViewer(ScrollViewer owner, ControlTemplateContext ctx)
    {
        // The viewer's padding lies between the content and a bar, so each bar keeps half of it clear of the border.
        var vertical = new ScrollBar { Orientation = Orientation.Vertical, Width = SCROLL_BAR_SIZE }.DockRight();
        ctx.Bind(vertical, FrameworkElement.MarginProperty, Control.PaddingProperty,
            static padding => new Thickness(0, padding.Top / 2, padding.Right / 2, padding.Bottom / 2));
        ctx.Register(ScrollViewer.PART_VERTICAL_SCROLL_BAR, vertical);
        var horizontal = new ScrollBar { Orientation = Orientation.Horizontal, Height = SCROLL_BAR_SIZE }.DockBottom();
        ctx.Bind(horizontal, FrameworkElement.MarginProperty, Control.PaddingProperty,
            static padding => new Thickness(padding.Left / 2, 0, padding.Right / 2, padding.Bottom / 2));
        ctx.Register(ScrollViewer.PART_HORIZONTAL_SCROLL_BAR, horizontal);

        // The viewer insets its content by its padding inside the host, so the chrome takes none.
        return Chrome(ctx, new DockPanel { LastChildFill = true }.Children(vertical, horizontal, Host(ctx, ScrollViewer.PART_CONTENT_HOST)), bindPadding: false);
    }

    private static Element BuildCalendar(Calendar owner, ControlTemplateContext ctx)
    {
        var previous = NavButton(GlyphKind.ChevronLeft).DockLeft();
        ctx.Register(Calendar.PART_PREVIOUS_BUTTON, previous);
        var next = NavButton(GlyphKind.ChevronRight).DockRight();
        ctx.Register(Calendar.PART_NEXT_BUTTON, next);
        var title = new Button { StyleName = GHOST_BUTTON, FontWeight = FontWeight.SemiBold };
        ctx.Register(Calendar.PART_HEADER_BUTTON, title);

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }.Children(previous, next, title).DockTop();
        return Chrome(ctx, new DockPanel { LastChildFill = true }.Children(header, Host(ctx, Calendar.PART_VIEW_HOST)));
    }

    private static Button NavButton(GlyphKind kind)
        => new()
        {
            StyleName = GHOST_BUTTON,
            Focusable = false,
            IsTabStop = false,
            Width = 28,
            Padding = Thickness.Zero,
            Content = new GlyphElement { Kind = kind },
        };

    private static Element BuildNavigationView(NavigationView owner, ControlTemplateContext ctx)
    {
        var content = Host(ctx, NavigationView.PART_CONTENT_HOST);

        var pane = Host(ctx, NavigationView.PART_PANE_HOST);
        pane.HorizontalAlignment = HorizontalAlignment.Left;
        pane.Background = Surface;
        pane.CornerRadius = PANEL_RADIUS;
        pane.Padding = new Thickness(6, 40, 6, 6);
        ctx.Bind(pane, FrameworkElement.WidthProperty, NavigationView.PaneHostWidthProperty);
        ctx.Bind(pane, FrameworkElement.MarginProperty, NavigationView.PaneHostMarginProperty);
        ctx.Bind(content, FrameworkElement.MarginProperty, NavigationView.ContentHostMarginProperty);

        var toggle = new Button
        {
            StyleName = GHOST_BUTTON,
            Width = 32,
            Height = 28,
            Padding = Thickness.Zero,
            Margin = new Thickness(8, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Content = new GlyphElement { Kind = GlyphKind.Hamburger },
        };
        ctx.Register(NavigationView.PART_PANE_TOGGLE, toggle);
        ctx.Bind(toggle, UIElement.IsVisibleProperty, NavigationView.IsPaneToggleButtonVisibleProperty);

        var chrome = new Border { ClipToBounds = true, Child = new Grid().Children(content, pane, toggle) };
        ctx.BindChrome(chrome);
        return chrome;
    }

    private static Element BuildLabel(Label owner, ControlTemplateContext ctx)
    {
        var text = new TextBlock();
        ctx.Bind(text, TextBlock.TextProperty, Label.TextProperty, static value => value.Replace("_", string.Empty));
        ctx.Bind(text, TextBlock.TextAlignmentProperty, Label.TextAlignmentProperty);
        return Chrome(ctx, text);
    }
}

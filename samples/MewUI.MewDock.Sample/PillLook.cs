using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock;
using Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// A custom look for the dock made only of type rules, one for every dock part: pill-shaped tabs that stand apart
/// from rounded frames, on the groups and on the auto-hide strips alike.
/// </summary>
internal static class PillLook
{
    private const double STRIP_THICKNESS = 34;
    private const double PILL_INSET = 4;
    private const double PILL_RADIUS = 13;
    private const double FRAME_RADIUS = 8;

    public static StyleSheet Create()
    {
        var sheet = new StyleSheet();
        sheet.Define<DockTabButton>(CreateTabStyle());
        sheet.Define<DockEdgeTabButton>(CreateEdgeTabStyle());
        sheet.Define<DockTabStrip>(CreateStripStyle());
        // The pills do not touch the frame, so the frame keeps its border under the selected tab.
        sheet.Define<DockGroupView>(new Style(typeof(DockGroupView))
        {
            Setters =
            [
                Setter.Create(DockGroupView.JoinsSelectedTabProperty, false),
                Setter.Create(Control.CornerRadiusProperty, FRAME_RADIUS),
            ],
        });
        sheet.Define<DockEdgeBar>(new Style(typeof(DockEdgeBar))
        {
            Setters = [Setter.Create(Control.CornerRadiusProperty, FRAME_RADIUS)],
        });
        sheet.Define<DockCaption>(CreateCaptionStyle());
        sheet.Define<DockGlyphButton>(new Style(typeof(DockGlyphButton))
        {
            Setters = [Setter.Create(Control.CornerRadiusProperty, 9.0)],
        });
        sheet.Define<DockSplitter>(new Style(typeof(DockSplitter))
        {
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(72))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(128))],
                },
            ],
        });
        sheet.Define<DockDropIndicator>(new Style(typeof(DockDropIndicator))
        {
            Setters =
            [
                Setter.Create(Control.CornerRadiusProperty, FRAME_RADIUS),
                Setter.Create(Control.BorderThicknessProperty, 1.0),
            ],
        });
        sheet.Define<DockGuideButton>(new Style(typeof(DockGuideButton))
        {
            Setters = [Setter.Create(Control.CornerRadiusProperty, FRAME_RADIUS)],
        });
        sheet.Define<DockDragPreview>(new Style(typeof(DockDragPreview))
        {
            Setters =
            [
                Setter.Create(Control.CornerRadiusProperty, 14.0),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
                Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent),
                Setter.Create(Control.ForegroundProperty, (Theme theme) => theme.Palette.AccentText),
            ],
        });
        return sheet;
    }

    // The strip is as thick down a side as it is high along the top or bottom, so a pill has the same room on every edge.
    private static Style CreateStripStyle() => new(typeof(DockTabStrip))
    {
        Setters =
        [
            Setter.Create(FrameworkElement.MinHeightProperty, STRIP_THICKNESS),
            Setter.Create(DockTabStrip.SpacingProperty, 4.0),
            Setter.Create(Control.BackgroundProperty, Color.Transparent),
        ],
        Triggers =
        [
            SideStripTrigger(DockEdge.Left),
            SideStripTrigger(DockEdge.Right),
        ],
    };

    private static StateTrigger SideStripTrigger(DockEdge edge) => new()
    {
        Conditions = [PropertyCondition.When(DockTabStrip.EdgeProperty, edge)],
        Setters =
        [
            Setter.Create(FrameworkElement.MinHeightProperty, 0.0),
            Setter.Create(FrameworkElement.MinWidthProperty, STRIP_THICKNESS),
        ],
    };

    // The template replaces the tab's own drawing with a rounded Border, so the open-sided default shape goes away.
    private static Style CreateTabStyle() => new(typeof(DockTabButton))
    {
        Setters =
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DockTabButton>(static (owner, context) =>
            {
                var close = new DockGlyphButton { Kind = DockGlyphKind.TabClose };
                context.Register(DockTabButton.PART_CLOSE_BUTTON, close);

                var layout = new DockPanel { LastChildFill = true, Spacing = 6 };
                layout.Add(close.DockRight());
                layout.Add(new ContentPresenter().CenterVertical());

                var pill = new Border { Child = layout, Margin = new Thickness(0, PILL_INSET, 0, PILL_INSET) };
                context.BindChrome(pill);
                context.Bind(pill, Control.PaddingProperty);
                return pill;
            })),
            Setter.Create(Control.CornerRadiusProperty, PILL_RADIUS),
            Setter.Create(Control.PaddingProperty, new Thickness(12, 0, 6, 0)),
            Setter.Create(Control.BorderThicknessProperty, 0.0),
            Setter.Create(Control.BackgroundProperty, Color.Transparent),
        ],
        Triggers =
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Hot,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(32))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Selected,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(56))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Selected | VisualStateFlags.Active,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent),
                    Setter.Create(Control.ForegroundProperty, (Theme theme) => theme.Palette.AccentText),
                ],
            },
        ],
    };

    // The tab hands over its header already turned for a side strip, so the template only turns its own inset and padding.
    private static Style CreateEdgeTabStyle() => new(typeof(DockEdgeTabButton))
    {
        Setters =
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DockEdgeTabButton>(static (owner, context) =>
            {
                bool isSideStrip = owner.Edge is DockEdge.Left or DockEdge.Right;
                var pill = new Border
                {
                    Child = new ContentPresenter().Center(),
                    Margin = isSideStrip
                        ? new Thickness(PILL_INSET, 0, PILL_INSET, 0)
                        : new Thickness(0, PILL_INSET, 0, PILL_INSET),
                };
                context.BindChrome(pill);
                context.Bind(pill, Control.PaddingProperty);
                return pill;
            })),
            Setter.Create(Control.CornerRadiusProperty, PILL_RADIUS),
            Setter.Create(Control.PaddingProperty, new Thickness(12, 0, 12, 0)),
            Setter.Create(Control.BorderThicknessProperty, 0.0),
            Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(24)),
        ],
        Triggers =
        [
            SideEdgeTabTrigger(DockEdge.Left),
            SideEdgeTabTrigger(DockEdge.Right),
            new StateTrigger
            {
                Match = VisualStateFlags.Hot,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(56))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Selected,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent),
                    Setter.Create(Control.ForegroundProperty, (Theme theme) => theme.Palette.AccentText),
                ],
            },
        ],
    };

    private static StateTrigger SideEdgeTabTrigger(DockEdge edge) => new()
    {
        Conditions = [PropertyCondition.When(DockEdgeTabButton.EdgeProperty, edge)],
        Setters = [Setter.Create(Control.PaddingProperty, new Thickness(0, 12, 0, 12))],
    };

    // The caption is a rounded bar of its own inside the frame, tinted while its group or panel is active.
    private static Style CreateCaptionStyle() => new(typeof(DockCaption))
    {
        Setters =
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DockCaption>(static (owner, context) =>
            {
                var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                context.Bind(title, TextBlock.TextProperty, DockCaption.TitleProperty);

                var menu = new DockGlyphButton { Kind = DockGlyphKind.Menu };
                context.Register(DockCaption.PART_MENU_BUTTON, menu);
                var pin = new DockGlyphButton { Kind = owner.IsAutoHidden ? DockGlyphKind.Pin : DockGlyphKind.Unpin };
                context.Register(DockCaption.PART_PIN_BUTTON, pin);
                var close = new DockGlyphButton { Kind = DockGlyphKind.Close };
                context.Register(DockCaption.PART_CLOSE_BUTTON, close);

                var layout = new DockPanel { LastChildFill = true, Spacing = 2 };
                layout.Add(close.DockRight());
                layout.Add(pin.DockRight());
                layout.Add(menu.DockRight());
                layout.Add(title);

                var bar = new Border { Child = layout, Margin = new Thickness(3) };
                context.BindChrome(bar);
                context.Bind(bar, Control.PaddingProperty);
                return bar;
            })),
            Setter.Create(FrameworkElement.HeightProperty, 32.0),
            Setter.Create(Control.CornerRadiusProperty, 6.0),
            Setter.Create(Control.PaddingProperty, new Thickness(8, 0, 4, 0)),
            Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(20)),
        ],
        Triggers =
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Active,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme theme) => theme.Palette.Accent.WithAlpha(72))],
            },
        ],
    };
}

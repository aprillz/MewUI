using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// The default styles of the dock part types. Each part registers its factory with <see cref="DefaultStyles"/>, so
/// an application style sheet sits on top of these and a style that sets one value keeps the states defined here.
/// Every color is a theme resolver, which lets one style instance serve every theme.
/// </summary>
internal static class DockStyles
{
    private static readonly Transition[] ColorTransitions =
    [
        Transition.Create(Control.BackgroundProperty),
        Transition.Create(Control.ForegroundProperty),
        Transition.Create(Control.BorderBrushProperty),
    ];

    private static Color ActiveBorder(Theme theme) => theme.Palette.ControlBorder.Lerp(theme.Palette.Accent, 0.75);

    private static Color HotBorder(Theme theme) => Color.Composite(theme.Palette.ControlBorder, theme.Palette.AccentBorderHotOverlay);

    /// <summary>The frame of a revealed auto-hide panel, highlighted toward the accent while the panel is active.</summary>
    internal static Style CreateEdgeBarStyle() => new(typeof(DockEdgeBar))
    {
        BasedOn = Style.ForType<Control>(),
        Transitions = [Transition.Create(Control.BorderBrushProperty)],
        Setters =
        [
            Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ContainerBackground),
            Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder),
        ],
        Triggers =
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Active,
                Setters = [Setter.Create(Control.BorderBrushProperty, ActiveBorder)],
            },
        ],
    };

    /// <summary>The frame around a group's content, highlighted toward the accent while the group is active.</summary>
    internal static Style CreateGroupViewStyle() => new(typeof(DockGroupView))
    {
        BasedOn = Style.ForType<Control>(),
        Transitions = [Transition.Create(Control.BorderBrushProperty)],
        Setters =
        [
            // The selected tab takes the same fill, so it opens into the frame without a visible edge.
            Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ContainerBackground),
            Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder),
        ],
        Triggers =
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Active,
                Setters = [Setter.Create(Control.BorderBrushProperty, ActiveBorder)],
            },
        ],
    };

    /// <summary>The band the tabs sit on; its minimum extent across the band is the band's thickness.</summary>
    internal static Style CreateTabStripStyle() => new(typeof(DockTabStrip))
    {
        BasedOn = Style.ForType<Control>(),
        Setters =
        [
            Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ContainerBackground),
            Setter.Create(FrameworkElement.MinHeightProperty, 26.0),
            Setter.Create(DockTabStrip.SpacingProperty, 2.0),
        ],
        Triggers =
        [
            SideStripTrigger(DockEdge.Left),
            SideStripTrigger(DockEdge.Right),
        ],
    };

    // A strip down a side is as thick as a strip along the top or bottom is high.
    private static StateTrigger SideStripTrigger(DockEdge edge) => new()
    {
        Conditions = [PropertyCondition.When(DockTabStrip.EdgeProperty, edge)],
        Setters =
        [
            Setter.Create(FrameworkElement.MinHeightProperty, 0.0),
            Setter.Create(FrameworkElement.MinWidthProperty, 26.0),
        ],
    };

    /// <summary>Transparent at rest with a tinted grip; the accent tints in while hovered and while dragged.</summary>
    internal static Style CreateSplitterStyle() => new(typeof(DockSplitter))
    {
        BasedOn = Style.ForType<Control>(),
        Transitions = ColorTransitions,
        Setters =
        [
            Setter.Create(Control.BackgroundProperty, Color.Transparent),
            Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder.Lerp(t.Palette.Accent, 0.15)),
        ],
        Triggers =
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Hot,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent.WithAlpha(26)),
                    Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder.Lerp(t.Palette.Accent, 0.35)),
                ],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Pressed,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent.WithAlpha(48)),
                    Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder.Lerp(t.Palette.Accent, 0.65)),
                ],
            },
        ],
    };

    /// <summary>
    /// A tab of a group: the selected tab takes the frame's fill, and its border highlights toward the accent
    /// while its group is active.
    /// </summary>
    internal static Style CreateTabButtonStyle() => new(typeof(DockTabButton))
    {
        BasedOn = Style.ForType<Button>(),
        Transitions = ColorTransitions,
        Setters = TabSetters(),
        Triggers = TabTriggers(),
    };

    /// <summary>A tab of an auto-hide strip: the same look as a group's tab, turned to follow a side strip.</summary>
    internal static Style CreateEdgeTabButtonStyle() => new(typeof(DockEdgeTabButton))
    {
        BasedOn = Style.ForType<Button>(),
        Transitions = ColorTransitions,
        Setters = TabSetters(),
        Triggers =
        [
            SideEdgeTabTrigger(DockEdge.Left),
            SideEdgeTabTrigger(DockEdge.Right),
            .. TabTriggers(),
        ],
    };

    // A side strip is narrow: the padding is small across it and the gap to the next tab runs down it.
    private static StateTrigger SideEdgeTabTrigger(DockEdge edge) => new()
    {
        Conditions = [PropertyCondition.When(DockEdgeTabButton.EdgeProperty, edge)],
        Setters =
        [
            Setter.Create(Control.PaddingProperty, new Thickness(2, 8, 2, 8)),
        ],
    };

    private static SetterBase[] TabSetters() =>
    [
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonFace),
        Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder),
        Setter.Create(Control.PaddingProperty, new Thickness(8, 2, 8, 2)),
        Setter.Create(FrameworkElement.MinHeightProperty, 20.0),
    ];

    private static StateTrigger[] TabTriggers() =>
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonHoverBackground),
                Setter.Create(Control.BorderBrushProperty, HotBorder),
            ],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Pressed,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonHoverBackground),
                Setter.Create(Control.BorderBrushProperty, HotBorder),
            ],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Selected,
            Setters = [Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ContainerBackground)],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Selected,
            Exclude = VisualStateFlags.Active,
            Setters = [Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder)],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Selected | VisualStateFlags.Active,
            Setters = [Setter.Create(Control.BorderBrushProperty, ActiveBorder)],
        },
    ];

    /// <summary>A flat title bar: the group's frame shows through it.</summary>
    internal static Style CreateCaptionStyle() => new(typeof(DockCaption))
    {
        BasedOn = Style.ForType<ContentControl>() ?? Style.ForType<Control>(),
        Setters =
        [
            Setter.Create(Control.PaddingProperty, new Thickness(6, 0, 2, 0)),
            Setter.Create(Control.CornerRadiusProperty, 0.0),
            Setter.Create(Control.BorderThicknessProperty, 0.0),
            Setter.Create(FrameworkElement.HeightProperty, 26.0),
        ],
    };

    /// <summary>A small chromeless button: no fill at rest, a translucent fill while hovered or pressed.</summary>
    internal static Style CreateGlyphButtonStyle() => new(typeof(DockGlyphButton))
    {
        BasedOn = Style.ForType<Button>(),
        Transitions =
        [
            Transition.Create(Control.BackgroundProperty),
            Transition.Create(Control.ForegroundProperty),
        ],
        Setters =
        [
            // Hover fill at zero opacity, so the fade to the hover fill keeps its hue.
            Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonHoverBackground.WithAlpha(0)),
            Setter.Create(Control.BorderThicknessProperty, 0.0),
            Setter.Create(Control.PaddingProperty, new Thickness(0)),
            Setter.Create(FrameworkElement.MinWidthProperty, 18.0),
            Setter.Create(FrameworkElement.MinHeightProperty, 18.0),
            Setter.Create(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
        ],
        Triggers =
        [
            // A tab is lower than a caption, so its close button is smaller.
            new StateTrigger
            {
                Conditions = [PropertyCondition.When(DockGlyphButton.KindProperty, DockGlyphKind.TabClose)],
                Setters =
                [
                    Setter.Create(FrameworkElement.MinWidthProperty, 16.0),
                    Setter.Create(FrameworkElement.MinHeightProperty, 16.0),
                    Setter.Create(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center),
                ],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Hot,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonHoverBackground.WithAlpha(128))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.FocusVisible,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent.WithAlpha(56))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.FocusVisible | VisualStateFlags.Hot,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent.WithAlpha(88))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Pressed,
                Setters = [Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonPressedBackground)],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.None,
                Exclude = VisualStateFlags.Enabled,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonDisabledBackground.WithAlpha(128)),
                    Setter.Create(Control.ForegroundProperty, (Theme t) => t.Palette.DisabledText),
                ],
            },
        ],
    };

    /// <summary>The highlight over the place a dragged tab or group would land.</summary>
    internal static Style CreateDropIndicatorStyle() => new(typeof(DockDropIndicator))
    {
        BasedOn = Style.ForType<Control>(),
        Setters =
        [
            Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent.WithAlpha(80)),
            Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.Accent),
            Setter.Create(Control.BorderThicknessProperty, 2.0),
            Setter.Create(Control.CornerRadiusProperty, 0.0),
        ],
    };

    /// <summary>One box of the docking guides; the box under the pointer is active.</summary>
    internal static Style CreateGuideButtonStyle() => new(typeof(DockGuideButton))
    {
        BasedOn = Style.ForType<Control>(),
        Setters =
        [
            Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ContainerBackground.WithAlpha(128)),
            Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.Accent.WithAlpha(150)),
            Setter.Create(Control.ForegroundProperty, (Theme t) => t.Palette.Accent.WithAlpha(200)),
            Setter.Create(Control.BorderThicknessProperty, 1.0),
            Setter.Create(Control.CornerRadiusProperty, 4.0),
        ],
        Triggers =
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Active,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent.WithAlpha(64)),
                    Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.Accent),
                    Setter.Create(Control.ForegroundProperty, (Theme t) => t.Palette.Accent),
                    Setter.Create(Control.BorderThicknessProperty, 2.0),
                ],
            },
        ],
    };

    /// <summary>The labelled chip that follows the pointer while a tab or a group is dragged.</summary>
    internal static Style CreateDragPreviewStyle() => new(typeof(DockDragPreview))
    {
        BasedOn = Style.ForType<ContentControl>() ?? Style.ForType<Control>(),
        Setters =
        [
            Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.WindowBackground),
            Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.ControlBorder),
            Setter.Create(Control.ForegroundProperty, (Theme t) => t.Palette.WindowText),
            Setter.Create(Control.CornerRadiusProperty, 6.0),
            Setter.Create(Control.BorderThicknessProperty, 1.0),
            Setter.Create(Control.PaddingProperty, new Thickness(10, 5, 10, 5)),
        ],
    };
}

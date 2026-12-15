using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private static void DefineMenus(StyleSheet sheet)
    {
        sheet.Define<MenuBar>(Look<MenuBar>(
            setters: [.. BarSetters(), TemplateOf<MenuBar>(static (_, ctx) => Chrome(ctx, Host(ctx, MenuBar.PART_ITEMS_HOST)))],
            triggers: [When(VisualStateFlags.FocusVisible, BorderBrush(Accent)), PanelDisabled()]));
        sheet.Define<ToolBar>(Look<ToolBar>(
            setters: [.. BarSetters(), TemplateOf<ToolBar>(static (_, ctx) => Chrome(ctx, Host(ctx, ToolBar.PART_ITEMS_HOST)))],
            triggers: [PanelDisabled()]));
        sheet.Define<ContextMenu>(Look<ContextMenu>(
            setters:
            [
                Background(Panel),
                BorderBrush(Line),
                BorderThickness(1),
                Corners(PANEL_RADIUS),
                Foreground(Ink),
                Padding(new Thickness(4)),
                Setter.Create(ContextMenu.ItemPaddingProperty, ROW_PADDING),
                .. PopupFontSetters(),
                TemplateOf<ContextMenu>(static (_, ctx) => Chrome(ctx, RowHost(ctx, ContextMenu.PART_ITEMS_HOST), bindPadding: false)),
            ]));

        // The plate behind each tool bar group and around its overflow popup; the grip dots take its border colour.
        sheet.Define<ToolBarGroupPlate>(Look<ToolBarGroupPlate>(
            setters: [Background(Panel), BorderBrush(InkMuted), Corners(PANEL_RADIUS - 2)],
            triggers: [WhenDisabled(BorderBrush(DisabledInk))]));

        // The mark that shows where a dragged tool bar group would land.
        sheet.Define<ToolBarDropIndicator>(Look<ToolBarDropIndicator>(
            setters: [Background(Accent), Corners(1)]));

        // Tool bar entries carry framework style names, which win over the Button and ToggleButton rules.
        sheet.Define(ToolBar.ButtonStyleName, static () => Look<Button>(
            setters: [.. ToolBarFaceSetters(), TemplateOf<Button>(BuildFace)],
            triggers: ToolBarFaceTriggers(),
            transitions: ColorTransitions));
        sheet.Define(ToolBar.ToggleButtonStyleName, static () => Look<ToggleButton>(
            setters: [.. ToolBarFaceSetters(), TemplateOf<ToggleButton>(BuildFace)],
            triggers: [.. ToolBarFaceTriggers(), .. MarkedTriggers(VisualStateFlags.Checked)],
            transitions: ColorTransitions));
        sheet.Define(ToolBar.LabelStyleName, static () => Look<Label>(
            setters:
            [
                Background(Color.Transparent),
                // A hairline inset around the text; no line shows, since the style sets no border brush.
                BorderThickness(0.5),
                Foreground(InkMuted),
                Padding(new Thickness(4, 0, 4, 0)),
                Setter.Create(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
                TemplateOf<Label>(BuildLabel),
            ],
            triggers: [WhenDisabled(Foreground(DisabledInk))]));

        sheet.Define<MenuBarRow>(Look<MenuBarRow>(
            setters: [Background(Color.Transparent), Corners(ROW_RADIUS), Foreground(Ink)],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot)),
                When(VisualStateFlags.Active, Background(Accent), Foreground(InkOnAccent)),
                WhenDisabled(Foreground(DisabledInk)),
            ],
            transitions: ColorTransitions));
        // A separator row draws its line in the row's border colour.
        sheet.Define<MenuRow>(Look<MenuRow>(
            setters: [Background(Color.Transparent), BorderBrush(Line), Corners(ROW_RADIUS), Foreground(Ink)],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(Accent), Foreground(InkOnAccent)),
                WhenDisabled(Foreground(DisabledInk)),
                // A disabled row still follows the pointer, so its highlight is the quiet one.
                WhenDisabled(VisualStateFlags.Hot, Background(SurfaceHot), Foreground(DisabledInk)),
            ],
            transitions: ColorTransitions));
    }

    private static SetterBase[] ToolBarFaceSetters() =>
    [
        Background(SurfaceHot.WithAlpha(0)),
        BorderBrush(Accent.WithAlpha(0)),
        BorderThickness(1),
        Corners(ROW_RADIUS),
        Foreground(Ink),
        Padding(new Thickness(10, 3, 10, 3)),
        MinHeight(28),
    ];

    private static StateTrigger[] ToolBarFaceTriggers() =>
    [
        When(VisualStateFlags.Hot, Background(SurfaceHot)),
        When(VisualStateFlags.Pressed, Background(SurfacePressed)),
        When(VisualStateFlags.FocusVisible, BorderBrush(Accent)),
        WhenDisabled(Background(SurfaceHot.WithAlpha(0)), Foreground(DisabledInk)),
    ];

    private static SetterBase[] BarSetters() =>
    [
        Background(Surface),
        BorderBrush(Line),
        BorderThickness(1),
        Corners(PANEL_RADIUS),
        Foreground(Ink),
        Padding(new Thickness(4)),
    ];
}

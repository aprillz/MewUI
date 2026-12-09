using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private static void DefineMenus(StyleSheet sheet)
    {
        sheet.Define<MenuBar>(Style.DeriveFromDefault<MenuBar>(
            setters: [.. BarSetters(), TemplateOf<MenuBar>(static (_, ctx) => Chrome(ctx, Host(ctx, MenuBar.PART_ITEMS_HOST)))],
            triggers: [When(VisualStateFlags.FocusVisible, BorderBrush(Accent)), PanelDisabled()]));
        sheet.Define<ToolBar>(Style.DeriveFromDefault<ToolBar>(
            setters: [.. BarSetters(), TemplateOf<ToolBar>(static (_, ctx) => Chrome(ctx, Host(ctx, ToolBar.PART_ITEMS_HOST)))],
            triggers: [PanelDisabled()]));
        sheet.Define<ContextMenu>(Style.DeriveFromDefault<ContextMenu>(
            setters:
            [
                Background(Panel),
                BorderBrush(Line),
                BorderThickness(1),
                Corners(PANEL_RADIUS),
                Foreground(Ink),
                Padding(new Thickness(4)),
                TemplateOf<ContextMenu>(static (_, ctx) => Chrome(ctx, RowHost(ctx, ContextMenu.PART_ITEMS_HOST), bindPadding: false)),
            ]));

        // The plate behind each tool bar group and around its overflow popup; the grip dots take its border colour.
        sheet.Define<ToolBarGroupPlate>(Style.DeriveFromDefault<ToolBarGroupPlate>(
            setters: [Background(Panel), BorderBrush(InkMuted), Corners(PANEL_RADIUS - 2)],
            triggers: [WhenDisabled(BorderBrush(DisabledInk))]));

        // Tool bar entries carry framework style names, which win over the Button and ToggleButton rules.
        sheet.Define(BuiltInStyles.ToolBarButton, static () => Style.DeriveFromDefault<Button>(
            setters: [.. ToolBarFaceSetters(), TemplateOf<Button>(BuildFace)],
            triggers: ToolBarFaceTriggers(),
            transitions: ColorTransitions));
        sheet.Define(BuiltInStyles.ToolBarToggleButton, static () => Style.DeriveFromDefault<ToggleButton>(
            setters: [.. ToolBarFaceSetters(), TemplateOf<ToggleButton>(BuildFace)],
            triggers: [.. ToolBarFaceTriggers(), .. MarkedTriggers(VisualStateFlags.Checked)],
            transitions: ColorTransitions));
        sheet.Define(BuiltInStyles.ToolBarLabel, static () => Style.DeriveFromDefault<Label>(
            setters:
            [
                Background(Color.Transparent),
                Foreground(InkMuted),
                Padding(new Thickness(4, 0, 4, 0)),
                Setter.Create(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
                TemplateOf<Label>(BuildLabel),
            ],
            triggers: [WhenDisabled(Foreground(DisabledInk))]));

        sheet.Define<MenuBarRow>(Style.DeriveFromDefault<MenuBarRow>(
            setters: [Background(Color.Transparent), Corners(ROW_RADIUS), Foreground(Ink)],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot)),
                When(VisualStateFlags.Active, Background(Accent), Foreground(InkOnAccent)),
                WhenDisabled(Foreground(DisabledInk)),
            ],
            transitions: ColorTransitions));
        // A separator row draws its line in the row's border colour.
        sheet.Define<MenuRow>(Style.DeriveFromDefault<MenuRow>(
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

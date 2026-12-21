using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private const string BARE_TEXT = "look-bare-text";

    private static void DefineText(StyleSheet sheet)
    {
        sheet.Define<TextBox>(Look<TextBox>(
            setters: [.. FieldSetters(PILL_RADIUS), TemplateOf<TextBox>(BuildField)],
            triggers: FieldTriggers(),
            transitions: ColorTransitions));
        sheet.Define<PasswordBox>(Look<PasswordBox>(
            setters: [.. FieldSetters(PILL_RADIUS), TemplateOf<PasswordBox>(BuildField)],
            triggers: FieldTriggers(),
            transitions: ColorTransitions));
        sheet.Define<MultiLineTextBox>(Look<MultiLineTextBox>(
            setters: [.. FieldSetters(PANEL_RADIUS), Padding(new Thickness(12, 8, 12, 8)), TemplateOf<MultiLineTextBox>(BuildField)],
            triggers: FieldTriggers(),
            transitions: ColorTransitions));
        sheet.Define<SyntaxViewer>(Look<SyntaxViewer>(
            setters:
            [
                Background(Panel),
                BorderBrush(Line),
                BorderThickness(1),
                Corners(PANEL_RADIUS),
                Foreground(Ink),
                Padding(new Thickness(12, 8, 12, 8)),
                MinHeight(28),
                Setter.Create(SyntaxViewer.SelectionBackgroundProperty, Accent.WithAlpha(90)),
                TemplateOf<SyntaxViewer>(BuildSyntaxViewer),
            ],
            triggers: [When(VisualStateFlags.Focused, BorderBrush(Accent)), PanelDisabled(Background(DisabledSurface))],
            transitions: ColorTransitions));

        // The edit box inside a NumericUpDown: the text host alone, on the owner's pill.
        sheet.Define(BARE_TEXT, static () => Look<TextBox>(
            setters:
            [
                Background(Color.Transparent),
                BorderThickness(0),
                Foreground(Ink),
                Setter.Create(TextBase.SelectionBackgroundProperty, Accent.WithAlpha(90)),
                TemplateOf<TextBox>(static (_, ctx) => Host(ctx, TextBase.PART_CONTENT_HOST)),
            ]));
    }

    private static SetterBase[] FieldSetters(double radius) =>
    [
        Background(Panel),
        BorderBrush(Line),
        BorderThickness(1),
        Corners(radius),
        Foreground(Ink),
        Padding(new Thickness(16, 4, 16, 4)),
        MinHeight(FIELD_HEIGHT),
        Setter.Create(TextBase.SelectionBackgroundProperty, Accent.WithAlpha(90)),
        PlaceholderInk(InkMuted),
    ];

    private static Setter PlaceholderInk(Color color) => Setter.ForTarget(TextBase.PART_PLACEHOLDER, TextElement.ForegroundProperty, color);

    private static StateTrigger[] FieldTriggers() =>
    [
        When(VisualStateFlags.Hot, BorderBrush(InkMuted)),
        When(VisualStateFlags.Focused, BorderBrush(Accent)),
        When(VisualStateFlags.Invalid, BorderBrush(Danger)),
        WhenDisabled(Background(DisabledSurface), BorderBrush(DisabledSurface), Foreground(DisabledInk), PlaceholderInk(DisabledInk)),
    ];

    /// <summary>The text host on a rounded field, with the placeholder under it in the muted ink.</summary>
    private static Element BuildField<T>(T owner, ControlTemplateContext ctx) where T : TextBase
    {
        var placeholder = new TextBlock { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        ctx.Bind(placeholder, TextBlock.TextProperty, TextBase.PlaceholderProperty);
        // The text area insets its text by the owner's padding itself; the placeholder takes the same inset.
        ctx.Bind(placeholder, FrameworkElement.MarginProperty, Control.PaddingProperty);
        ctx.Register(TextBase.PART_PLACEHOLDER, placeholder);
        ctx.Bind(placeholder, UIElement.IsVisibleProperty, TextBase.IsPlaceholderVisibleProperty);

        return Chrome(ctx, new Grid().Children(placeholder, Host(ctx, TextBase.PART_CONTENT_HOST)), bindPadding: false);
    }

    private static Element BuildSyntaxViewer(SyntaxViewer owner, ControlTemplateContext ctx)
        => Chrome(ctx, Host(ctx, SyntaxViewer.PART_CONTENT_HOST), bindPadding: false);
}

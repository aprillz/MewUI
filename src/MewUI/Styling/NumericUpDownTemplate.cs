using Aprillz.MewUI.Input;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Default visual tree for <see cref="NumericUpDown"/>, applied through its default style
/// (see <see cref="DefaultStyles"/>). Text area on the left, a hairline separator, then a
/// two-way spinner column on the right.
/// </summary>
internal static class NumericUpDownTemplate
{
    private static DelegateControlTemplate<NumericUpDown>? _instance;

    /// <summary>Gets the shared template definition; each control that applies it builds its own tree.</summary>
    public static DelegateControlTemplate<NumericUpDown> Instance
        => _instance ??= new DelegateControlTemplate<NumericUpDown>(Build);

    private static Element Build(NumericUpDown owner, ControlTemplateContext ctx)
    {
        var displayText = new TextBlock().CenterVertical();
        ctx.Register(NumericUpDown.PART_DISPLAY_TEXT, displayText);
        ctx.Bind(displayText, TextBlock.TextProperty, NumericUpDown.DisplayTextProperty);
        // Transparent rather than hidden while editing: the control's width keeps following the formatted value, not the edit text.
        ctx.Bind(displayText, UIElement.OpacityProperty, NumericUpDown.IsEditingProperty, static editing => editing ? 0.0 : 1.0);

        var editBox = new TextBox
        {
            BorderThickness = 0,
            Background = Color.Transparent,
            Padding = Thickness.Zero,
            MinHeight = 0,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
            // Focus enters via SetIsEditing, not Tab; keeps the control a single tab stop while editing.
            IsTabStop = false,
            ImeMode = ImeMode.Disabled,
            // The display text governs the control's width; the edit text must not
            // resize it: clearing it shrank the control, longer input grew it.
            MeasuresOwnTextWidth = false,
        };
        ctx.Register(NumericUpDown.PART_TEXT_BOX, editBox);
        ctx.Bind(editBox, UIElement.IsVisibleProperty, NumericUpDown.IsEditingProperty);

        // Padding is the text area's inset only; the separator and spinner column run the full
        // inner height, matching the pre-template layout.
        var textHost = new Border
        {
            Child = new Grid().Children(displayText, editBox),
        }.Column(0);
        ctx.Bind(textHost, Control.PaddingProperty);

        // The rule and the spinner column run the full inner height, so the rule drops the margin its
        // own style gives it. Its width and the column's come from styles, which follow the theme.
        var separator = new Separator { Margin = Thickness.Zero }.Column(1);
        ctx.Register(NumericUpDown.NAME_SEPARATOR, separator);

        var increase = CreateSpinnerButton(GlyphKind.ChevronUp);
        ctx.Register(NumericUpDown.PART_INCREASE_BUTTON, increase);
        var decrease = CreateSpinnerButton(GlyphKind.ChevronDown);
        ctx.Register(NumericUpDown.PART_DECREASE_BUTTON, decrease);

        var spinner = new UniformGrid { Rows = 2, Columns = 1 }
            .Children(increase, decrease)
            .Column(2);
        ctx.Register(NumericUpDown.NAME_SPINNER, spinner);

        var grid = new Grid()
            .Columns(GridLength.Star, GridLength.Auto, GridLength.Auto)
            .Children(textHost, separator, spinner);

        var chrome = new Border
        {
            Child = grid,
            ClipToBounds = true,
        };
        ctx.BindChrome(chrome);

        return chrome;
    }

    private static RepeatButton CreateSpinnerButton(GlyphKind glyphKind)
        => new()
        {
            // Spinner parts must not join the tab order or steal focus from the control.
            Focusable = false,
            IsTabStop = false,
            BorderThickness = 0,
            CornerRadius = 0,
            Padding = Thickness.Zero,
            MinHeight = 0,
            Content = new GlyphElement { Kind = glyphKind },
        };
}

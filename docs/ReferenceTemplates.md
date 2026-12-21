# Reference Templates

The built-in templates of `DropDownButton`, `SplitButton` and `NumericUpDown` are written in C# inside the framework, and `CheckBox` and `RadioButton` draw themselves. The templates and styles below use only the public API and produce the same pixels as the built-in look, in the normal, hot, pressed, focused and disabled states at 100%, 125% and 150% scaling. Copy the parts you need as the starting point for your own template.

```csharp
window.StyleSheet = ReferenceTemplates.CreateSheet();
```

- Each owner style derives from the framework default with `Style.DeriveFromDefault` and replaces only `Template`, so the colors, padding and state triggers of the default style still apply.
- The faces of the drop-down and split buttons are `Button`s with named styles (`reference-face`, `reference-face-left`, `reference-face-right`) that clear the button chrome and paint only their own state over the owner's chrome. The accent split button is not covered.
- The check and radio marks take their color through `TargetName` setters on the owner style (see [Control templates](ControlTemplate.md#target-name)), so a style can recolor them without replacing the template.
- The check marks lie over the box frame rather than inside it. A `Border` whose border is 0.5 DIP shrinks its child slot by one device pixel in total at 100% scaling, which would move a centered child by one pixel.

```csharp
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;

namespace MyApp;

/// <summary>
/// Templates and styles written against the public API alone that draw what the built-in ones draw: the
/// starting point an application copies when it replaces a control's template.
/// </summary>
public static class ReferenceTemplates
{
    public const string FACE_WHOLE = "reference-face";
    public const string FACE_LEFT = "reference-face-left";
    public const string FACE_RIGHT = "reference-face-right";

    private const string NAME_MARK = "Mark";

    // The width a ComboBox reserves for its arrow.
    private const double GLYPH_AREA_WIDTH = 22;

    private const double BOX_SIZE = 14;
    private const double BOX_SPACING = 6;
    private const double DOT_INSET = 4;

    /// <summary>Creates the sheet an application would set on its window to use every reference template.</summary>
    public static StyleSheet CreateSheet()
    {
        var sheet = new StyleSheet();
        sheet.Define(FACE_WHOLE, static () => CreateFaceStyle(static radius => new CornerRadius(radius)));
        sheet.Define(FACE_LEFT, static () => CreateFaceStyle(static radius => new CornerRadius(radius, 0, 0, radius)));
        sheet.Define(FACE_RIGHT, static () => CreateFaceStyle(static radius => new CornerRadius(0, radius, radius, 0)));

        sheet.Define<DropDownButton>(Style.DeriveFromDefault<DropDownButton>(setters:
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DropDownButton>(BuildDropDownButton)),
        ]));
        sheet.Define<SplitButton>(Style.DeriveFromDefault<SplitButton>(setters:
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<SplitButton>(BuildSplitButton)),
        ]));
        sheet.Define<NumericUpDown>(Style.DeriveFromDefault<NumericUpDown>(setters:
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<NumericUpDown>(BuildNumericUpDown)),
        ]));
        sheet.Define<CheckBox>(Style.DeriveFromDefault<CheckBox>(
            setters:
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<CheckBox>(BuildCheckBox)),
                Setter.ForTarget(NAME_MARK, TextElement.ForegroundProperty, static theme => theme.Palette.Accent),
            ],
            triggers:
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.ForTarget(NAME_MARK, TextElement.ForegroundProperty, static theme => theme.Palette.DisabledAccent)],
                },
            ]));
        sheet.Define<RadioButton>(Style.DeriveFromDefault<RadioButton>(
            setters:
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<RadioButton>(BuildRadioButton)),
                Setter.ForTarget(NAME_MARK, Control.BackgroundProperty, static theme => theme.Palette.Accent),
            ],
            triggers:
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.ForTarget(NAME_MARK, Control.BackgroundProperty, static theme => theme.Palette.DisabledAccent)],
                },
            ]));
        return sheet;
    }

    // A face lies on its owner's chrome: it clears the button fill and border and paints only its own state.
    private static Style CreateFaceStyle(Func<double, CornerRadius> corners)
        => Style.DeriveFromDefault<Button>(
            setters:
            [
                Setter.Create(Control.BackgroundProperty, static theme => theme.Palette.ButtonHoverBackground.WithAlpha(0)),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<Button>((_, ctx) =>
                {
                    var fill = new Border { Child = new ContentPresenter() };
                    ctx.Bind(fill, Control.BackgroundProperty);
                    ctx.Bind(fill, Control.PaddingProperty);
                    ctx.Bind(fill, Border.NonUniformCornerRadiusProperty, Control.CornerRadiusProperty, corners);
                    return fill;
                })),
            ],
            triggers:
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BackgroundProperty, static theme => theme.Palette.ButtonHoverBackground)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(Control.BackgroundProperty, static theme => theme.Palette.ButtonPressedBackground)],
                },
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, static theme => theme.Palette.ButtonDisabledBackground),
                        Setter.Create(TextElement.ForegroundProperty, static theme => theme.Palette.DisabledText),
                    ],
                },
            ],
            transitions: [Transition.Create(Control.BackgroundProperty)]);

    private static Element BuildDropDownButton(DropDownButton owner, ControlTemplateContext ctx)
    {
        var contentHost = new Border { Child = new ContentPresenter().CenterVertical() }.Column(0);
        ctx.Bind(contentHost, Control.PaddingProperty);

        var chevron = new GlyphElement { Kind = GlyphKind.ChevronDown }.Center().Column(1);

        var face = new Button
        {
            StyleName = FACE_WHOLE,
            Focusable = false,
            IsTabStop = false,
            Padding = Thickness.Zero,
            Content = new Grid()
                .Columns(GridLength.Star, GridLength.Pixels(GLYPH_AREA_WIDTH))
                .Children(contentHost, chevron),
        };
        ctx.Register(DropDownButton.PART_DROP_DOWN_BUTTON, face);
        ctx.Bind(face, Control.CornerRadiusProperty);

        var chrome = new Border { Child = face, ClipToBounds = true };
        ctx.BindChrome(chrome);
        return chrome;
    }

    private static Element BuildSplitButton(SplitButton owner, ControlTemplateContext ctx)
    {
        var primary = new Button
        {
            StyleName = FACE_LEFT,
            Focusable = false,
            IsTabStop = false,
            Content = new ContentPresenter().CenterVertical(),
        }.Column(0);
        ctx.Register(SplitButton.PART_PRIMARY_BUTTON, primary);
        ctx.Bind(primary, UIElement.IsEnabledProperty, SplitButton.IsPrimaryEnabledProperty);
        ctx.Bind(primary, Control.PaddingProperty);
        ctx.Bind(primary, Control.CornerRadiusProperty);

        var separator = new Separator
        {
            Margin = new Thickness(0, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
        }.Column(0);
        ctx.Register(SplitButton.NAME_SEPARATOR, separator);

        var dropDown = new Button
        {
            StyleName = FACE_RIGHT,
            Focusable = false,
            IsTabStop = false,
            Padding = Thickness.Zero,
            Content = new GlyphElement { Kind = GlyphKind.ChevronDown }.Center(),
        }.Column(1);
        ctx.Register(SplitButton.PART_DROP_DOWN_BUTTON, dropDown);
        ctx.Bind(dropDown, Control.CornerRadiusProperty);

        var chrome = new Border
        {
            Child = new Grid()
                .Columns(GridLength.Star, GridLength.Pixels(GLYPH_AREA_WIDTH))
                .Children(primary, separator, dropDown),
            ClipToBounds = true,
        };
        ctx.BindChrome(chrome);
        return chrome;
    }

    private static Element BuildNumericUpDown(NumericUpDown owner, ControlTemplateContext ctx)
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
            IsTabStop = false,
            ImeMode = ImeMode.Disabled,
        };
        ctx.Register(NumericUpDown.PART_TEXT_BOX, editBox);
        ctx.Bind(editBox, UIElement.IsVisibleProperty, NumericUpDown.IsEditingProperty);

        var textHost = new Border { Child = new Grid().Children(displayText, editBox) }.Column(0);
        ctx.Bind(textHost, Control.PaddingProperty);

        var separator = new Separator { Margin = Thickness.Zero }.Column(1);
        ctx.Register(NumericUpDown.NAME_SEPARATOR, separator);

        var increase = CreateSpinnerButton(GlyphKind.ChevronUp);
        ctx.Register(NumericUpDown.PART_INCREASE_BUTTON, increase);
        var decrease = CreateSpinnerButton(GlyphKind.ChevronDown);
        ctx.Register(NumericUpDown.PART_DECREASE_BUTTON, decrease);

        var spinner = new UniformGrid { Rows = 2, Columns = 1 }.Children(increase, decrease).Column(2);
        ctx.Register(NumericUpDown.NAME_SPINNER, spinner);

        var chrome = new Border
        {
            Child = new Grid()
                .Columns(GridLength.Star, GridLength.Auto, GridLength.Auto)
                .Children(textHost, separator, spinner),
            ClipToBounds = true,
        };
        ctx.BindChrome(chrome);
        return chrome;
    }

    private static RepeatButton CreateSpinnerButton(GlyphKind glyphKind)
        => new()
        {
            Focusable = false,
            IsTabStop = false,
            BorderThickness = 0,
            CornerRadius = 0,
            Padding = Thickness.Zero,
            MinHeight = 0,
            Content = new GlyphElement { Kind = glyphKind },
        };

    private static Element BuildCheckBox(CheckBox owner, ControlTemplateContext ctx)
    {
        var mark = CreateMark(GlyphKind.CheckMark);
        ctx.Bind(mark, UIElement.IsVisibleProperty, CheckBox.IsCheckedProperty, static value => value == true);
        var indeterminate = CreateMark(GlyphKind.IndeterminateMark);
        ctx.Bind(indeterminate, UIElement.IsVisibleProperty, CheckBox.IsCheckedProperty, static value => value == null);

        // Both marks take one name's colour through the panel that holds them: the colour is inherited.
        var marks = new Grid().Children(mark, indeterminate);
        ctx.Register(NAME_MARK, marks);

        var frame = new Border();
        ctx.Bind(frame, Control.BackgroundProperty);
        ctx.Bind(frame, Control.BorderBrushProperty);
        ctx.Bind(frame, Control.BorderThicknessProperty);
        ctx.Bind(frame, Control.CornerRadiusProperty, Control.CornerRadiusProperty, static radius => Math.Max(0, radius * 0.5));

        // The marks lie over the frame rather than inside it, so its border does not move their centre.
        var box = new Grid
        {
            Width = BOX_SIZE,
            Height = BOX_SIZE,
            VerticalAlignment = VerticalAlignment.Center,
        }.Children(frame, marks).Column(0);

        var content = new ContentPresenter { Margin = new Thickness(BOX_SPACING, 0, 0, 0) }.Column(1);

        var root = new Border
        {
            Child = new Grid().Columns(GridLength.Auto, GridLength.Star).Children(box, content),
        };
        ctx.Bind(root, Control.PaddingProperty);
        return root;
    }

    private static GlyphElement CreateMark(GlyphKind kind)
        => new GlyphElement { Kind = kind, GlyphSize = (BOX_SIZE - 6) / 2, StrokeThickness = 2 }.Center();

    private static Element BuildRadioButton(RadioButton owner, ControlTemplateContext ctx)
    {
        var dot = new Border
        {
            Width = BOX_SIZE - (DOT_INSET * 2),
            Height = BOX_SIZE - (DOT_INSET * 2),
            CornerRadius = (BOX_SIZE / 2) - DOT_INSET,
        }.Center();
        ctx.Register(NAME_MARK, dot);
        ctx.Bind(dot, UIElement.IsVisibleProperty, ToggleBase.IsCheckedProperty);

        // A border with a radius of half its size is a circle.
        var indicator = new Border
        {
            Width = BOX_SIZE,
            Height = BOX_SIZE,
            CornerRadius = BOX_SIZE / 2,
            VerticalAlignment = VerticalAlignment.Center,
            Child = dot,
        }.Column(0);
        ctx.Bind(indicator, Control.BackgroundProperty);
        ctx.Bind(indicator, Control.BorderBrushProperty);
        ctx.Bind(indicator, Control.BorderThicknessProperty);
        var content = new ContentPresenter { Margin = new Thickness(BOX_SPACING, 0, 0, 0) }.Column(1);

        var root = new Border
        {
            Child = new Grid().Columns(GridLength.Auto, GridLength.Star).Children(indicator, content),
        };
        ctx.Bind(root, Control.PaddingProperty);
        return root;
    }
}
```

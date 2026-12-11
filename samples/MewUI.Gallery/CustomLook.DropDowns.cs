using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private static void DefineDropDowns(StyleSheet sheet)
    {
        sheet.Define<ComboBox>(Look<ComboBox>(
            setters: [.. DropDownSetters(), Setter.Create(ComboBox.ZebraStripingProperty, false), TemplateOf<ComboBox>(BuildComboBox)],
            triggers: DropDownTriggers(),
            transitions: ColorTransitions));
        sheet.Define<DatePicker>(Look<DatePicker>(
            setters: [.. DropDownSetters(), TemplateOf<DatePicker>(BuildDatePicker)],
            triggers: DropDownTriggers(),
            transitions: ColorTransitions));
        sheet.Define<ColorPicker>(Look<ColorPicker>(
            setters: [.. DropDownSetters(), TemplateOf<ColorPicker>(BuildColorPicker)],
            triggers: DropDownTriggers(),
            transitions: ColorTransitions));

        // The editor lies on the panel of the popup that shows it, so it draws no frame of its own.
        sheet.Define<ColorEditor>(Look<ColorEditor>(
            setters:
            [
                Background(Color.Transparent),
                BorderThickness(0),
                Foreground(Ink),
                Padding(new Thickness(8)),
                TemplateOf<ColorEditor>(BuildColorEditor),
            ],
            triggers:
            [
                WhenDisabled(Foreground(DisabledInk)),
                // The editor shows one section alone for a kind that names it.
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(ColorEditor.KindProperty, ColorPickerKind.Panel)],
                    Setters = [Setter.ForTarget(ColorEditor.NAME_WHEEL_SECTION, UIElement.IsVisibleProperty, false)],
                },
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(ColorEditor.KindProperty, ColorPickerKind.Wheel)],
                    Setters = [Setter.ForTarget(ColorEditor.NAME_INPUT_SECTION, UIElement.IsVisibleProperty, false)],
                },
            ]));
    }

    // The editor names its fields with one character each, so every label is a badge of one width.
    private const double CHANNEL_LABEL_WIDTH = 28;

    private static Element BuildColorEditor(ColorEditor owner, ControlTemplateContext ctx)
    {
        var alphaSlider = new ColorAlphaSlider { Orientation = Orientation.Vertical }.DockRight();
        ctx.Register(ColorEditor.PART_ALPHA_SLIDER, alphaSlider);
        ctx.Bind(alphaSlider, UIElement.IsVisibleProperty, ColorEditor.ShowAlphaProperty);

        var wheel = new ColorWheel();
        ctx.Register(ColorEditor.PART_WHEEL, wheel);

        var wheelSection = new DockPanel { Spacing = 8 }.Children(alphaSlider, wheel);
        ctx.Register(ColorEditor.NAME_WHEEL_SECTION, wheelSection);

        var inputs = new Grid()
            .Columns("Auto,*,Auto,*,Auto,*")
            .Rows("Auto,Auto,Auto")
            .Spacing(6)
            .ShareStarSize();
        ctx.Register(ColorEditor.NAME_INPUT_SECTION, inputs);

        AddColorChannel(ctx, inputs, "R", ColorEditor.PART_RED_INPUT, 0, 0);
        AddColorChannel(ctx, inputs, "G", ColorEditor.PART_GREEN_INPUT, 0, 2);
        AddColorChannel(ctx, inputs, "B", ColorEditor.PART_BLUE_INPUT, 0, 4);
        AddColorChannel(ctx, inputs, "H", ColorEditor.PART_HUE_INPUT, 1, 0);
        AddColorChannel(ctx, inputs, "S", ColorEditor.PART_SATURATION_INPUT, 1, 2);
        AddColorChannel(ctx, inputs, "V", ColorEditor.PART_VALUE_INPUT, 1, 4);

        var hexBox = new TextBox { ImeMode = ImeMode.Disabled }.GridPosition(2, 1, 1, 3);
        ctx.Register(ColorEditor.PART_HEX_TEXT_BOX, hexBox);
        inputs.AddRange(ChannelLabel("#").GridPosition(2, 0), hexBox);

        var alphaInput = AddColorChannel(ctx, inputs, "A", ColorEditor.PART_ALPHA_INPUT, 2, 4);
        ctx.Bind(alphaInput, UIElement.IsEnabledProperty, ColorEditor.ShowAlphaProperty);

        var content = new StackPanel { Spacing = 8 }.Children(wheelSection, inputs);
        // The look's ScrollViewer rule draws a panel, which the editor's own chrome already is.
        return Chrome(ctx, new ScrollViewer
        {
            Background = Color.Transparent,
            BorderThickness = 0,
            Padding = Thickness.Zero,
            VerticalScroll = ScrollMode.Auto,
            HorizontalScroll = ScrollMode.Disabled,
            Content = content,
        });
    }

    private static NumericUpDown AddColorChannel(ControlTemplateContext ctx, Grid grid, string label, string part, int row, int column)
    {
        var input = new NumericUpDown { Format = "0" }.GridPosition(row, column + 1);
        ctx.Register(part, input);
        grid.AddRange(ChannelLabel(label).GridPosition(row, column), input);
        return input;
    }

    private static Label ChannelLabel(string text) => new Label
    {
        Text = text,
        TextAlignment = TextAlignment.Center,
        Width = CHANNEL_LABEL_WIDTH,
        Padding = new Thickness(0, 3, 0, 3),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static SetterBase[] DropDownSetters() =>
    [
        .. FaceSetters(),
        Padding(new Thickness(16, 0, 8, 0)),
        BadgeFill(Accent),
    ];

    private static StateTrigger[] DropDownTriggers() =>
    [
        When(VisualStateFlags.Hot, Background(SurfaceHot)),
        When(VisualStateFlags.FocusVisible, BorderBrush(Accent)),
        When(VisualStateFlags.Active, BorderBrush(Accent)),
        When(VisualStateFlags.Invalid, BorderBrush(Danger)),
        WhenDisabled(Background(DisabledSurface), BorderBrush(DisabledSurface), Foreground(DisabledInk), BadgeFill(DisabledInk)),
    ];

    private static Element BuildComboBox(ComboBox owner, ControlTemplateContext ctx)
    {
        // The selection only shows; clicks reach the ComboBox so they open the drop-down.
        var content = new ContentPresenter { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        ctx.Register(ComboBox.PART_CONTENT, content);
        return BuildDropDown(ctx, content);
    }

    private static Element BuildDatePicker(DatePicker owner, ControlTemplateContext ctx)
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        ctx.Bind(text, TextBlock.TextProperty, DatePicker.DisplayTextProperty);
        return BuildDropDown(ctx, text);
    }

    private static Element BuildColorPicker(ColorPicker owner, ControlTemplateContext ctx)
    {
        var swatch = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = 9,
            BorderThickness = 1,
            BorderBrush = Ink,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ctx.Bind(swatch, Control.BackgroundProperty, ColorPicker.SelectedColorProperty);

        var text = new TextBlock { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        ctx.Bind(text, TextBlock.TextProperty, ColorPicker.SelectedColorProperty,
            static color => $"#{color.R:X2}{color.G:X2}{color.B:X2}");

        // The editor's own look comes from the ColorEditor rule; the picker only places it and passes its values.
        var editor = new ColorEditor();
        ctx.Register(ColorPicker.PART_EDITOR, editor);
        ctx.Bind(editor, ColorEditor.ColorProperty, ColorPicker.SelectedColorProperty);
        ctx.Bind(editor, ColorEditor.KindProperty, ColorPicker.KindProperty);
        ctx.Bind(editor, ColorEditor.ShowAlphaProperty, ColorPicker.ShowAlphaProperty);

        return BuildDropDown(ctx, new StackPanel().Horizontal().Children(swatch, text), editor);
    }

    /// <summary>A pill header with the shown value and a chevron, and a rounded panel under it for the popup.</summary>
    private static Element BuildDropDown(ControlTemplateContext ctx, FrameworkElement value, UIElement? popupContent = null)
    {
        var popupHost = new Border
        {
            Child = popupContent,
            Background = Panel,
            BorderBrush = Line,
            BorderThickness = 1,
            CornerRadius = PANEL_RADIUS,
            Padding = new Thickness(4),
        };
        Paint(popupHost, Ink);
        ctx.Register(PopupOwnerBase.PART_POPUP_HOST, popupHost);
        var popup = new Popup { Placement = PopupAnchorSide.Below, VerticalOffset = 4, Content = popupHost };
        ctx.Register(PopupOwnerBase.PART_POPUP, popup);

        var chevron = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = 11,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Child = Chevron(GlyphKind.ChevronDown),
        }.DockRight();
        Paint(chevron, InkOnAccent);
        ctx.Register(NAME_BADGE, chevron);

        return Chrome(ctx, new DockPanel().Children(chevron, new Grid().Children(value, popup)));
    }
}

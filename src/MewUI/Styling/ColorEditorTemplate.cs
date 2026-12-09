using Aprillz.MewUI.Input;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Default visual tree for <see cref="ColorEditor"/>, applied through its default style: the wheel with the
/// alpha slider beside it, then the channel inputs and the hex field in a grid, all in a vertical scroll area.
/// </summary>
internal static class ColorEditorTemplate
{
    // The width a channel input takes under the default look; a wider input widens every input column.
    private const double CHANNEL_MIN_WIDTH = 60;
    private const double INPUT_SPACING = 6;
    private const double SECTION_SPACING = 8;

    private static DelegateControlTemplate<ColorEditor>? _instance;

    /// <summary>Gets the shared template definition; each editor that applies it builds its own tree.</summary>
    public static DelegateControlTemplate<ColorEditor> Instance
        => _instance ??= new DelegateControlTemplate<ColorEditor>(Build);

    private static Element Build(ColorEditor owner, ControlTemplateContext ctx)
    {
        var alphaSlider = new ColorAlphaSlider { Orientation = Orientation.Vertical };
        DockPanel.SetDock(alphaSlider, Dock.Right);
        ctx.Register(ColorEditor.PART_ALPHA_SLIDER, alphaSlider);
        ctx.Bind(alphaSlider, UIElement.IsVisibleProperty, ColorEditor.ShowAlphaProperty);

        var wheel = new ColorWheel();
        ctx.Register(ColorEditor.PART_WHEEL, wheel);

        var wheelSection = new DockPanel { Spacing = SECTION_SPACING }.Children(alphaSlider, wheel);
        ctx.Register(ColorEditor.NAME_WHEEL_SECTION, wheelSection);

        var inputSection = BuildInputs(ctx);
        ctx.Register(ColorEditor.NAME_INPUT_SECTION, inputSection);

        var scrollViewer = new ScrollViewer
        {
            BorderThickness = 0,
            Background = default,
            VerticalScroll = ScrollMode.Auto,
            HorizontalScroll = ScrollMode.Disabled,
            Content = new StackPanel { Spacing = SECTION_SPACING }.Children(wheelSection, inputSection),
        };

        var chrome = new Border { Child = scrollViewer };
        ctx.BindChrome(chrome);
        ctx.Bind(chrome, Control.PaddingProperty);
        return chrome;
    }

    private static Grid BuildInputs(ControlTemplateContext ctx)
    {
        var grid = new Grid()
            .Columns("Auto,*,Auto,*,Auto,*")
            .Rows("Auto,Auto,Auto")
            .Spacing(INPUT_SPACING)
            .ShareStarSize();

        for (int column = 1; column < grid.ColumnDefinitions.Count; column += 2)
        {
            grid.ColumnDefinitions[column].MinWidth = CHANNEL_MIN_WIDTH;
        }

        AddChannel(ctx, grid, "R", ColorEditor.PART_RED_INPUT, row: 0, column: 0);
        AddChannel(ctx, grid, "G", ColorEditor.PART_GREEN_INPUT, row: 0, column: 2);
        AddChannel(ctx, grid, "B", ColorEditor.PART_BLUE_INPUT, row: 0, column: 4);
        AddChannel(ctx, grid, "H", ColorEditor.PART_HUE_INPUT, row: 1, column: 0);
        AddChannel(ctx, grid, "S", ColorEditor.PART_SATURATION_INPUT, row: 1, column: 2);
        AddChannel(ctx, grid, "V", ColorEditor.PART_VALUE_INPUT, row: 1, column: 4);

        var hexBox = new TextBox { ImeMode = ImeMode.Disabled }.GridPosition(2, 1, 1, 3);
        ctx.Register(ColorEditor.PART_HEX_TEXT_BOX, hexBox);
        var hexLabel = CreateLabel(string.Empty).GridPosition(2, 0);
        hexLabel.SetBinding(Label.TextProperty, MewUIStrings.ColorPickerHex);
        grid.AddRange(hexLabel, hexBox);

        var alpha = AddChannel(ctx, grid, "A", ColorEditor.PART_ALPHA_INPUT, row: 2, column: 4);
        ctx.Bind(alpha, UIElement.IsEnabledProperty, ColorEditor.ShowAlphaProperty);

        return grid;
    }

    private static NumericUpDown AddChannel(ControlTemplateContext ctx, Grid grid, string label, string part, int row, int column)
    {
        var input = new NumericUpDown { Format = "0" }.GridPosition(row, column + 1);
        ctx.Register(part, input);
        grid.AddRange(CreateLabel(label).GridPosition(row, column), input);
        return input;
    }

    private static Label CreateLabel(string text) => new()
    {
        Text = text,
        TextAlignment = TextAlignment.Right,
        VerticalTextAlignment = TextAlignment.Center,
        Padding = new Thickness(0, 0, 4, 0),
    };
}

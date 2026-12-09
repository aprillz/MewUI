namespace Aprillz.MewUI.Controls;

/// <summary>
/// Default visual trees for the <see cref="DropDownBase"/> controls, applied through their default
/// styles (see <see cref="DefaultStyles"/>). A header panel lays out the owner's chrome, the selection,
/// the placeholder and the open-state arrow, and holds the popup.
/// </summary>
internal static class DropDownTemplates
{
    private static DelegateControlTemplate<ComboBox>? _comboBox;
    private static DelegateControlTemplate<DatePicker>? _datePicker;
    private static DelegateControlTemplate<ColorPicker>? _colorPicker;

    public static DelegateControlTemplate<ComboBox> ComboBox
        => _comboBox ??= new DelegateControlTemplate<ComboBox>(BuildComboBox);

    public static DelegateControlTemplate<DatePicker> DatePicker
        => _datePicker ??= new DelegateControlTemplate<DatePicker>(BuildDatePicker);

    public static DelegateControlTemplate<ColorPicker> ColorPicker
        => _colorPicker ??= new DelegateControlTemplate<ColorPicker>(BuildColorPicker);

    private static Element BuildComboBox(ComboBox owner, ControlTemplateContext ctx)
    {
        // The presenter only shows the selection; clicks reach the ComboBox so they open the drop-down.
        var presenter = new ContentPresenter { IsHitTestVisible = false };
        ctx.Register(Controls.ComboBox.PART_CONTENT, presenter);

        return Build(owner, ctx, presenter, CreatePlaceholder(ctx, Controls.ComboBox.PlaceholderProperty));
    }

    private static Element BuildDatePicker(DatePicker owner, ControlTemplateContext ctx)
    {
        var text = new TextBlock();
        ctx.Bind(text, TextBlock.TextProperty, Controls.DatePicker.DisplayTextProperty);

        return Build(owner, ctx, text, CreatePlaceholder(ctx, Controls.DatePicker.PlaceholderProperty));
    }

    private static readonly string _colorPickerPopupStyleName = RegisterColorPickerPopupStyle("colorpicker-popup");

    private static string RegisterColorPickerPopupStyle(string name)
    {
        FrameworkNamedStyles.Register(name, static () => Style.DeriveFromRegisteredDefault(typeof(ColorEditor),
            setters:
            [
                Setter.Create(Control.BackgroundProperty, theme => theme.Palette.ControlBackground),
                Setter.Create(Control.BorderBrushProperty, theme => ThemeColors.AccentTintedBorder(theme)),
            ],
            triggers: [DefaultStyles.CreateMaterialTintTrigger(theme => theme.Palette.ControlBackground)]));
        return name;
    }

    private static Element BuildColorPicker(ColorPicker owner, ControlTemplateContext ctx)
    {
        var swatch = new ColorSwatch();
        ctx.Bind(swatch, ColorSwatch.ColorProperty, Controls.ColorPicker.SelectedColorProperty);
        ctx.Bind(swatch, ColorSwatch.ShowAlphaProperty, Controls.ColorPicker.ShowAlphaProperty);

        // The editor is the popup's surface, so it takes the look of the other popups rather than its own.
        var editor = new ColorEditor { StyleName = _colorPickerPopupStyleName };
        ctx.Register(Controls.ColorPicker.PART_EDITOR, editor);
        ctx.Bind(editor, ColorEditor.ColorProperty, Controls.ColorPicker.SelectedColorProperty);
        ctx.Bind(editor, ColorEditor.KindProperty, Controls.ColorPicker.KindProperty);
        ctx.Bind(editor, ColorEditor.ShowAlphaProperty, Controls.ColorPicker.ShowAlphaProperty);

        return Build(owner, ctx, swatch, placeholder: null, popupContent: editor);
    }

    private static TextBlock CreatePlaceholder(ControlTemplateContext ctx, MewProperty<string> placeholderProperty)
    {
        var placeholder = new TextBlock { IsHitTestVisible = false };
        ctx.Register(DropDownBase.NAME_PLACEHOLDER, placeholder);
        ctx.Bind(placeholder, TextBlock.TextProperty, placeholderProperty);
        ctx.Bind(placeholder, UIElement.IsVisibleProperty, DropDownBase.IsPlaceholderVisibleProperty);
        return placeholder;
    }

    private static Element Build(
        DropDownBase owner, ControlTemplateContext ctx, UIElement content, UIElement? placeholder, UIElement? popupContent = null)
    {
        var chevron = new GlyphElement();
        ctx.Register(DropDownBase.NAME_CHEVRON, chevron);

        var popupHost = new Border { Child = popupContent };
        ctx.Register(PopupOwnerBase.PART_POPUP_HOST, popupHost);
        var popup = new Popup { Content = popupHost };
        ctx.Register(PopupOwnerBase.PART_POPUP, popup);

        var chrome = new Border();
        ctx.BindChrome(chrome);

        var header = new DropDownHeaderPanel(owner, chrome, content, placeholder, chevron, popup);
        ctx.Bind(header, DropDownHeaderPanel.ContentPaddingProperty, Control.PaddingProperty);
        owner.SetHeaderPanel(header);
        return header;
    }
}

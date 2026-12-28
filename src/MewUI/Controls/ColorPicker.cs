namespace Aprillz.MewUI.Controls;

/// <summary>
/// Selects which sections appear inside the <see cref="ColorPicker"/> popup.
/// </summary>
public enum ColorPickerKind
{
    /// <summary>Only the color wheel (hue ring + SV triangle).</summary>
    Wheel,

    /// <summary>Only the numeric input panel (Hex / RGB / HSV).</summary>
    Panel,

    /// <summary>Both the color wheel and the numeric input panel.</summary>
    Both,
}

/// <summary>
/// A drop-down control that allows selecting a color via an HSV picker popup.
/// </summary>
/// <remarks>
/// The template places the <see cref="ColorEditor"/> the drop-down shows and passes it
/// <see cref="SelectedColor"/>, <see cref="Kind"/> and <see cref="ShowAlpha"/>; the picker takes the colors
/// the user edits there.
/// </remarks>
[TemplatePart(PART_EDITOR, typeof(ColorEditor), IsRequired = true)]
public sealed class ColorPicker : DropDownBase
{
    /// <summary>The editor the drop-down shows, as the child of <see cref="PopupOwnerBase.PART_POPUP_HOST"/> or else as the popup's content.</summary>
    public const string PART_EDITOR = "PART_Editor";

    static ColorPicker() { }

    internal static readonly string PopupStyleName =
        FrameworkNamedStyles.RegisterName("colorpicker-popup", static () => Style.DeriveFromRegisteredDefault(
            typeof(ColorEditor),
            setters:
            [
                Setter.Create(Control.BackgroundProperty, theme => theme.Palette.ControlBackground),
                Setter.Create(Control.BorderBrushProperty, theme => ThemeColors.AccentTintedBorder(theme)),
            ],
            triggers: [DefaultStyles.CreateMaterialTintTrigger(theme => theme.Palette.ControlBackground)]));

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ColorPicker>(DefaultStyles.CreateColorPickerStyle);

    private ColorEditor? _editor;

    public static readonly MewProperty<Color> SelectedColorProperty =
        MewProperty<Color>.Register<ColorPicker>(nameof(SelectedColor), Color.FromRgb(255, 0, 0),
            MewPropertyOptions.AffectsRender | MewPropertyOptions.BindsTwoWayByDefault,
            static (self, old, @new) => self.OnSelectedColorChanged(old, @new));

    public static readonly MewProperty<ColorPickerKind> KindProperty =
        MewProperty<ColorPickerKind>.Register<ColorPicker>(nameof(Kind), ColorPickerKind.Both);

    public static readonly MewProperty<bool> ShowAlphaProperty =
        MewProperty<bool>.Register<ColorPicker>(nameof(ShowAlpha), false, MewPropertyOptions.AffectsRender);

    /// <summary>Gets or sets the selected color.</summary>
    public Color SelectedColor
    {
        get => GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    /// <summary>Gets or sets which sections are visible inside the popup.</summary>
    public ColorPickerKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the popup offers alpha editing and the header swatch previews
    /// transparency.
    /// </summary>
    public bool ShowAlpha
    {
        get => GetValue(ShowAlphaProperty);
        set => SetValue(ShowAlphaProperty, value);
    }

    /// <summary>Raised when the selected color changes.</summary>
    public event Action<Color>? SelectedColorChanged;

    private void OnSelectedColorChanged(Color oldValue, Color newValue)
        => SelectedColorChanged?.Invoke(newValue);

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _editor = GetRequiredTemplateChild<ColorEditor>(PART_EDITOR);
        _editor.ColorChanged += OnEditorColorChanged;
    }

    protected override void OnTemplateDetached()
    {
        if (_editor != null)
        {
            _editor.ColorChanged -= OnEditorColorChanged;
            _editor = null;
        }

        base.OnTemplateDetached();
    }

    private protected override UIElement? GetTemplatePopupContent() => GetRequiredTemplateChild<ColorEditor>(PART_EDITOR);

    protected override UIElement CreatePopupContent()
    {
        // An applied template already gave its editor; without one, the missing part is reported.
        return GetRequiredTemplateChild<ColorEditor>(PART_EDITOR);
    }

    private void OnEditorColorChanged(Color color)
    {
        // The editor also reports the color the template binding gave it.
        if (color == SelectedColor)
        {
            return;
        }

        CommitTargetValue(SelectedColorProperty, color);
    }

    internal override double MeasureHeaderContentWidth() => 60;

    protected override bool PopupSizesToContent => true;

    protected override Rect CalculatePopupBounds(Window window, UIElement popup)
    {
        var bounds = GetBoundsInRoot();
        var region = window.GetPopupPlacementRegion(bounds, this);

        // Measure with unconstrained width so the popup reports its natural width
        // (otherwise inner panels with Stretch/Grid columns expand to the region width).
        var measured = MeasurePopupInHost(popup, new Size(double.PositiveInfinity, region.Height));
        double popupW = Math.Min(measured.Width, region.Width);
        double popupH = measured.Height;

        double x = PopupPlacement.ClampHorizontal(bounds.X, popupW, region, floorToLeftEdge: false);

        double belowY = GetAnchorInRoot(ResolveHeaderHeight()).Bottom;
        var (y, height) = PopupPlacement.ResolveVerticalPreferBelowIfFits(bounds.Y, belowY, region, popupH);

        return new Rect(x, y, popupW, height);
    }
}

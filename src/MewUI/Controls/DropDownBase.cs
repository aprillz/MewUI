namespace Aprillz.MewUI.Controls;

/// <summary>
/// Base class for controls that show a header with a right-side drop-down arrow and open a popup
/// (e.g. ComboBox, DatePicker, ColorPicker). The popup lifecycle (open state, placement, focus,
/// dismissal) comes from <see cref="PopupOwnerBase"/>; the default template builds the header.
/// </summary>
public abstract partial class DropDownBase : PopupOwnerBase
{
    static DropDownBase() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DropDownBase>(DefaultStyles.CreateDropDownBaseStyle);

    /// <summary>The style name of the open-state arrow in the default templates.</summary>
    public const string NAME_CHEVRON = "Chevron";

    // The style name of the placeholder text in the default templates.
    internal const string NAME_PLACEHOLDER = "Placeholder";

    // The width the default header reserves for the arrow.
    internal const double ARROW_AREA_WIDTH = 22;

    private static readonly MewPropertyKey<bool> IsPlaceholderVisiblePropertyKey =
        MewProperty<bool>.RegisterReadOnly<DropDownBase>(nameof(IsPlaceholderVisible), false);

    /// <summary>Identifies the <see cref="IsPlaceholderVisible"/> property.</summary>
    public static readonly MewProperty<bool> IsPlaceholderVisibleProperty = IsPlaceholderVisiblePropertyKey.Property;

    private UIElement? _headerPanel;

    /// <summary>Gets whether nothing is selected and there is a placeholder to show in its place; always false for a control without a placeholder.</summary>
    public bool IsPlaceholderVisible => GetValue(IsPlaceholderVisibleProperty);

    /// <summary>Records the header row of the applied template, which measures from this control's state.</summary>
    internal void SetHeaderPanel(UIElement? panel) => _headerPanel = panel;

    /// <summary>Measures the header again after a change its width or height depends on.</summary>
    private protected void InvalidateHeaderMeasure()
    {
        _headerPanel?.InvalidateMeasure();
        InvalidateMeasure();
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);
        if (property == WidthProperty)
        {
            // Switching to automatic width can leave the header's available size unchanged.
            _headerPanel?.InvalidateMeasure();
        }
    }

    protected override void OnTemplateDetached()
    {
        _headerPanel = null;
        base.OnTemplateDetached();
    }

    /// <summary>
    /// The header height, used both for header layout and as the popup anchor height.
    /// </summary>
    protected internal double ResolveHeaderHeight()
    {
        if (!double.IsNaN(Height) && Height > 0)
        {
            return Height;
        }

        var min = MinHeight > 0 ? MinHeight : 0;
        return Math.Max(Math.Max(24, FontSize + Padding.VerticalThickness + 8), min);
    }

    protected override double ResolveAnchorHeight() => ResolveHeaderHeight();

    /// <summary>The header height inside the border, which the default header lays its row out in.</summary>
    internal double ResolveHeaderBandHeight() => Math.Max(0, ResolveHeaderHeight() - GetBorderVisualInset() * 2);

    /// <summary>The header row inside the pixel-snapped border, in the coordinates this control is arranged in.</summary>
    internal Rect GetHeaderBandRect()
    {
        var snapped = GetSnappedBorderBounds(Bounds);
        return new Rect(snapped.X, snapped.Y, snapped.Width, ResolveHeaderHeight()).Deflate(new Thickness(GetBorderVisualInset()));
    }

    /// <summary>The width the selection display asks for, independent of the current selection so selecting never resizes the control.</summary>
    internal virtual double MeasureHeaderContentWidth() => 0;

    /// <summary>Recomputes <see cref="IsPlaceholderVisibleProperty"/> from <paramref name="hasSelection"/> and <paramref name="placeholder"/>.</summary>
    private protected void UpdatePlaceholderVisibility(bool hasSelection, string? placeholder)
        => SetValue(IsPlaceholderVisiblePropertyKey, !hasSelection && !string.IsNullOrEmpty(placeholder));
}

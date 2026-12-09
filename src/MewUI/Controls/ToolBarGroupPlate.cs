using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The plate a <see cref="ToolBar"/> draws behind each group and around its overflow popup; a style that targets
/// this type sets their background, corners and border, and the grip dots take its <see cref="Control.BorderBrush"/>.
/// </summary>
public sealed class ToolBarGroupPlate : ContentControl
{
    static ToolBarGroupPlate() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ToolBarGroupPlate>(DefaultStyles.CreateToolBarGroupPlateStyle);

    private static readonly MewPropertyKey<bool> IsOverflowOpenPropertyKey =
        MewProperty<bool>.RegisterReadOnly<ToolBarGroupPlate>(nameof(IsOverflowOpen), false);

    /// <summary>Whether the popup offering what the band cut from this plate's group is on screen.</summary>
    public static readonly MewProperty<bool> IsOverflowOpenProperty = IsOverflowOpenPropertyKey.Property;

    private static readonly MewPropertyKey<bool> IsOverflowFramePropertyKey =
        MewProperty<bool>.RegisterReadOnly<ToolBarGroupPlate>(nameof(IsOverflowFrame), false);

    /// <summary>Whether this plate is the frame of an overflow popup rather than the plate behind a group.</summary>
    public static readonly MewProperty<bool> IsOverflowFrameProperty = IsOverflowFramePropertyKey.Property;

    // The grip drawn on this plate, repainted when the plate's border colour changes.
    private ToolBar.ToolBarGripElement? _grip;

    // A press that misses an entry belongs to the group under it: that is what starts a reorder drag.
    internal ToolBarGroupPlate() => IsHitTestVisible = false;

    /// <inheritdoc cref="IsOverflowOpenProperty"/>
    public bool IsOverflowOpen
    {
        get => GetValue(IsOverflowOpenProperty);
        internal set => SetValue(IsOverflowOpenPropertyKey, value);
    }

    /// <inheritdoc cref="IsOverflowFrameProperty"/>
    public bool IsOverflowFrame
    {
        get => GetValue(IsOverflowFrameProperty);
        internal set => SetValue(IsOverflowFramePropertyKey, value);
    }

    internal void AttachGrip(ToolBar.ToolBarGripElement grip) => _grip = grip;

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);
        if (property == BorderBrushProperty)
        {
            _grip?.InvalidateVisual();
        }
    }

    protected override void OnRender(IGraphicsContext context)
        => DrawBackgroundAndBorder(context, GetSnappedBorderBounds(Bounds), Background, BorderBrush,
            BorderThickness, CornerRadius);
}

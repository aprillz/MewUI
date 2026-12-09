using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A tooltip popup control. Content is set via <see cref="ContentControl.Content"/>.
/// For simple text tooltips, use the <see cref="ControlExtensions.ToolTip{T}(T, string)"/> extension method which creates a TextBlock.
/// </summary>
public sealed partial class ToolTip : ContentControl
{
    public static readonly MewProperty<SystemBackdrop?> SystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<ToolTip>(nameof(SystemBackdrop), null, MewPropertyOptions.None);

    /// <summary>
    /// Gets or sets the material behind the tooltip; null follows the popup the tooltip's owner is in, and then the
    /// window's <see cref="Window.PopupSystemBackdrop"/>.
    /// </summary>
    public SystemBackdrop? SystemBackdrop
    {
        get => GetValue(SystemBackdropProperty);
        set => SetValue(SystemBackdropProperty, value);
    }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ToolTip>(DefaultStyles.CreateToolTipStyle);

    static ToolTip()
    {
        IsHitTestVisibleProperty.OverrideDefaultValue<ToolTip>(false);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the control's entire visuals; the built-in chrome would double-render.
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = GetSnappedBorderBounds(Bounds);
        var dpiScale = GetDpi() / 96.0;
        double radius = LayoutRounding.RoundToPixel(CornerRadius, dpiScale);

        DrawBackgroundAndBorder(context, bounds, Background, BorderBrush, BorderThickness, radius);
    }
}

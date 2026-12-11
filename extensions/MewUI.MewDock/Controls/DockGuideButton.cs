using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// One box of the docking guides shown while a pane is dragged: dropping on it docks the pane to
/// <see cref="Edge"/>. It reports <see cref="VisualStateFlags.Active"/> while the pointer is on it.
/// </summary>
/// <remarks>
/// Without a template it draws a rounded box with a bar on the side the pane would land: the background fills
/// the box, the border outlines it and the foreground colors the bar.
/// </remarks>
public sealed class DockGuideButton : Control
{
    static DockGuideButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockGuideButton>(DockStyles.CreateGuideButtonStyle);

    private static readonly MewPropertyKey<DockEdge> EdgePropertyKey =
        MewProperty<DockEdge>.RegisterReadOnly<DockGuideButton>(nameof(Edge), DockEdge.Left, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="Edge"/>, for a style condition.</summary>
    public static readonly MewProperty<DockEdge> EdgeProperty = EdgePropertyKey.Property;

    private const double BAR_INSET = 8;
    private const double BAR_THICKNESS = 7;
    private const double BAR_RADIUS = 2;

    private bool _isActive;

    internal DockGuideButton(DockEdge edge)
    {
        // The layout view tests the drag position against the boxes itself.
        IsHitTestVisible = false;
        SetValue(EdgePropertyKey, edge);
    }

    /// <summary>Gets the edge a pane dropped on the box docks to.</summary>
    public DockEdge Edge => GetValue(EdgeProperty);

    /// <summary>Sets whether the drag position is on the box.</summary>
    internal void SetActive(bool isActive)
    {
        if (_isActive != isActive)
        {
            _isActive = isActive;
            InvalidateVisualState();
        }
    }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (_isActive)
        {
            state = state with { Flags = state.Flags | VisualStateFlags.Active };
        }
        return state;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        if (IsTemplateApplied || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var box = GetSnappedBorderBounds(Bounds);
        double radius = CornerRadius;
        double dpiScale = GetDpi() / 96.0;
        context.FillRoundedRectangle(box, radius, radius, GetValue(BackgroundProperty));

        // The stroke is a whole number of device pixels, inset by half so it lands on whole pixels.
        double thickness = Math.Max(1, Math.Round(BorderThickness * dpiScale)) / dpiScale;
        double half = thickness / 2.0;
        var stroke = new Rect(box.X + half, box.Y + half, Math.Max(0, box.Width - thickness), Math.Max(0, box.Height - thickness));
        double strokeRadius = (float)Math.Max(0, radius - half);
        context.DrawRoundedRectangle(stroke, strokeRadius, strokeRadius, GetValue(BorderBrushProperty), thickness);

        context.FillRoundedRectangle(DirectionBar(box), BAR_RADIUS, BAR_RADIUS, GetValue(ForegroundProperty));
    }

    /// <summary>The bar that hugs the side of the box the pane would land on.</summary>
    private Rect DirectionBar(Rect box)
    {
        var inner = new Rect(box.X + BAR_INSET, box.Y + BAR_INSET, box.Width - 2 * BAR_INSET, box.Height - 2 * BAR_INSET);
        return Edge switch
        {
            DockEdge.Left => new Rect(inner.X, inner.Y, BAR_THICKNESS, inner.Height),
            DockEdge.Right => new Rect(inner.Right - BAR_THICKNESS, inner.Y, BAR_THICKNESS, inner.Height),
            DockEdge.Top => new Rect(inner.X, inner.Y, inner.Width, BAR_THICKNESS),
            _ => new Rect(inner.X, inner.Bottom - BAR_THICKNESS, inner.Width, BAR_THICKNESS),
        };
    }
}

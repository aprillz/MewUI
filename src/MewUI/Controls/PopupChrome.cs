using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Wraps a popup element with a drop-shadow chrome layer.
/// PopupManager creates one of these around every popup element so that
/// the shadow is rendered within the chrome's own layout bounds, avoiding
/// unintended clipping by ancestor clip regions.
/// </summary>
internal sealed class PopupChrome : FrameworkElement, IVisualTreeHost
{
    internal const double ShadowBlurRadius = 8;
    internal const double ShadowOffsetY = 4;

    internal static readonly MewProperty<double> ShadowOpacityProperty =
        MewProperty<double>.Register<PopupChrome>(nameof(ShadowOpacity), 1.0, MewPropertyOptions.AffectsRender);

    /// <summary>
    /// Extra space around the child that the shadow occupies.
    /// Left/Right = BlurRadius, Top = BlurRadius - OffsetY, Bottom = BlurRadius.
    /// </summary>
    internal static readonly Thickness ShadowPadding = new(
        ShadowBlurRadius,
        ShadowBlurRadius - ShadowOffsetY,
        ShadowBlurRadius,
        ShadowBlurRadius);

    private readonly UIElement _child;
    private SystemBackdrop _material = SystemBackdrop.None;
    // The content corner the shadow was last drawn around, so a corner change alone redraws it.
    private double _shadowCornerRadius;

    internal PopupChrome(UIElement child)
    {
        _child = child;
    }

    /// <summary>
    /// The material behind the popup content, which the popup resolved from its own value, the popup it opened from
    /// and the window's default.
    /// </summary>
    internal SystemBackdrop Material
    {
        get => _material;
        set
        {
            if (_material == value)
            {
                return;
            }

            _material = value;
            if (HostSurface != null)
            {
                HostSurface.SystemBackdrop = value;
            }

            _child.NoteBackdropChanged();
            _child.InvalidateVisual();
            // The shadow stays out of the box while a material shows through it.
            InvalidateVisual();
            // Snapped: the material itself switches at once, so a faded tint would show the backdrop through an opaque fill.
            SnapVisualStates(_child);
        }
    }

    /// <summary>The filter a popup drawn inside its owner's surface takes for its material: the platform's look made from what that surface holds.</summary>
    internal ImageFilter? OverlayFilter => HostSurface != null ? null : OverlayFilterFor(_material);

    /// <summary>The filter that gives an element drawn inside its window's surface the look of <paramref name="material"/>.</summary>
    internal static ImageFilter? OverlayFilterFor(SystemBackdrop material)
        => material.Kind == SystemMaterial.None ? null : Platform.SystemBackdropRuntime.Current?.OverlayFilterFor(material.Kind);

    /// <summary>The corners of the box the content fills, which the material is cut to.</summary>
    internal CornerRadius ContentCornerRadius => _child.BackdropCornerRadius;

    /// <summary>Whether <paramref name="element"/> sits in a popup whose content shows a material.</summary>
    internal static bool IsOnMaterial(Element element)
    {
        for (Element? current = element.Parent; current != null; current = current.Parent)
        {
            if (current is PopupChrome chrome)
            {
                return chrome._material.Kind != SystemMaterial.None;
            }
        }

        return false;
    }

    private static void SnapVisualStates(Element element)
    {
        if (element is UIElement visual)
        {
            visual.ResolveVisualStateInternal(snap: true);
        }

        if (element is IVisualTreeHost host)
        {
            host.VisitChildren(child =>
            {
                SnapVisualStates(child);
                return true;
            });
        }
    }

    internal UIElement Child => _child;

    /// <summary>
    /// The popup window rendering this chrome when it is native-hosted (portal model). Invalidation of the
    /// popup subtree bubbles through Parent to the owner window, so it is forwarded here to also wake the
    /// popup window's render/layout pass. Null for in-surface popups.
    /// </summary>
    internal Window? HostSurface { get; set; }

    internal override Window? HostedPopupSurface => HostSurface;

    /// <summary>Whether the content asked for a new measure since placement last read it.</summary>
    internal bool ContentMeasureInvalidated { get; set; }

    /// <inheritdoc/>
    public override void InvalidateVisual()
    {
        base.InvalidateVisual();
        HostSurface?.InvalidateVisual();
    }

    internal override void NotifyDescendantRenderDirty(ref Rendering.Retained.RenderDirtyRequest request)
    {
        base.NotifyDescendantRenderDirty(ref request);

        // The popup window is the surface that draws this subtree, so it queues the change as well.
        HostSurface?.NotifyDescendantRenderDirty(ref request);

        // The shadow is recorded here, not in the content, so a new content corner would leave the old outline.
        if (ResolveShadowCornerRadius() != _shadowCornerRadius)
        {
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    public override void InvalidateMeasure()
    {
        ContentMeasureInvalidated = true;
        base.InvalidateMeasure();
        HostSurface?.InvalidateMeasure();
    }

    /// <inheritdoc/>
    public override void InvalidateArrange()
    {
        base.InvalidateArrange();
        // Arrange-only invalidation (e.g. a scroll offset change) bubbles up to here; forward it so the
        // hosting popup window runs a layout pass, not just a repaint - otherwise the content re-paints
        // at its old arrangement (the scroll bar moves but the scrolled content does not).
        HostSurface?.InvalidateArrange();
    }

    private double ShadowOpacity => GetValue(ShadowOpacityProperty);

    /// <summary>The corner of the shadow and of the box it leaves clear: the content's own, or the theme's where the content has no corner to tell.</summary>
    private double ResolveShadowCornerRadius()
        => _child is Control or SystemBackdropElement
            ? _child.BackdropCornerRadius.TopLeft
            : Theme.Metrics.ControlCornerRadius;

    protected override Size MeasureContent(Size availableSize)
    {
        var inner = availableSize.Deflate(ShadowPadding);
        var constraint = inner;
        if (_child.TryGetCurrentMeasureConstraint(out var placedConstraint) && FitsWithin(_child.DesiredSize, inner))
        {
            // Placement has just measured the content to size the popup; a second measure at the placed size,
            // a different constraint, would lay the whole content out again every time anything in it changes.
            constraint = placedConstraint;
        }

        _child.Measure(constraint);
        return _child.DesiredSize.Inflate(ShadowPadding);
    }

    // Placement snaps the popup to device pixels, which may take a fraction off the size the content asked for.
    private const double PLACEMENT_SNAP_TOLERANCE = 0.5;

    private static bool FitsWithin(Size desired, Size available)
        => desired.Width <= available.Width + PLACEMENT_SNAP_TOLERANCE && desired.Height <= available.Height + PLACEMENT_SNAP_TOLERANCE;

    protected override void ArrangeContent(Rect bounds)
    {
        _child.Arrange(bounds.Deflate(ShadowPadding));
    }

    protected override void OnRender(IGraphicsContext context)
    {
        var cb = _child.Bounds;
        if (cb.Width <= 0 || cb.Height <= 0)
        {
            return;
        }

        // A popup window that could not get the platform's material shows the content's fallback, else the theme background, in its place.
        if (_material.Kind != SystemMaterial.None &&
            HostSurface is Window surface &&
            surface.ActualSystemBackdrop == SystemMaterial.None)
        {
            var corners = _child.BackdropCornerRadius;
            if (_child.BackdropFallbackBrush != null)
            {
                context.FillRoundedRectangle(cb, corners.TopLeft, corners.TopLeft, _child.BackdropFallbackBrush);
            }
            else
            {
                context.FillRoundedRectangle(cb, corners.TopLeft, corners.TopLeft, Theme.Palette.ControlBackground);
            }
        }

        double opacity = ShadowOpacity;
        if (opacity <= 0)
        {
            return;
        }

        _shadowCornerRadius = ResolveShadowCornerRadius();
        var dpiScale = GetDpi() / 96.0;
        double radius = LayoutRounding.RoundToPixel(_shadowCornerRadius, dpiScale);
        int strength = Theme.IsDark ? 128 : 64;
        byte alpha = (byte)(strength * opacity);

        var shadowBounds = new Rect(cb.X, cb.Y + ShadowOffsetY, cb.Width, cb.Height - ShadowOffsetY);
        OuterBoxShadow.Draw(context, cb, radius, shadowBounds, radius, ShadowBlurRadius, Color.FromArgb(alpha, 0, 0, 0));
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
        {
            return null;
        }

        return _child.HitTest(point);
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => visitor(_child);

    internal void AttachChild()
    {
        _child.Parent = this;
    }

    internal void DetachChild()
    {
        _child.Parent = null;
    }
}

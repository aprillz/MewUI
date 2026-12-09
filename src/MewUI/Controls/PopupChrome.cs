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

    // A blur radius is three deviations, so these match the deviations of the platform materials.
    private const double OVERLAY_BLUR_RADIUS = 36;
    private const double OVERLAY_ACRYLIC_RADIUS = 90;
    private const float OVERLAY_ACRYLIC_SATURATION = 1.6f;

    private static readonly ImageFilter _overlayBlur = new BlurFilter(OVERLAY_BLUR_RADIUS);
    private static readonly ImageFilter _overlayAcrylic =
        new ColorMatrixFilter(SaturationMatrix(OVERLAY_ACRYLIC_SATURATION), new BlurFilter(OVERLAY_ACRYLIC_RADIUS));

    private readonly UIElement _child;
    private SystemBackdrop _material;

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
    internal static ImageFilter? OverlayFilterFor(SystemBackdrop material) => material switch
    {
        SystemBackdrop.None => null,
        SystemBackdrop.Blur => _overlayBlur,
        // The platform's Mica shows the wallpaper, which a surface cannot read, so the overlay comes down to the acrylic.
        _ => _overlayAcrylic,
    };

    /// <summary>The corners of the box the content fills, which the material is cut to.</summary>
    internal CornerRadius ContentCornerRadius => _child.BackdropCornerRadius;

    /// <summary>Whether <paramref name="element"/> sits in a popup whose content shows a material.</summary>
    internal static bool IsOnMaterial(Element element)
    {
        for (Element? current = element.Parent; current != null; current = current.Parent)
        {
            if (current is PopupChrome chrome)
            {
                return chrome._material != SystemBackdrop.None;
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

    private static float[] SaturationMatrix(float saturation)
    {
        const float LUMA_RED = 0.2126f;
        const float LUMA_GREEN = 0.7152f;
        const float LUMA_BLUE = 0.0722f;
        float rest = 1 - saturation;
        return
        [
            LUMA_RED * rest + saturation, LUMA_GREEN * rest, LUMA_BLUE * rest, 0, 0,
            LUMA_RED * rest, LUMA_GREEN * rest + saturation, LUMA_BLUE * rest, 0, 0,
            LUMA_RED * rest, LUMA_GREEN * rest, LUMA_BLUE * rest + saturation, 0, 0,
            0, 0, 0, 1, 0,
        ];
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

    protected override Size MeasureContent(Size availableSize)
    {
        var inner = availableSize.Deflate(ShadowPadding);
        _child.Measure(inner);
        return _child.DesiredSize.Inflate(ShadowPadding);
    }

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
        if (_material != SystemBackdrop.None &&
            HostSurface is Window surface &&
            surface.ActualSystemBackdrop == SystemBackdrop.None)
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

        var dpiScale = GetDpi() / 96.0;
        double radius = LayoutRounding.RoundToPixel(Theme.Metrics.ControlCornerRadius, dpiScale);
        int strength = Theme.IsDark ? 128 : 64;
        byte alpha = (byte)(strength * opacity);

        var shadowBounds = new Rect(cb.X, cb.Y + ShadowOffsetY, cb.Width, cb.Height - ShadowOffsetY);
        // A material shows through the box, and the shadow's fill under it would show as a dark sheet.
        bool keepsBoxClear = _material != SystemBackdrop.None;
        if (keepsBoxClear)
        {
            context.Save();
            var outsideBox = new PathGeometry { FillRule = FillRule.EvenOdd };
            outsideBox.AddPath(PathGeometry.FromRect(Bounds));
            outsideBox.AddPath(PathGeometry.FromRoundedRect(cb, radius));
            context.SetClipPath(outsideBox);
        }

        context.DrawBoxShadow(shadowBounds, radius, ShadowBlurRadius,
            Color.FromArgb(alpha, 0, 0, 0));
        if (keepsBoxClear)
        {
            context.Restore();
        }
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

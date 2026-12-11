using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock.Controls;
using Aprillz.MewUI.MewDock.Model;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Extended;

/// <summary>
/// The Unpinned (auto-hide) Tool Dock: the faithful <see cref="DockEdgeBar"/> edge strip plus a caption bar on
/// top of the instant-expand panel (title + pin/close). It does NOT host a bottom tab strip or splitting - those
/// belong to a Pinned Tool TabSet. Clicking an edge tab instant-expands that tool; the pin re-docks/auto-hides.
/// </summary>
internal sealed class ExtendedBorderBar : DockEdgeBar
{
    private readonly DockCaption _caption;

    public ExtendedBorderBar(BorderNode border, FlexViewContext context) : base(border, context)
    {
        _caption = DockCaption.ForBorder(border, context.Close);
        AttachChild(_caption);
    }

    // Auto-hide strip tabs: no per-tab close, no drag, always-closed chrome.
    private protected override DockEdgeTabButton CreateButton(TabNode tab) => new ExtendedBorderButton(tab, _border, _context);

    // Auto-hide: the edge strip plus a gap reserve space (so the strip sits off the content); the revealed panel
    // overlays the document content.
    internal override double Footprint => BarThickness + SplitterSize;

    internal override double OverlayExtent => Expanded ? PanelSize : 0;

    internal override void SyncSelection()
    {
        // The base constructor syncs before this class has made its caption.
        _caption?.Refresh();
        InvalidateVisualState(); // focus/reveal change -> re-evaluate the accent border (with transition)
        base.SyncSelection();
    }

    internal override void RefreshNames()
    {
        _caption?.Refresh();
        base.RefreshNames();
    }

    // The caption stays attached (and visited, so it follows the window it is in); a closed bar gives it no place, so
    // the framework neither draws nor hit-tests it. It is visited last because it is drawn over the strip.
    private protected override bool VisitChildrenCore(Func<Element, bool> visitor)
        => base.VisitChildrenCore(visitor) && visitor(_caption);

    protected override void ArrangeContent(Rect bounds)
    {
        base.ArrangeContent(bounds);
        // The base arranges the panel only while it has a size; a caption left where it was would still be drawn.
        if (PanelSize <= 0)
        {
            _caption.Arrange(Rect.Empty);
        }
    }

    private protected override void MeasurePanel(Size panelSize)
    {
        var inner = PanelInner(new Rect(0, 0, panelSize.Width, panelSize.Height));
        _caption.Measure(inner.Size);
        ContentSize = new Size(inner.Width, Math.Max(0, inner.Height - Math.Min(_caption.DesiredSize.Height, inner.Height)));
    }

    // Panel = caption (top) + content (below), inside the floated frame border. Use the SAME pixel-snapped frame as
    // OnRender so the caption edges line up with the border at fractional DPI (e.g. 150%) instead of being 1px off.
    private protected override void ArrangePanel(Rect panelRect)
    {
        if (!Expanded)
        {
            _caption.Arrange(Rect.Empty);
            ContentArea = Rect.Empty;
            return;
        }
        var inner = PanelInner(panelRect);
        var captionRect = new Rect(inner.X, inner.Y, inner.Width, Math.Min(_caption.DesiredSize.Height, inner.Height));
        var contentRect = new Rect(inner.X, captionRect.Bottom, inner.Width, Math.Max(0, inner.Bottom - captionRect.Bottom));

        _caption.Arrange(captionRect);
        ContentArea = contentRect;
    }

    /// <summary>The area inside the floated panel's frame border, where the caption and the content go.</summary>
    private Rect PanelInner(Rect panelRect)
        => DockPixels.Inside(GetSnappedBorderBounds(FloatPanel(panelRect)), BorderThickness, GetDpi() / 96.0);

    // The revealed panel floats off the strip by the border gap on the STRIP-facing side only (the other sides reach
    // the dock-area edges).
    private Rect FloatPanel(Rect panelRect)
    {
        double m = SplitterSize;
        return _border.Location switch
        {
            DockLocation.Left => new Rect(panelRect.X + m, panelRect.Y, Math.Max(0, panelRect.Width - m), panelRect.Height),
            DockLocation.Right => new Rect(panelRect.X, panelRect.Y, Math.Max(0, panelRect.Width - m), panelRect.Height),
            DockLocation.Top => new Rect(panelRect.X, panelRect.Y + m, panelRect.Width, Math.Max(0, panelRect.Height - m)),
            _ => new Rect(panelRect.X, panelRect.Y, panelRect.Width, Math.Max(0, panelRect.Height - m)), // Bottom
        };
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // The revealed panel floats off the strip, so every corner is rounded and no tab joins it.
        if (!Expanded)
        {
            return;
        }
        var panel = FloatPanel(_border.ContentRect);
        if (panel.Width <= 0 || panel.Height <= 0)
        {
            return;
        }
        DrawBackgroundAndBorder(context, GetSnappedBorderBounds(panel),
            GetValue(BackgroundProperty), GetValue(BorderBrushProperty), new Thickness(BorderThickness), new CornerRadius(CornerRadius));
    }

    // The revealed pane is the active one while no group is.
    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        var flags = state.Flags & ~VisualStateFlags.Focused;
        if (Expanded && _border.Model.FocusedTabSet is null)
        {
            flags |= VisualStateFlags.Active;
        }
        return state with { Flags = flags };
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (Expanded && _caption.HitTest(point) is UIElement captionHit)
        {
            return captionHit;
        }
        return base.OnHitTest(point);
    }
}

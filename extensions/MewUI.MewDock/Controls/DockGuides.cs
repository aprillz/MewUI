using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock.Model;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// VS-style dock guide targets shown over the content while a tool is dragged. Each target is an explicit box the
/// user drops on, a <see cref="DockGuideButton"/>. Inner targets sit on the document area edges (dock between
/// existing docks and the document); outer targets sit on the dock-area edges (stack outside existing docks). Lives
/// in the window <see cref="OverlayLayer"/>; the layout view tests the drag position against the boxes.
/// </summary>
internal sealed class DockGuides : FrameworkElement, IVisualTreeHost
{
    private const double Box = 38;
    private const double Inset = 12;

    private static readonly DockLocation[] Edges = [DockLocation.Left, DockLocation.Right, DockLocation.Top, DockLocation.Bottom];

    private readonly OverlayLayer _overlay;
    private readonly List<Target> _targets = new();
    private (DockLocation Edge, bool Outer)? _active;
    private bool _visible;

    private sealed class Target(DockLocation edge, bool outer, DockGuideButton button)
    {
        public DockLocation Edge { get; } = edge;

        public bool Outer { get; } = outer;

        public DockGuideButton Button { get; } = button;

        public Rect Rect { get; set; } = Rect.Empty;
    }

    public DockGuides(OverlayLayer overlay)
    {
        _overlay = overlay;
        IsHitTestVisible = false;

        // Inner targets first, then the outer ones, the order they are tested and drawn in.
        foreach (bool outer in new[] { false, true })
        {
            foreach (var edge in Edges)
            {
                var button = new DockGuideButton(DockingManager.FromDockLocation(edge) ?? DockEdge.Left);
                AttachChild(button);
                _targets.Add(new Target(edge, outer, button));
            }
        }
    }

    /// <summary>Recompute the targets from the current dock area (outer) and document area (inner), both in window
    /// coordinates.</summary>
    public void Update(Rect dockArea, Rect documentArea)
    {
        // Inner diamond, clustered at the document centre: dock at the document's edge (between existing docks and the
        // document, document-sized).
        double cx = documentArea.X + documentArea.Width / 2 - Box / 2;
        double cy = documentArea.Y + documentArea.Height / 2 - Box / 2;
        const double spread = Box + 10;
        Place(DockLocation.Left, outer: false, cx - spread, cy);
        Place(DockLocation.Right, outer: false, cx + spread, cy);
        Place(DockLocation.Top, outer: false, cx, cy - spread);
        Place(DockLocation.Bottom, outer: false, cx, cy + spread);

        // Outer arrows on the dock-area edges: dock to the OUTERMOST edge (full extent, past any perpendicular docks).
        Place(DockLocation.Left, outer: true, dockArea.X + Inset, MidY(dockArea));
        Place(DockLocation.Right, outer: true, dockArea.Right - Inset - Box, MidY(dockArea));
        Place(DockLocation.Top, outer: true, MidX(dockArea), dockArea.Y + Inset);
        Place(DockLocation.Bottom, outer: true, MidX(dockArea), dockArea.Bottom - Inset - Box);

        _visible = true;
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>The target under the point (the drag position), or null. The hit zone is padded out beyond the drawn
    /// square so a drop that lands just off it still snaps to the target instead of falling through to a join.</summary>
    public (DockLocation Edge, bool Outer)? HitGuide(Point point)
    {
        const double pad = 12;
        (DockLocation Edge, bool Outer)? hit = null;
        if (_visible)
        {
            foreach (var target in _targets)
            {
                var zone = new Rect(target.Rect.X - pad, target.Rect.Y - pad, target.Rect.Width + 2 * pad, target.Rect.Height + 2 * pad);
                if (zone.ContainsInclusive(point.X, point.Y))
                {
                    hit = (target.Edge, target.Outer);
                    break;
                }
            }
        }
        SetActive(hit);
        return hit;
    }

    public void HideGuides()
    {
        if (!_visible && _active is null)
        {
            return;
        }
        _visible = false;
        SetActive(null);
        InvalidateMeasure();
        InvalidateArrange();
    }

    public void Dismiss() => _overlay.Remove(this);

    private void SetActive((DockLocation Edge, bool Outer)? active)
    {
        if (_active == active)
        {
            return;
        }
        _active = active;
        foreach (var target in _targets)
        {
            target.Button.SetActive(active.HasValue && active.Value.Edge == target.Edge && active.Value.Outer == target.Outer);
        }
    }

    private static double MidY(Rect r) => r.Y + r.Height / 2 - Box / 2;

    private static double MidX(Rect r) => r.X + r.Width / 2 - Box / 2;

    private void Place(DockLocation edge, bool outer, double x, double y)
    {
        foreach (var target in _targets)
        {
            if (target.Edge == edge && target.Outer == outer)
            {
                target.Rect = new Rect(x, y, Box, Box);
                return;
            }
        }
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
    {
        foreach (var target in _targets)
        {
            if (!visitor(target.Button))
            {
                return false;
            }
        }
        return true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var target in _targets)
        {
            target.Button.Measure(new Size(Box, Box));
        }
        return Size.Empty;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // A hidden box takes no place, so it is neither drawn nor left where it was.
        foreach (var target in _targets)
        {
            target.Button.Arrange(_visible ? target.Rect : Rect.Empty);
        }
        return finalSize;
    }

    protected override UIElement? OnHitTest(Point point) => null;
}

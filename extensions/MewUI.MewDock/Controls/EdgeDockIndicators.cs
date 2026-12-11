using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock.Model;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// Faithful FlexLayout edge-dock indicators: a <see cref="DockGuideButton"/> at the centre of each document-area
/// edge, shown while a document is dragged so the otherwise-invisible outer edge-dock targets are discoverable. The
/// marker under the cursor highlights. Visual only - the actual hit test stays in <see cref="RowNode"/>'s drop
/// logic. Lives in the window <see cref="OverlayLayer"/>.
/// </summary>
internal sealed class EdgeDockIndicators : FrameworkElement, IVisualTreeHost
{
    private const double Box = 38;
    private const double Inset = 8;

    private static readonly DockLocation[] Edges = [DockLocation.Left, DockLocation.Right, DockLocation.Top, DockLocation.Bottom];

    private readonly OverlayLayer _overlay;
    private readonly DockGuideButton[] _buttons = new DockGuideButton[4];
    private readonly Rect[] _rects = new Rect[4];
    private DockLocation? _active;
    private bool _visible;

    public EdgeDockIndicators(OverlayLayer overlay)
    {
        _overlay = overlay;
        IsHitTestVisible = false;
        for (int index = 0; index < Edges.Length; index++)
        {
            _buttons[index] = new DockGuideButton(DockingManager.FromDockLocation(Edges[index]) ?? DockEdge.Left);
            AttachChild(_buttons[index]);
        }
    }

    /// <summary>Recompute the four markers from the document area (the root row bounds), in window coordinates.</summary>
    public void Update(Rect documentArea)
    {
        _rects[0] = new Rect(documentArea.X + Inset, MidY(documentArea), Box, Box);
        _rects[1] = new Rect(documentArea.Right - Inset - Box, MidY(documentArea), Box, Box);
        _rects[2] = new Rect(MidX(documentArea), documentArea.Y + Inset, Box, Box);
        _rects[3] = new Rect(MidX(documentArea), documentArea.Bottom - Inset - Box, Box, Box);
        _visible = true;
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>Highlight the marker for the edge currently under the cursor (null = none).</summary>
    public void SetActive(DockLocation? edge)
    {
        if (_active == edge)
        {
            return;
        }
        _active = edge;
        for (int index = 0; index < Edges.Length; index++)
        {
            _buttons[index].SetActive(edge == Edges[index]);
        }
    }

    /// <summary>The edge whose marker is under the point (the drag position), or null. The hit zone is padded out
    /// beyond the drawn marker so a drop that lands just off it still snaps to the edge. Updates the highlight.</summary>
    public DockLocation? HitIndicator(Point point)
    {
        const double pad = 12;
        if (_visible)
        {
            for (int index = 0; index < Edges.Length; index++)
            {
                var rect = _rects[index];
                var zone = new Rect(rect.X - pad, rect.Y - pad, rect.Width + 2 * pad, rect.Height + 2 * pad);
                if (zone.ContainsInclusive(point.X, point.Y))
                {
                    SetActive(Edges[index]);
                    return Edges[index];
                }
            }
        }
        SetActive(null);
        return null;
    }

    public void HideIndicators()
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

    private static double MidY(Rect r) => r.Y + r.Height / 2 - Box / 2;

    private static double MidX(Rect r) => r.X + r.Width / 2 - Box / 2;

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
    {
        foreach (var button in _buttons)
        {
            if (!visitor(button))
            {
                return false;
            }
        }
        return true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var button in _buttons)
        {
            button.Measure(new Size(Box, Box));
        }
        return Size.Empty;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // A hidden marker takes no place, so it is neither drawn nor left where it was.
        for (int index = 0; index < _buttons.Length; index++)
        {
            _buttons[index].Arrange(_visible ? _rects[index] : Rect.Empty);
        }
        return finalSize;
    }

    protected override UIElement? OnHitTest(Point point) => null;
}

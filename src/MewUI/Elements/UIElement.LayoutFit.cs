using System.Collections.Concurrent;
using System.Numerics;

namespace Aprillz.MewUI.Controls;

public abstract partial class UIElement
{
    private delegate bool ChildTransformGetter(out Matrix3x2 transform);

    // What rounding a size and its position separately leaves between two extents that are the same.
    private const double LAYOUT_FIT_NOISE = 0.01;

    private static readonly ConcurrentDictionary<Type, bool> _transformsChildrenByType = new();

    [ThreadStatic]
    private static LayoutFitProbe? _layoutFitProbe;

    /// <summary>
    /// True when this visual and everything visible under it is laid out inside <paramref name="area"/>, in window
    /// coordinates. False when that cannot be told from the layout alone, as under a child transform.
    /// </summary>
    internal bool IsLaidOutWithin(Rect area) => (_layoutFitProbe ??= new LayoutFitProbe()).Fits(this, area);

    /// <summary>True when the type can draw its children under a transform, whether or not it does now.</summary>
    private bool TransformsChildren
    {
        get
        {
            var type = GetType();
            if (_transformsChildrenByType.TryGetValue(type, out bool known))
            {
                return known;
            }

            ChildTransformGetter getter = TryGetChildTransform;
            bool overridden = getter.Method.DeclaringType != typeof(Element);
            _transformsChildrenByType[type] = overridden;
            return overridden;
        }
    }

    /// <summary>True when the visual asked for more than it was arranged at, so what it draws can reach past its bounds.</summary>
    private bool IsLargerThanItsBounds
    {
        get
        {
            var natural = UnclippedDesiredSize;
            var margin = this is FrameworkElement element ? element.Margin : default;
            return natural.Width - margin.HorizontalThickness > Bounds.Width + LAYOUT_FIT_NOISE ||
                natural.Height - margin.VerticalThickness > Bounds.Height + LAYOUT_FIT_NOISE;
        }
    }

    /// <summary>Walks a laid out subtree until something in it reaches past an area. One per thread, since a walk arranges nothing.</summary>
    private sealed class LayoutFitProbe
    {
        private readonly Func<Element, bool> _visitor;
        private Rect _area;

        internal LayoutFitProbe() => _visitor = Visit;

        internal bool Fits(UIElement root, Rect area)
        {
            _area = area;
            return Visit(root);
        }

        private bool Visit(Element element)
        {
            // An element without an area is not drawn, nor is anything under it.
            if (element is not UIElement { IsVisible: true } visual || visual.Bounds.IsEmpty)
            {
                return true;
            }

            var bounds = visual.Bounds;
            if (!LayoutRounding.IsSamePlace(bounds.Intersect(_area), bounds) || visual.IsLargerThanItsBounds || visual.TransformsChildren)
            {
                return false;
            }

            return visual is not IVisualTreeHost host || host.VisitChildren(_visitor);
        }
    }
}

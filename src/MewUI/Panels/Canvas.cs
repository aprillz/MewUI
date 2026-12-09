using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A panel that positions children using absolute coordinates.
/// </summary>
public class Canvas : Panel
{
    #region Attached Properties

    /// <summary>The distance in DIPs from the canvas's left edge to the element's left edge; NaN leaves it unset.</summary>
    public static readonly MewProperty<double> LeftProperty =
        MewProperty<double>.Register<Element>("Left", double.NaN, MewPropertyOptions.None, OnPositionChanged);

    /// <summary>The distance in DIPs from the canvas's top edge to the element's top edge; NaN leaves it unset.</summary>
    public static readonly MewProperty<double> TopProperty =
        MewProperty<double>.Register<Element>("Top", double.NaN, MewPropertyOptions.None, OnPositionChanged);

    /// <summary>The distance in DIPs from the canvas's right edge to the element's right edge; NaN leaves it unset.</summary>
    public static readonly MewProperty<double> RightProperty =
        MewProperty<double>.Register<Element>("Right", double.NaN, MewPropertyOptions.None, OnPositionChanged);

    /// <summary>The distance in DIPs from the canvas's bottom edge to the element's bottom edge; NaN leaves it unset.</summary>
    public static readonly MewProperty<double> BottomProperty =
        MewProperty<double>.Register<Element>("Bottom", double.NaN, MewPropertyOptions.None, OnPositionChanged);

    /// <summary>
    /// Sets the distance in DIPs from the canvas's left edge to the element's left edge; NaN unsets it.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="value">Left position.</param>
    public static void SetLeft(Element element, double value) =>
        element.SetValue(LeftProperty, value);
    /// <summary>
    /// Gets the distance in DIPs from the canvas's left edge to the element's left edge.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The left position, or NaN when unset.</returns>
    public static double GetLeft(Element element) => element.HasPropertyStore ? element.GetValue(LeftProperty) : double.NaN;

    /// <summary>
    /// Sets the distance in DIPs from the canvas's top edge to the element's top edge; NaN unsets it.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="value">Top position.</param>
    public static void SetTop(Element element, double value) =>
        element.SetValue(TopProperty, value);
    /// <summary>
    /// Gets the distance in DIPs from the canvas's top edge to the element's top edge.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The top position, or NaN when unset.</returns>
    public static double GetTop(Element element) => element.HasPropertyStore ? element.GetValue(TopProperty) : double.NaN;

    /// <summary>
    /// Sets the distance in DIPs from the canvas's right edge to the element's right edge; NaN unsets it.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="value">Right position.</param>
    public static void SetRight(Element element, double value) =>
        element.SetValue(RightProperty, value);
    /// <summary>
    /// Gets the distance in DIPs from the canvas's right edge to the element's right edge.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The right position, or NaN when unset.</returns>
    public static double GetRight(Element element) => element.HasPropertyStore ? element.GetValue(RightProperty) : double.NaN;

    /// <summary>
    /// Sets the distance in DIPs from the canvas's bottom edge to the element's bottom edge; NaN unsets it.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="value">Bottom position.</param>
    public static void SetBottom(Element element, double value) =>
        element.SetValue(BottomProperty, value);
    /// <summary>
    /// Gets the distance in DIPs from the canvas's bottom edge to the element's bottom edge.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The bottom position, or NaN when unset.</returns>
    public static double GetBottom(Element element) => element.HasPropertyStore ? element.GetValue(BottomProperty) : double.NaN;

    private static void OnPositionChanged(Element element, double oldValue, double newValue)
    {
        // The canvas places the element, so only the canvas has to arrange again, as WPF's Canvas does. Asking
        // the element itself would count as a change of its own layout, and the frame would draw it anew
        // instead of moving what it drew.
        if (element.Parent is Canvas canvas)
        {
            canvas.InvalidateArrange();
        }
        else
        {
            element.InvalidateArrange();
        }
    }

    #endregion

    protected override void OnChildRemoved(Element child)
    {
        // An element leaves its position behind with the canvas; values a style or binding gives stay theirs.
        if (child.HasPropertyStore)
        {
            child.ClearLocalValue(LeftProperty);
            child.ClearLocalValue(TopProperty);
            child.ClearLocalValue(RightProperty);
            child.ClearLocalValue(BottomProperty);
        }
    }

    protected override Size MeasureContent(Size availableSize)
    {
        // Canvas measures children with infinite space
        foreach (var child in ChildrenList)
        {
            child.Measure(Size.Infinity);
        }

        // Canvas doesn't have a natural size - it takes available space
        return Size.Empty;
    }

    protected override void ArrangeContent(Rect bounds)
    {
        foreach (var child in ChildrenList)
        {
            double x = bounds.X;
            double y = bounds.Y;
            double width = child.DesiredSize.Width;
            double height = child.DesiredSize.Height;

            double left = GetLeft(child);
            double top = GetTop(child);
            double right = GetRight(child);
            double bottom = GetBottom(child);

            // Position from left or right
            if (!double.IsNaN(left))
            {
                x = bounds.X + left;
                if (!double.IsNaN(right))
                {
                    width = bounds.Width - left - right;
                }
            }
            else if (!double.IsNaN(right))
            {
                x = bounds.Right - right - width;
            }

            // Position from top or bottom
            if (!double.IsNaN(top))
            {
                y = bounds.Y + top;
                if (!double.IsNaN(bottom))
                {
                    height = bounds.Height - top - bottom;
                }
            }
            else if (!double.IsNaN(bottom))
            {
                y = bounds.Bottom - bottom - height;
            }

            child.Arrange(new Rect(x, y, width, height));
        }
    }
}

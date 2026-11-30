namespace Aprillz.MewUI.Controls;

/// <summary>A panel that knows which of its children a navigation key leads to.</summary>
public interface INavigablePanel
{
    /// <summary>
    /// Returns the index of the child that <paramref name="direction"/> leads to from the child at
    /// <paramref name="index"/>: that index itself at the edge, and -1 when the panel does not move in that direction.
    /// </summary>
    int GetNavigationTarget(NavigationDirection direction, int index, int count);
}

/// <summary>The direction of a move between the children of an <see cref="INavigablePanel"/>.</summary>
public enum NavigationDirection
{
    /// <summary>To the child above.</summary>
    Up,

    /// <summary>To the child below.</summary>
    Down,

    /// <summary>To the child on the left.</summary>
    Left,

    /// <summary>To the child on the right.</summary>
    Right,

    /// <summary>To the first child.</summary>
    First,

    /// <summary>To the last child.</summary>
    Last,
}

internal static class PanelNavigation
{
    private const double LINE_TOLERANCE = 0.5;

    /// <summary>Moves along the one axis a panel stacks its children on.</summary>
    public static int Along(Orientation orientation, NavigationDirection direction, int index, int count)
    {
        bool vertical = orientation == Orientation.Vertical;
        return direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            NavigationDirection.Up when vertical => Math.Max(0, index - 1),
            NavigationDirection.Left when !vertical => Math.Max(0, index - 1),
            NavigationDirection.Down when vertical => Math.Min(count - 1, index + 1),
            NavigationDirection.Right when !vertical => Math.Min(count - 1, index + 1),
            _ => -1,
        };
    }

    /// <summary>
    /// Moves between lines of children: along a line by index, and across lines to the child nearest along the line.
    /// </summary>
    public static int AcrossLines(IReadOnlyList<Element> children, Orientation orientation, NavigationDirection direction, int index, int count)
    {
        int along = Along(orientation, direction, index, count);
        if (along >= 0)
        {
            return along;
        }

        if ((uint)index >= (uint)children.Count)
        {
            return -1;
        }

        bool vertical = direction is NavigationDirection.Up or NavigationDirection.Down;
        bool forward = direction is NavigationDirection.Down or NavigationDirection.Right;
        var from = children[index].Bounds;
        int target = index;
        double bestLine = double.PositiveInfinity;
        double bestOffset = double.PositiveInfinity;
        for (int candidate = 0; candidate < Math.Min(count, children.Count); candidate++)
        {
            var bounds = children[candidate].Bounds;
            double line = vertical ? bounds.Y - from.Y : bounds.X - from.X;
            line = forward ? line : -line;
            if (line <= LINE_TOLERANCE || line > bestLine + LINE_TOLERANCE)
            {
                continue;
            }

            double offset = vertical
                ? Math.Abs(bounds.X + bounds.Width / 2 - from.X - from.Width / 2)
                : Math.Abs(bounds.Y + bounds.Height / 2 - from.Y - from.Height / 2);
            if (line < bestLine - LINE_TOLERANCE || offset < bestOffset)
            {
                bestLine = Math.Min(bestLine, line);
                bestOffset = offset;
                target = candidate;
            }
        }

        return target;
    }
}

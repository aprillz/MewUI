namespace Aprillz.MewUI.Controls;

internal static class ItemsViewportMath
{
    /// <summary>Aligns an item size to device pixels, never below one; 0 when the size cannot lay anything out.</summary>
    public static double AlignItemSize(double size, double dpiScale)
        => double.IsFinite(size) && size > 0 ? Math.Max(1 / dpiScale, LayoutRounding.RoundToPixel(size, dpiScale)) : 0;

    public static double ComputeScrollOffsetToBringItemIntoView(
        int index,
        double itemHeight,
        double viewportHeight,
        double currentOffset)
    {
        if (index < 0 || itemHeight <= 0)
        {
            return currentOffset;
        }

        return ComputeOffsetToBringIntoView(
            start: index * itemHeight,
            length: itemHeight,
            viewportLength: viewportHeight,
            currentOffset: currentOffset);
    }

    /// <summary>
    /// Returns the scroll offset that shows a range with the least movement, on either axis. A range longer than the
    /// viewport moves only until it fills the viewport, and stays where it is when it already does.
    /// </summary>
    public static double ComputeOffsetToBringIntoView(
        double start,
        double length,
        double viewportLength,
        double currentOffset)
    {
        if (length <= 0 || viewportLength <= 0 ||
            !double.IsFinite(start) || !double.IsFinite(length) ||
            !double.IsFinite(viewportLength) || !double.IsFinite(currentOffset))
        {
            return currentOffset;
        }

        double end = start + length;
        bool startsBefore = start < currentOffset;
        bool endsAfter = end > currentOffset + viewportLength;
        if (startsBefore == endsAfter)
        {
            return currentOffset;
        }

        bool fits = length <= viewportLength;
        return startsBefore == fits ? start : end - viewportLength;
    }

    public static void ComputeVisibleRange(
        int count,
        double itemHeight,
        double contentHeight,
        double contentY,
        double verticalOffset,
        out int first,
        out int lastExclusive,
        out double yStart,
        out double offsetInItem)
    {
        if (count <= 0 || itemHeight <= 0 || contentHeight <= 0)
        {
            first = 0;
            lastExclusive = 0;
            yStart = contentY;
            offsetInItem = 0;
            return;
        }

        first = Math.Max(0, (int)Math.Floor(verticalOffset / itemHeight));
        offsetInItem = verticalOffset - first * itemHeight;
        yStart = contentY - offsetInItem;

        int visibleCount = (int)Math.Ceiling((contentHeight + offsetInItem) / itemHeight) + 1;
        lastExclusive = Math.Min(count, first + Math.Max(0, visibleCount));
    }

    public static bool TryGetItemIndexAtY(
        double y,
        double contentY,
        double verticalOffset,
        double itemHeight,
        int count,
        out int index)
    {
        index = -1;

        if (count <= 0 || itemHeight <= 0)
        {
            return false;
        }

        index = (int)((y - contentY + verticalOffset) / itemHeight);
        return index >= 0 && index < count;
    }
}

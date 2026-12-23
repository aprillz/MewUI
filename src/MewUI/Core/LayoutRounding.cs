namespace Aprillz.MewUI;

/// <summary>
/// Utilities for snapping layout and rendering geometry to device pixels (WPF-style).
/// </summary>
public static class LayoutRounding
{
    // Double carries ~2.2e-16 relative error, so a pixel coordinate below ~1e5 accumulates under
    // 1e-11px of noise, while layout means nothing finer than about 1e-3px. Quantizing at 1e-6 sits
    // three orders clear of both.
    private const int MIDPOINT_NOISE_DIGITS = 6;

    // The same noise as a distance, for comparing two places that went through different sums.
    private const double PLACE_NOISE = 1e-6;

    /// <summary>Whether two DIP coordinates differ by no more than the noise of the arithmetic behind them.</summary>
    internal static bool IsSamePlace(double first, double second) => Math.Abs(first - second) <= PLACE_NOISE;

    /// <summary>Whether two points differ by no more than the noise of the arithmetic behind them.</summary>
    internal static bool IsSamePlace(Point first, Point second)
        => IsSamePlace(first.X, second.X) && IsSamePlace(first.Y, second.Y);

    /// <summary>Whether two rectangles differ by no more than the noise of the arithmetic behind them.</summary>
    internal static bool IsSamePlace(Rect first, Rect second)
        => IsSamePlace(first.X, second.X) && IsSamePlace(first.Y, second.Y) &&
           IsSamePlace(first.Width, second.Width) && IsSamePlace(first.Height, second.Height);

    /// <summary>Converts a DIP value to device pixels, dropping the noise that would push a whole pixel off its boundary.</summary>
    internal static double ToDevicePixels(double value, double dpiScale)
        => Math.Round(value * dpiScale, MIDPOINT_NOISE_DIGITS);

    /// <summary>
    /// Snaps bounds geometry (background, border and layout boxes) to device pixels by rounding its edges.
    /// </summary>
    /// <remarks>
    /// The rectangle may shrink or grow by rounding, so prefer this for geometry that should be stable.
    /// </remarks>
    public static Rect SnapBoundsRectToPixels(Rect rect, double dpiScale) =>
        SnapRectEdgesToPixels(rect, dpiScale);

    /// <summary>
    /// Snaps a viewport rectangle to device pixels without allowing it to shrink due to rounding.
    /// </summary>
    /// <remarks>
    /// Prefer this for scroll viewports and clip rectangles.
    /// </remarks>
    public static Rect SnapViewportRectToPixels(Rect rect, double dpiScale) =>
        SnapRectEdgesToPixelsOutward(rect, dpiScale);

    /// <summary>
    /// Produces a clip rectangle that won't shrink due to rounding and can optionally be expanded by whole device pixels.
    /// </summary>
    public static Rect MakeClipRect(Rect rect, double dpiScale, int rightPx = 0, int bottomPx = 0) =>
        ExpandClipByDevicePixels(rect, dpiScale, rightPx, bottomPx);

    /// <summary>
    /// Snaps a constraint rectangle (a measure input) to device pixels without expanding it beyond the
    /// available slot.
    /// </summary>
    public static Rect SnapConstraintRectToPixels(Rect rect, double dpiScale) =>
        SnapRectEdgesToPixels(rect, dpiScale);

    /// <summary>
    /// Snaps a thickness value in DIPs to an integer number of pixels (with a minimum pixel count).
    /// </summary>
    public static double SnapThicknessToPixels(double thicknessDip, double dpiScale, int minPixels)
    {
        if (thicknessDip <= 0)
        {
            return 0;
        }

        int px = RoundToPixelInt(thicknessDip, dpiScale);
        if (px < minPixels)
        {
            px = minPixels;
        }

        return px / dpiScale;
    }

    /// <summary>
    /// Rounds a size to device pixels.
    /// </summary>
    public static Size RoundSizeToPixels(Size size, double dpiScale)
    {
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return size;
        }

        if (size.IsEmpty)
        {
            return size;
        }

        var w = RoundToPixel(size.Width, dpiScale);
        var h = RoundToPixel(size.Height, dpiScale);
        return new Size(Math.Max(0, w), Math.Max(0, h));
    }

    /// <summary>
    /// Snaps a rectangle by rounding both edges to pixels (may change size slightly).
    /// </summary>
    public static Rect SnapRectEdgesToPixels(Rect rect, double dpiScale)
    {
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return rect;
        }

        if (rect.IsEmpty)
        {
            return rect;
        }

        // Infinity/NaN dimensions must pass through unsnapped -
        // RoundToPixelInt maps Infinity to 0, which breaks constraint propagation
        // (e.g. ScrollViewer viewport becomes 0 when availableSize is Infinity).
        if (double.IsInfinity(rect.Width) || double.IsNaN(rect.Width) ||
            double.IsInfinity(rect.Height) || double.IsNaN(rect.Height))
        {
            return rect;
        }

        int leftPx = RoundToPixelInt(rect.X, dpiScale);
        int topPx = RoundToPixelInt(rect.Y, dpiScale);
        int rightPx = RoundToPixelInt(rect.X + rect.Width, dpiScale);
        int bottomPx = RoundToPixelInt(rect.Y + rect.Height, dpiScale);

        int widthPx = Math.Max(0, rightPx - leftPx);
        int heightPx = Math.Max(0, bottomPx - topPx);

        double x = leftPx / dpiScale;
        double y = topPx / dpiScale;
        double w = widthPx / dpiScale;
        double h = heightPx / dpiScale;

        return new Rect(x, y, w, h);
    }

    /// <summary>
    /// Snaps a rectangle outward (floor left/top, ceil right/bottom) so it never shrinks.
    /// </summary>
    /// <remarks>
    /// A small epsilon tolerance prevents floating-point round-trip errors
    /// (e.g. <c>Floor((16/1.5 + 2/1.5) * 1.5)</c> yielding 17 instead of 18) from shifting edges by an
    /// extra device pixel.
    /// </remarks>
    public static Rect SnapRectEdgesToPixelsOutward(Rect rect, double dpiScale)
    {
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return rect;
        }

        if (rect.IsEmpty)
        {
            return rect;
        }

        const double eps = 1e-6;
        int leftPx = (int)Math.Floor(rect.X * dpiScale + eps);
        int topPx = (int)Math.Floor(rect.Y * dpiScale + eps);
        int rightPx = (int)Math.Ceiling((rect.X + rect.Width) * dpiScale - eps);
        int bottomPx = (int)Math.Ceiling((rect.Y + rect.Height) * dpiScale - eps);

        int widthPx = Math.Max(0, rightPx - leftPx);
        int heightPx = Math.Max(0, bottomPx - topPx);

        double x = leftPx / dpiScale;
        double y = topPx / dpiScale;
        double w = widthPx / dpiScale;
        double h = heightPx / dpiScale;

        return new Rect(x, y, w, h);
    }

    /// <summary>
    /// Expands a clip rectangle by whole device pixels and snaps outward.
    /// </summary>
    public static Rect ExpandClipByDevicePixels(Rect rect, double dpiScale, int rightPx = 1, int bottomPx = 1)
    {
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return rect;
        }

        if (rect.IsEmpty)
        {
            return rect;
        }

        rightPx = Math.Max(0, rightPx);
        bottomPx = Math.Max(0, bottomPx);

        if (rightPx == 0 && bottomPx == 0)
        {
            return SnapRectEdgesToPixelsOutward(rect, dpiScale);
        }

        double expandW = rightPx / dpiScale;
        double expandH = bottomPx / dpiScale;
        var expanded = new Rect(rect.X, rect.Y, rect.Width + expandW, rect.Height + expandH);
        return SnapRectEdgesToPixelsOutward(expanded, dpiScale);
    }

    /// <summary>
    /// Rounds a layout rectangle to device pixels by snapping its edges, so boxes that abut in DIPs
    /// still abut in pixels.
    /// </summary>
    public static Rect RoundRectToPixels(Rect rect, double dpiScale)
    {
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return rect;
        }

        if (rect.IsEmpty)
        {
            return rect;
        }

        // Rounding the size on its own leaves a cell's right edge a pixel short of the next cell's
        // left edge at fractional scales (a 1px seam at 125%). Deriving the size from the two rounded
        // edges costs the size up to a pixel of stability but keeps neighbours seamless.
        int leftPx = RoundToPixelInt(rect.X, dpiScale);
        int topPx = RoundToPixelInt(rect.Y, dpiScale);
        int rightPx = RoundToPixelInt(rect.X + rect.Width, dpiScale);
        int bottomPx = RoundToPixelInt(rect.Y + rect.Height, dpiScale);

        double x = leftPx / dpiScale;
        double y = topPx / dpiScale;
        double w = Math.Max(0, (rightPx - leftPx) / dpiScale);
        double h = Math.Max(0, (bottomPx - topPx) / dpiScale);

        return new Rect(x, y, w, h);
    }

    /// <summary>
    /// Rounds a DIP value to a pixel-aligned integer coordinate.
    /// </summary>
    public static int RoundToPixelInt(double value, double dpiScale)
    {
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }

        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0;
        }

        // Boundaries between siblings land on half pixels whenever a size is a fractional pixel
        // (26 DIP is 32.5px at 125%), and there the last bits of the two neighbours' arithmetic decide
        // the direction: one rounds up, the other down, and the shared edge splits. Dropping the noise
        // first makes both sides of a boundary round the same way.
        double scaled = Math.Round(value * dpiScale, MIDPOINT_NOISE_DIGITS);
        return (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Ceils a DIP value to a pixel-aligned integer coordinate.
    /// </summary>
    /// <remarks>
    /// A small epsilon tolerance prevents floating-point round-trip errors from expanding by an extra
    /// device pixel.
    /// </remarks>
    public static int CeilToPixelInt(double value, double dpiScale)
    {
        if (dpiScale <= 0 || double.IsNaN(dpiScale) || double.IsInfinity(dpiScale))
        {
            return (int)Math.Ceiling(value);
        }

        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0;
        }

        const double eps = 1e-6;
        return (int)Math.Ceiling(value * dpiScale - eps);
    }

    /// <summary>
    /// Rounds a DIP value to a pixel-aligned DIP value.
    /// </summary>
    public static double RoundToPixel(double value, double dpiScale)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return value;
        }

        if (dpiScale <= 0)
        {
            return Math.Round(value, MidpointRounding.AwayFromZero);
        }

        // Quantized before rounding for the reason RoundToPixelInt gives, and to the same digit, so
        // both answer the same pixel for the same input: a coordinate assembled from terms that went
        // through 1/dpiScale reaches a half-pixel boundary a couple of ulps short of it, and rounding
        // that directly drops it to the pixel below.
        // WPF-style: avoid banker's rounding to reduce jitter at .5 boundaries (e.g. 150% DPI).
        double scaled = Math.Round(value * dpiScale, MIDPOINT_NOISE_DIGITS);
        return Math.Round(scaled, MidpointRounding.AwayFromZero) / dpiScale;
    }
}

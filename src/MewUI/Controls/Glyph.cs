using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

public enum GlyphKind
{
    ChevronUp,
    ChevronDown,
    ChevronLeft,
    ChevronRight,
    Plus,
    Minus,
    Cross,

    CheckMark,
    IndeterminateMark,

    // Three stacked lines (navigation / menu toggle)
    Hamburger,

    // Window chrome
    WindowMinimize,

    WindowMaximize,
    WindowRestore,
}

public static class Glyph
{
    /// <summary>
    /// Returns the centre of <paramref name="bounds"/> moved onto the pixel grid, half a pixel in when the
    /// stroke covers an odd number of pixels, so the strokes of a glyph drawn there stay crisp.
    /// </summary>
    internal static Point SnapCenter(Rect bounds, double strokeThickness, double dpiScale)
    {
        double centerX = bounds.X + bounds.Width / 2;
        double centerY = bounds.Y + bounds.Height / 2;
        if (dpiScale <= 0)
        {
            return new Point(centerX, centerY);
        }

        double pixel = 1.0 / dpiScale;
        double strokePixels = Math.Round(strokeThickness * dpiScale);
        double halfPixelOffset = (strokePixels % 2 == 1) ? 0.5 * pixel : 0;
        return new Point(
            Math.Floor(centerX * dpiScale) * pixel + halfPixelOffset,
            Math.Floor(centerY * dpiScale) * pixel + halfPixelOffset);
    }

    [ThreadStatic]
    private static PathGeometry? _cachedPath;

    public static void Draw(IGraphicsContext context, Point center, double size, Color color, GlyphKind glyph, double thickness = 1)
    {
        if (size <= 0 || thickness <= 0)
        {
            return;
        }

        double half = size;

        switch (glyph)
        {
            case GlyphKind.ChevronUp:
                DrawChevron(context, center, half, color, thickness, up: true);
                return;

            case GlyphKind.ChevronDown:
                DrawChevron(context, center, half, color, thickness, up: false);
                return;

            case GlyphKind.ChevronLeft:
                DrawChevronSide(context, center, half, color, thickness, left: true);
                return;

            case GlyphKind.ChevronRight:
                DrawChevronSide(context, center, half, color, thickness, left: false);
                return;

            case GlyphKind.Plus:
                context.DrawLine(new Point(center.X - half, center.Y), new Point(center.X + half, center.Y), color, thickness);
                context.DrawLine(new Point(center.X, center.Y - half), new Point(center.X, center.Y + half), color, thickness);
                return;

            case GlyphKind.Minus:
                context.DrawLine(new Point(center.X - half, center.Y), new Point(center.X + half, center.Y), color, thickness);
                return;

            case GlyphKind.Cross:
                context.DrawLine(new Point(center.X - half, center.Y - half), new Point(center.X + half, center.Y + half), color, thickness);
                context.DrawLine(new Point(center.X - half, center.Y + half), new Point(center.X + half, center.Y - half), color, thickness);
                return;

            case GlyphKind.CheckMark:
            {
                // Both strokes run at 45 degrees, so the mark is three units wide and two tall.
                double unit = half * 2 / 3;
                var g = _cachedPath ??= new PathGeometry();
                g.Reset();
                g.MoveTo(center.X - half, center.Y);
                g.LineTo(center.X - half + unit, center.Y + unit);
                g.LineTo(center.X + half, center.Y - unit);
                context.DrawPath(g, color, thickness);
                return;
            }

            case GlyphKind.IndeterminateMark:
                context.DrawLine(new Point(center.X - half, center.Y), new Point(center.X + half, center.Y), color, thickness);
                return;

            case GlyphKind.Hamburger:
            {
                double gap = half * 0.5;
                // Axis-aligned lines: let the context snap each to the pixel grid rather than rounding here.
                context.DrawLine(new Point(center.X - half, center.Y - gap), new Point(center.X + half, center.Y - gap), color, thickness, true);
                context.DrawLine(new Point(center.X - half, center.Y), new Point(center.X + half, center.Y), color, thickness, true);
                context.DrawLine(new Point(center.X - half, center.Y + gap), new Point(center.X + half, center.Y + gap), color, thickness, true);
                return;
            }

            case GlyphKind.WindowMinimize:
                context.DrawLine(new Point(center.X - half, center.Y + half), new Point(center.X + half, center.Y + half), color, thickness);
                return;

            case GlyphKind.WindowMaximize:
                context.DrawRectangle(new Rect(center.X - half, center.Y - half, half * 2, half * 2), color, thickness);
                return;

            case GlyphKind.WindowRestore:
            {
                double offset = half * 0.4;
                double s = half * 2 - offset;
                double bx = center.X - half + offset;
                double by = center.Y - half;
                var g = _cachedPath ??= new PathGeometry();
                g.Reset();
                g.MoveTo(bx, by);
                g.LineTo(bx + s, by);
                g.LineTo(bx + s, by + s);
                g.LineTo(bx + s - offset, by + s);
                context.DrawPath(g, color, thickness);
                context.DrawRectangle(new Rect(center.X - half, center.Y - half + offset, s, s), color, thickness);
                return;
            }

            default:
                return;
        }
    }

    private static void DrawChevron(IGraphicsContext context, Point center, double half, Color color, double thickness, bool up)
    {
        Point p1, p2, p3;

        if (up)
        {
            p1 = new Point(center.X - half, center.Y + half / 2);
            p2 = new Point(center.X, center.Y - half / 2);
            p3 = new Point(center.X + half, center.Y + half / 2);
        }
        else
        {
            p1 = new Point(center.X - half, center.Y - half / 2);
            p2 = new Point(center.X, center.Y + half / 2);
            p3 = new Point(center.X + half, center.Y - half / 2);
        }

        var g = _cachedPath ??= new PathGeometry();
        g.Reset();
        g.MoveTo(p1);
        g.LineTo(p2);
        g.LineTo(p3);
        context.DrawPath(g, color, thickness);
    }

    private static void DrawChevronSide(IGraphicsContext context, Point center, double half, Color color, double thickness, bool left)
    {
        Point p1, p2, p3;

        if (left)
        {
            p1 = new Point(center.X + half / 2, center.Y - half);
            p2 = new Point(center.X - half / 2, center.Y);
            p3 = new Point(center.X + half / 2, center.Y + half);
        }
        else
        {
            p1 = new Point(center.X - half / 2, center.Y - half);
            p2 = new Point(center.X + half / 2, center.Y);
            p3 = new Point(center.X - half / 2, center.Y + half);
        }

        var g = _cachedPath ??= new PathGeometry();
        g.Reset();
        g.MoveTo(p1);
        g.LineTo(p2);
        g.LineTo(p3);
        context.DrawPath(g, color, thickness);
    }
}

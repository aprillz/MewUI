namespace Aprillz.MewUI.Rendering;

/// <summary>Draws the drop shadow of a box around it and leaves the box itself as it was.</summary>
internal static class OuterBoxShadow
{
    /// <summary>
    /// Draws the shadow of <paramref name="shadowBounds"/> only where it falls outside <paramref name="box"/>,
    /// whose corners are <paramref name="boxRadius"/>.
    /// </summary>
    internal static void Draw(
        IGraphicsContext context,
        Rect box,
        double boxRadius,
        Rect shadowBounds,
        double shadowRadius,
        double blurRadius,
        Color color,
        double offsetY = 0)
    {
        if (color.A == 0 || blurRadius <= 0)
        {
            return;
        }

        // The shadow fills under the box too, where a translucent box or a backdrop read through it would show it.
        double reach = blurRadius * 2 + Math.Abs(offsetY);
        var outsideBox = new PathGeometry { FillRule = FillRule.EvenOdd };
        outsideBox.AddPath(PathGeometry.FromRect(shadowBounds.Inflate(reach, reach).Union(box)));
        outsideBox.AddPath(PathGeometry.FromRoundedRect(box, boxRadius));

        context.Save();
        try
        {
            context.SetClipPath(outsideBox);
            context.DrawBoxShadow(shadowBounds, shadowRadius, blurRadius, color, offsetY: offsetY);
        }
        finally
        {
            context.Restore();
        }
    }
}

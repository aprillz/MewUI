using System.Numerics;

namespace Aprillz.MewUI.Rendering;

/// <summary>
/// How much larger than its layout size text reaches the device along each of its own axes, so its glyphs can be
/// rasterized at the size they are seen at while the layout keeps its positions.
/// </summary>
internal readonly record struct TextRasterScale(float X, float Y)
{
    // Absorbs float noise in a transform, so one stable scale keeps hitting the same cached glyphs.
    private const float SCALE_STEPS = 1024f;
    // Past this em size glyphs are magnified from their raster rather than growing the atlas further.
    private const double MAX_EM_PX = 512;
    // Below this em size a glyph has no shape left to rasterize.
    private const double MIN_EM_PX = 4;

    public static TextRasterScale Identity => new(1f, 1f);

    public bool IsIdentity => X == 1f && Y == 1f;

    /// <summary>The scale <paramref name="transform"/> gives text whose em is <paramref name="emPx"/> device pixels.</summary>
    public static TextRasterScale Resolve(in Matrix3x2 transform, double emPx)
    {
        if (transform.M11 == 1f && transform.M22 == 1f && transform.M12 == 0f && transform.M21 == 0f)
        {
            return Identity;
        }

        return new TextRasterScale(
            ResolveAxis(MathF.Sqrt((transform.M11 * transform.M11) + (transform.M12 * transform.M12)), emPx),
            ResolveAxis(MathF.Sqrt((transform.M21 * transform.M21) + (transform.M22 * transform.M22)), emPx));
    }

    /// <summary>This scale reduced until a raster of the given base size fits <paramref name="maxExtentPx"/> on both axes.</summary>
    public TextRasterScale LimitedTo(int widthPx, int heightPx, int maxExtentPx)
        => new(LimitAxis(X, widthPx, maxExtentPx), LimitAxis(Y, heightPx, maxExtentPx));

    /// <summary>The whole pixels a raster of <paramref name="basePx"/> takes at <paramref name="scale"/>.</summary>
    public static int ScaledExtent(int basePx, float scale)
        => scale == 1f ? basePx : Math.Max(1, (int)Math.Ceiling(basePx * (double)scale));

    private static float ResolveAxis(float length, double emPx)
    {
        if (!float.IsFinite(length) || length <= 0f || emPx <= 0)
        {
            return 1f;
        }

        double minimum = Math.Min(1.0, MIN_EM_PX / emPx);
        double maximum = Math.Max(1.0, MAX_EM_PX / emPx);
        return MathF.Round((float)Math.Clamp(length, minimum, maximum) * SCALE_STEPS) / SCALE_STEPS;
    }

    private static float LimitAxis(float scale, int basePx, int maxExtentPx)
    {
        if (scale <= 1f || basePx <= 0 || basePx * (double)scale <= maxExtentPx)
        {
            return scale;
        }

        return MathF.Max(1f, MathF.Floor((float)((double)maxExtentPx / basePx) * SCALE_STEPS) / SCALE_STEPS);
    }
}

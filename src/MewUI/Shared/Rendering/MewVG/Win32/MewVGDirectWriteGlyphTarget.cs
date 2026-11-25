using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.DirectWrite;
using Aprillz.MewUI.Rendering.DirectWrite;

namespace Aprillz.MewUI.Rendering.MewVG;

/// <summary>
/// Turns the glyphs a DirectWrite layout places into atlas quads, rendering glyphs the atlas lacks at a quarter-pixel
/// offset and cutting each quad to the raster.
/// </summary>
internal sealed class MewVGDirectWriteGlyphTarget(MewVGGlyphRunBuilder builder) : IDirectWriteGlyphTarget
{
    // Glyph origins are kept to a quarter pixel each way, so a glyph has at most sixteen atlas entries.
    private const int SUBPIXEL_STEPS = 4;

    private MewVGGlyphAtlas _atlas = null!;
    private nint _factory;
    private float _pixelsPerDip;
    private TextRasterScale _rasterScale = TextRasterScale.Identity;
    private Color _textColor;
    private int _rasterWidthPx;
    private int _rasterHeightPx;
    private nint _lastFace;
    private float _lastEmSize;
    private object? _lastStrike;

    /// <summary>Whether a glyph placed since <see cref="Begin"/> came from colour layers, which may take the text colour.</summary>
    public bool PlacedColorGlyph { get; private set; }

    public void Begin(MewVGGlyphAtlas atlas, nint factory, float pixelsPerDip, int widthPx, int heightPx,
        TextRasterScale rasterScale, Color textColor)
    {
        _atlas = atlas;
        _factory = factory;
        _pixelsPerDip = pixelsPerDip;
        _rasterScale = rasterScale;
        _textColor = textColor;
        _rasterWidthPx = TextRasterScale.ScaledExtent(widthPx, rasterScale.X);
        _rasterHeightPx = TextRasterScale.ScaledExtent(heightPx, rasterScale.Y);
        _lastStrike = null;
        PlacedColorGlyph = false;
        builder.Reset();
    }

    public void Glyph(DWriteGlyphRunExtractor.GlyphRun run, int index, double penX, double penY, bool runHasColor)
    {
        // Under unequal axis scales a glyph is rendered from a whole pixel, since its analysis then carries a transform.
        bool fractional = _rasterScale.X == _rasterScale.Y;
        var (wholeX, stepX) = Quantize(penX, fractional);
        var (wholeY, stepY) = Quantize(penY, fractional);
        uint glyphKey = run.GlyphIndices[index] | ((uint)stepX << 16) | ((uint)stepY << 20);
        double fractionX = (double)stepX / SUBPIXEL_STEPS;
        double fractionY = (double)stepY / SUBPIXEL_STEPS;
        var strike = MonochromeStrike(run);

        if (runHasColor)
        {
            // A colour layer may take the text colour, so colour glyphs are kept per text colour.
            var colorStrike = MewVGDirectWriteStrikes.For(run.FontFace, run.FontEmSize, _pixelsPerDip, _textColor.ToArgb() | 0xFF000000u);
            if (_atlas.TryGet(colorStrike, glyphKey, out var colorGlyph, _rasterScale)
                || (!_atlas.TryGet(strike, glyphKey, out _, _rasterScale)
                    && DirectWriteTextRasterizer.TryRenderColorGlyph(_factory, run, index, _pixelsPerDip, _rasterScale,
                        fractionX, fractionY, _textColor, out var colorPixels)
                    && _atlas.TryAddColor(colorStrike, glyphKey, colorPixels.Pixels, colorPixels.Width, colorPixels.Height,
                        out colorGlyph, colorPixels.Left, colorPixels.Top, _rasterScale)))
            {
                PlacedColorGlyph = true;
                Add(colorGlyph, wholeX + colorGlyph.Left, wholeY + colorGlyph.Top);
                return;
            }
        }

        if (!_atlas.TryGet(strike, glyphKey, out var glyph, _rasterScale)
            && (!DirectWriteTextRasterizer.TryRenderGlyphCoverage(_factory, run, index, _pixelsPerDip, _rasterScale,
                    fractionX, fractionY, out var pixels)
                || !_atlas.TryAddCoverage(strike, glyphKey, pixels.Pixels, pixels.Width, pixels.Height,
                    out glyph, pixels.Left, pixels.Top, _rasterScale)))
        {
            return;
        }

        Add(glyph, wholeX + glyph.Left, wholeY + glyph.Top);
    }

    private object MonochromeStrike(DWriteGlyphRunExtractor.GlyphRun run)
    {
        if (_lastStrike is null || _lastFace != run.FontFace || _lastEmSize != run.FontEmSize)
        {
            _lastStrike = MewVGDirectWriteStrikes.For(run.FontFace, run.FontEmSize, _pixelsPerDip, 0);
            _lastFace = run.FontFace;
            _lastEmSize = run.FontEmSize;
        }

        return _lastStrike;
    }

    private static (int Whole, int Step) Quantize(double pen, bool fractional)
    {
        int whole;
        int step;
        if (fractional)
        {
            whole = (int)Math.Floor(pen);
            step = (int)Math.Round((pen - whole) * SUBPIXEL_STEPS);
            if (step == SUBPIXEL_STEPS)
            {
                whole++;
                step = 0;
            }
        }
        else
        {
            whole = (int)Math.Round(pen);
            step = 0;
        }

        return (whole, step);
    }

    private void Add(in MewVGAtlasGlyph glyph, int left, int top)
        => builder.AddPlaced(glyph, left, top, glyph.Width, glyph.Height, _rasterWidthPx, _rasterHeightPx, _atlas.IsLinear);
}

/// <summary>
/// The identities DirectWrite glyphs are kept by in a glyph atlas: a font face at one size and resolution, and for
/// colour glyphs one text colour. Each face is held so its address cannot pass to another face while glyphs are kept
/// under it.
/// </summary>
internal static class MewVGDirectWriteStrikes
{
    // Past this count every strike is let go; glyphs kept under the old ones are no longer found and age out of the atlas.
    private const int MAX_STRIKES = 1024;

    private static readonly Dictionary<StrikeKey, Strike> _strikes = new();
    private static readonly object _gate = new();

    /// <summary>The strike of <paramref name="face"/>; <paramref name="colorArgb"/> is zero for monochrome glyphs.</summary>
    public static object For(nint face, float emSize, float pixelsPerDip, uint colorArgb)
    {
        var key = new StrikeKey(face, emSize, pixelsPerDip, colorArgb);
        lock (_gate)
        {
            if (_strikes.TryGetValue(key, out var strike))
            {
                return strike;
            }

            if (_strikes.Count >= MAX_STRIKES)
            {
                foreach (var held in _strikes.Values)
                {
                    ComHelpers.Release(held.Face);
                }

                _strikes.Clear();
            }

            ComHelpers.AddRef(face);
            strike = new Strike(face);
            _strikes[key] = strike;
            return strike;
        }
    }

    private readonly record struct StrikeKey(nint Face, float EmSize, float PixelsPerDip, uint ColorArgb);

    private sealed class Strike(nint face)
    {
        public nint Face { get; } = face;
    }
}

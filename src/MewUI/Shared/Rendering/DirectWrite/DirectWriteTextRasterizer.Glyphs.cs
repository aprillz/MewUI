using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.DirectWrite;
using Aprillz.MewUI.Native.Structs;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.DirectWrite;

/// <summary>Takes the glyphs of a text laid out by <see cref="DirectWriteTextRasterizer.LayoutGlyphs"/>, one at a time.</summary>
internal interface IDirectWriteGlyphTarget
{
    /// <summary>
    /// Glyph <paramref name="index"/> of <paramref name="run"/> with its baseline origin at (<paramref name="penX"/>,
    /// <paramref name="penY"/>) raster pixels; <paramref name="runHasColor"/> when the run carries colour glyphs.
    /// </summary>
    void Glyph(DWriteGlyphRunExtractor.GlyphRun run, int index, double penX, double penY, bool runHasColor);
}

/// <summary>
/// The pixels of one glyph with their rows tightly packed, placed by <see cref="Left"/> and <see cref="Top"/> from the
/// whole pixel its origin was rendered past.
/// </summary>
internal readonly ref struct DirectWriteGlyphPixels
{
    public DirectWriteGlyphPixels(ReadOnlySpan<byte> pixels, int width, int height, int left, int top)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
        Left = left;
        Top = top;
    }

    public ReadOnlySpan<byte> Pixels { get; }

    public int Width { get; }

    public int Height { get; }

    public int Left { get; }

    public int Top { get; }
}

internal static unsafe partial class DirectWriteTextRasterizer
{
    // The pixels of the glyph rendered last, handed out until the next one.
    [ThreadStatic]
    private static byte[]? _glyphPixels;

    /// <summary>
    /// Lays <paramref name="text"/> out as <see cref="Rasterize"/> does and hands each glyph to <paramref name="target"/>
    /// instead of drawing it, with its origin in pixels of the raster enlarged by <paramref name="rasterScale"/>. False
    /// when no layout can be made or it holds a sideways run, whose glyphs do not advance along the line.
    /// </summary>
    internal static bool LayoutGlyphs(
        nint factory,
        DirectWriteFont font,
        ReadOnlySpan<char> text,
        int widthPx,
        int heightPx,
        TextAlignment horizontalAlignment,
        TextAlignment verticalAlignment,
        TextWrapping wrapping,
        TextTrimming trimming,
        float pixelsPerDip,
        TextInkInsetPx inkInset,
        double letterSpacing,
        TextRasterScale rasterScale,
        IDirectWriteGlyphTarget target)
    {
        widthPx = Math.Max(1, widthPx);
        heightPx = Math.Max(1, heightPx);
        if (factory == 0 || text.IsEmpty)
        {
            return false;
        }

        float scale = pixelsPerDip > 0 ? pixelsPerDip : 1f;
        var runScale = rasterScale == default ? TextRasterScale.Identity : rasterScale;
        nint textFormat = CreateTextFormat(factory, font, horizontalAlignment, verticalAlignment, wrapping);
        if (textFormat == 0)
        {
            return false;
        }

        nint textLayout = 0;
        try
        {
            int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)factory, text, textFormat,
                Math.Max(1, widthPx - inkInset.Left - inkInset.Right) / scale,
                Math.Max(1, heightPx - inkInset.Top - inkInset.Bottom) / scale,
                scale, useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0)
            {
                return false;
            }

            DirectWriteTextMeasure.ApplyCustomFontFallback(factory, textLayout, font);
            DirectWriteTextMeasure.ApplyLetterSpacing(textLayout, text.Length, letterSpacing);
            ApplyTrimming(factory, textFormat, textLayout, trimming);

            double insetX = Math.Round(inkInset.Left * (double)runScale.X);
            double insetY = Math.Round(inkInset.Top * (double)runScale.Y);
            double pixelsPerDipX = scale * (double)runScale.X;
            double pixelsPerDipY = scale * (double)runScale.Y;
            var runs = DWriteGlyphRunExtractor.Capture(textLayout, scale, retainFontFaces: true);
            try
            {
                foreach (var run in runs)
                {
                    if (run.IsSideways)
                    {
                        return false;
                    }
                }

                foreach (var run in runs)
                {
                    int count = Math.Min(run.GlyphIndices.Length, run.Advances.Length);
                    if (run.FontFace == 0 || count == 0)
                    {
                        continue;
                    }

                    bool hasColor = RunHasColor(factory, run);
                    // An odd bidi level lays the run out leftwards from its origin.
                    bool rightToLeft = (run.BidiLevel & 1) != 0;
                    double penY = insetY + (run.BaselineOriginY * pixelsPerDipY);
                    double advance = 0;
                    for (int index = 0; index < count; index++)
                    {
                        double originX = rightToLeft ? run.BaselineOriginX - advance : run.BaselineOriginX + advance;
                        target.Glyph(run, index, insetX + (originX * pixelsPerDipX), penY, hasColor);
                        advance += run.Advances[index];
                    }
                }

                return true;
            }
            finally
            {
                foreach (var run in runs)
                {
                    run.Dispose();
                }
            }
        }
        finally
        {
            ComHelpers.Release(textLayout);
            ComHelpers.Release(textFormat);
        }
    }

    /// <summary>
    /// Renders glyph <paramref name="index"/> of <paramref name="run"/> at its final size as 8-bit coverage, its origin
    /// <paramref name="fractionX"/> and <paramref name="fractionY"/> raster pixels past a whole pixel. False when the
    /// glyph has no pixels.
    /// </summary>
    internal static bool TryRenderGlyphCoverage(nint factory, DWriteGlyphRunExtractor.GlyphRun run, int index,
        float pixelsPerDip, TextRasterScale rasterScale, double fractionX, double fractionY, out DirectWriteGlyphPixels pixels)
    {
        pixels = default;
        fixed (ushort* glyphIndices = run.GlyphIndices)
        fixed (float* advances = run.Advances)
        fixed (DWRITE_GLYPH_OFFSET* offsets = run.Offsets)
        {
            var glyphRun = SingleGlyphRun(run, glyphIndices, advances, offsets, index);
            int hr = CreateGlyphAnalysis(factory, in glyphRun, pixelsPerDip, rasterScale, fractionX, fractionY, out nint analysis);
            if (hr < 0 || analysis == 0)
            {
                return false;
            }

            try
            {
                if (!TryReadTexture(analysis, out var bounds, out var texture))
                {
                    return false;
                }

                int width = bounds.right - bounds.left;
                int height = bounds.bottom - bounds.top;
                var coverage = Scratch(ref _glyphPixels, width * height, clear: false);
                for (int pixel = 0, source = 0; pixel < coverage.Length; pixel++, source += 3)
                {
                    coverage[pixel] = (byte)((texture[source] + texture[source + 1] + texture[source + 2]) / 3);
                }

                pixels = new DirectWriteGlyphPixels(coverage, width, height, bounds.left, bounds.top);
                return true;
            }
            finally
            {
                DWriteGlyphRunAnalysis.Release(analysis);
            }
        }
    }

    /// <summary>
    /// Renders glyph <paramref name="index"/> of <paramref name="run"/> from its colour layers as premultiplied BGRA,
    /// placed as <see cref="TryRenderGlyphCoverage"/> places coverage. A layer that takes the text colour is painted in
    /// <paramref name="textColor"/> at full opacity, the text's own opacity being applied when the glyph is drawn. False
    /// when the glyph has no colour layers.
    /// </summary>
    internal static bool TryRenderColorGlyph(nint factory, DWriteGlyphRunExtractor.GlyphRun run, int index,
        float pixelsPerDip, TextRasterScale rasterScale, double fractionX, double fractionY, Color textColor,
        out DirectWriteGlyphPixels pixels)
    {
        pixels = default;
        fixed (ushort* glyphIndices = run.GlyphIndices)
        fixed (float* advances = run.Advances)
        fixed (DWRITE_GLYPH_OFFSET* offsets = run.Offsets)
        {
            var glyphRun = SingleGlyphRun(run, glyphIndices, advances, offsets, index);
            int hr = DWriteColorGlyphRun.Translate((IDWriteFactory*)factory, 0, 0, in glyphRun,
                MEASURING_MODE, colorPaletteIndex: 0, out nint layers);
            if (hr < 0 || layers == 0)
            {
                return false;
            }

            var painted = new List<ColorLayer>();
            try
            {
                double pixelsPerDipX = pixelsPerDip * (double)rasterScale.X;
                double pixelsPerDipY = pixelsPerDip * (double)rasterScale.Y;
                while (DWriteColorGlyphRun.MoveNext(layers))
                {
                    var layer = DWriteColorGlyphRun.GetCurrentRun(layers);
                    if (layer is null)
                    {
                        break;
                    }

                    int layerHr = CreateGlyphAnalysis(factory, in layer->glyphRun, pixelsPerDip, rasterScale,
                        fractionX + (layer->baselineOriginX * pixelsPerDipX), fractionY + (layer->baselineOriginY * pixelsPerDipY),
                        out nint analysis);
                    if (layerHr < 0 || analysis == 0)
                    {
                        continue;
                    }

                    if (DWriteGlyphRunAnalysis.GetAlphaTextureBounds(analysis, DWRITE_TEXTURE_TYPE.CLEARTYPE_3x1, out var bounds) < 0
                        || bounds.right <= bounds.left || bounds.bottom <= bounds.top)
                    {
                        DWriteGlyphRunAnalysis.Release(analysis);
                        continue;
                    }

                    var layerColor = layer->paletteIndex == DWriteColorGlyphRun.USE_TEXT_COLOR
                        ? new DWRITE_COLOR_F { r = textColor.R / 255f, g = textColor.G / 255f, b = textColor.B / 255f, a = 1f }
                        : layer->runColor;
                    painted.Add(new ColorLayer(analysis, bounds, layerColor));
                }

                if (painted.Count == 0)
                {
                    return false;
                }

                var union = painted[0].Bounds;
                foreach (var layer in painted)
                {
                    union.left = Math.Min(union.left, layer.Bounds.left);
                    union.top = Math.Min(union.top, layer.Bounds.top);
                    union.right = Math.Max(union.right, layer.Bounds.right);
                    union.bottom = Math.Max(union.bottom, layer.Bounds.bottom);
                }

                int width = union.right - union.left;
                int height = union.bottom - union.top;
                var plane = new float[width * height * 4];
                foreach (var layer in painted)
                {
                    PaintGlyphLayer(layer, union, width, plane);
                }

                var bgra = Scratch(ref _glyphPixels, width * height * 4, clear: false);
                for (int pixel = 0; pixel < bgra.Length; pixel += 4)
                {
                    float alpha = plane[pixel + 3];
                    bgra[pixel] = ToByte(plane[pixel + 2] * alpha);
                    bgra[pixel + 1] = ToByte(plane[pixel + 1] * alpha);
                    bgra[pixel + 2] = ToByte(plane[pixel] * alpha);
                    bgra[pixel + 3] = ToByte(alpha);
                }

                pixels = new DirectWriteGlyphPixels(bgra, width, height, union.left, union.top);
                return true;
            }
            finally
            {
                foreach (var layer in painted)
                {
                    DWriteGlyphRunAnalysis.Release(layer.Analysis);
                }

                ComHelpers.Release(layers);
            }
        }
    }

    private static bool RunHasColor(nint factory, DWriteGlyphRunExtractor.GlyphRun run)
    {
        fixed (ushort* glyphIndices = run.GlyphIndices)
        fixed (float* advances = run.Advances)
        fixed (DWRITE_GLYPH_OFFSET* offsets = run.Offsets)
        {
            var glyphRun = new DWRITE_GLYPH_RUN
            {
                fontFace = run.FontFace,
                fontEmSize = run.FontEmSize,
                glyphCount = (uint)run.GlyphIndices.Length,
                glyphIndices = glyphIndices,
                glyphAdvances = advances,
                glyphOffsets = run.Offsets.Length == run.GlyphIndices.Length ? offsets : null,
                isSideways = run.IsSideways ? 1 : 0,
                bidiLevel = run.BidiLevel,
            };

            int hr = DWriteColorGlyphRun.Translate((IDWriteFactory*)factory, run.BaselineOriginX, run.BaselineOriginY,
                in glyphRun, MEASURING_MODE, colorPaletteIndex: 0, out nint layers);
            if (hr < 0 || layers == 0)
            {
                return false;
            }

            ComHelpers.Release(layers);
            return true;
        }
    }

    private static DWRITE_GLYPH_RUN SingleGlyphRun(DWriteGlyphRunExtractor.GlyphRun run,
        ushort* glyphIndices, float* advances, DWRITE_GLYPH_OFFSET* offsets, int index)
        => new()
        {
            fontFace = run.FontFace,
            fontEmSize = run.FontEmSize,
            glyphCount = 1,
            glyphIndices = glyphIndices + index,
            glyphAdvances = advances + index,
            glyphOffsets = run.Offsets.Length == run.GlyphIndices.Length ? offsets + index : null,
            isSideways = run.IsSideways ? 1 : 0,
            bidiLevel = run.BidiLevel,
        };

    /// <summary>
    /// Creates the analysis of a single glyph placed <paramref name="fractionX"/> and <paramref name="fractionY"/> raster
    /// pixels past the raster origin. Under unequal axis scales the analysis carries a transform and is made at the origin,
    /// so the fractions are not used.
    /// </summary>
    private static int CreateGlyphAnalysis(nint factory, in DWRITE_GLYPH_RUN glyphRun, float pixelsPerDip,
        TextRasterScale rasterScale, double fractionX, double fractionY, out nint analysis)
    {
        // Grid fitting follows pixels per dip, so the vertical scale goes there for glyphs fitted at their final size.
        float finalPixelsPerDip = pixelsPerDip * rasterScale.Y;
        if (rasterScale.X == rasterScale.Y)
        {
            return DWriteGlyphRunAnalysis.Create((IDWriteFactory*)factory, in glyphRun, finalPixelsPerDip,
                RENDERING_MODE, MEASURING_MODE, (float)(fractionX / finalPixelsPerDip), (float)(fractionY / finalPixelsPerDip),
                out analysis);
        }

        var transform = new DWRITE_MATRIX { m11 = rasterScale.X / rasterScale.Y, m22 = 1f };
        return DWriteGlyphRunAnalysis.Create((IDWriteFactory*)factory, in glyphRun, finalPixelsPerDip, in transform,
            RENDERING_MODE, MEASURING_MODE, 0, 0, out analysis);
    }

    private static bool TryReadTexture(nint analysis, out RECT bounds, out Span<byte> texture)
    {
        texture = default;
        // The 3x1 texture is the only one a subpixel rendering mode produces.
        if (DWriteGlyphRunAnalysis.GetAlphaTextureBounds(analysis, DWRITE_TEXTURE_TYPE.CLEARTYPE_3x1, out bounds) < 0
            || bounds.right <= bounds.left || bounds.bottom <= bounds.top)
        {
            return false;
        }

        texture = Scratch(ref _runTexture, (bounds.right - bounds.left) * (bounds.bottom - bounds.top) * 3, clear: false);
        return DWriteGlyphRunAnalysis.CreateAlphaTexture(analysis, DWRITE_TEXTURE_TYPE.CLEARTYPE_3x1, in bounds, texture) >= 0;
    }

    /// <summary>Composites one colour layer over <paramref name="plane"/>, which spans <paramref name="union"/>.</summary>
    private static void PaintGlyphLayer(in ColorLayer layer, RECT union, int planeWidth, float[] plane)
    {
        int width = layer.Bounds.right - layer.Bounds.left;
        int height = layer.Bounds.bottom - layer.Bounds.top;
        var texture = Scratch(ref _runTexture, width * height * 3, clear: false);
        var bounds = layer.Bounds;
        if (DWriteGlyphRunAnalysis.CreateAlphaTexture(layer.Analysis, DWRITE_TEXTURE_TYPE.CLEARTYPE_3x1, in bounds, texture) < 0)
        {
            return;
        }

        int offsetX = bounds.left - union.left;
        int offsetY = bounds.top - union.top;
        for (int row = 0; row < height; row++)
        {
            int sourceRow = row * width * 3;
            int targetRow = (offsetY + row) * planeWidth;
            for (int column = 0; column < width; column++)
            {
                int source = sourceRow + (column * 3);
                float sourceAlpha = (texture[source] + texture[source + 1] + texture[source + 2]) / (3f * 255f) * layer.Color.a;
                if (sourceAlpha > 0)
                {
                    CompositeOver(plane, (targetRow + offsetX + column) * 4, layer.Color.r, layer.Color.g, layer.Color.b, sourceAlpha);
                }
            }
        }
    }

    private readonly record struct ColorLayer(nint Analysis, RECT Bounds, DWRITE_COLOR_F Color);
}

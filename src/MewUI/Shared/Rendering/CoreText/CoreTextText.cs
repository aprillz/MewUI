using System.Runtime.InteropServices;

using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.CoreText;

internal static unsafe partial class CoreTextText
{
    private const int CTFontOrientationHorizontal = 0;
    // CoreGraphics bitmap format: BGRA premultiplied (little endian).
    private const uint kCGImageAlphaPremultipliedFirst = 2;

    private const uint kCGBitmapByteOrder32Little = 2u << 12;
    private const uint kCGBitmapInfo = kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little;

    internal static double GetRasterBaseline(CoreTextFont font, uint dpi)
    {
        uint actualDpi = dpi == 0 ? 96u : dpi;
        nint ctFont = font.GetFontRef(actualDpi);
        return ctFont == 0 ? font.Ascent : CTFontGetAscent(ctFont) / (actualDpi / 96.0);
    }

    public static TextBitmap Rasterize(
        CoreTextFont font,
        ReadOnlySpan<char> text,
        int widthPx,
        int heightPx,
        uint dpi,
        Color color,
        TextAlignment horizontalAlignment,
        TextAlignment verticalAlignment,
        TextWrapping wrapping,
        int wrapWidthPx = 0,
        TextTrimming trimming = TextTrimming.None,
        TextInkInsetPx inset = default,
        double letterSpacingPx = 0)
    {
        widthPx = Math.Max(1, widthPx);
        heightPx = Math.Max(1, heightPx);

        var ctFont = font.GetFontRef(dpi);
        if (text.IsEmpty || ctFont == 0)
        {
            return new TextBitmap(1, 1, new byte[4]);
        }

        // Text is still aligned to the original widthPx boundary; the extra pixels are transparent.
        int alignWidthPx = widthPx;
        (widthPx, heightPx) = GetBitmapSizePx(widthPx, heightPx, dpi, inset);

        int stride = checked(widthPx * 4);
        var data = new byte[checked(stride * heightPx)];

        double outerSpacingPx = _letterSpacingPx;
        _letterSpacingPx = letterSpacingPx;
        try
        {
            if (!RasterizeCore(ctFont, text, widthPx, heightPx, alignWidthPx,
                              color, horizontalAlignment, verticalAlignment,
                              wrapping, wrapWidthPx, trimming, inset, data))
            {
                return new TextBitmap(1, 1, new byte[4]);
            }
        }
        finally
        {
            _letterSpacingPx = outerSpacingPx;
        }

        return new TextBitmap(widthPx, heightPx, data);
    }

    /// <summary>
    /// Rasterizes text into a caller-supplied buffer, avoiding the per-call <c>byte[]</c>
    /// allocation that <see cref="Rasterize"/> incurs. Used by owner-keyed text caches that
    /// reuse a single buffer per TextBlock instance even when the text content mutates.
    /// </summary>
    /// <remarks>
    /// <c>destBuffer</c> receives BGRA premultiplied pixels and must hold the bitmap
    /// <see cref="GetBitmapSizePx"/> reports; bytes beyond the rasterized region are not modified.
    /// <c>actualWidthPx</c> and <c>actualHeightPx</c> receive that bitmap size - the same values
    /// <see cref="Rasterize"/> would return - used for both the GPU upload extent and the
    /// image-pattern UV math. Returns false on any failure (bad font, empty text, buffer too
    /// small, CG init fail).
    /// </remarks>
    public static bool RasterizeInto(
        CoreTextFont font,
        ReadOnlySpan<char> text,
        int widthPx,
        int heightPx,
        uint dpi,
        Color color,
        TextAlignment horizontalAlignment,
        TextAlignment verticalAlignment,
        TextWrapping wrapping,
        int wrapWidthPx,
        TextTrimming trimming,
        TextInkInsetPx inset,
        double letterSpacingPx,
        byte[] destBuffer,
        out int actualWidthPx,
        out int actualHeightPx)
    {
        actualWidthPx = 0;
        actualHeightPx = 0;
        ArgumentNullException.ThrowIfNull(destBuffer);

        widthPx = Math.Max(1, widthPx);
        heightPx = Math.Max(1, heightPx);

        var ctFont = font.GetFontRef(dpi);
        if (text.IsEmpty || ctFont == 0)
        {
            return false;
        }

        int alignWidthPx = widthPx;
        (widthPx, heightPx) = GetBitmapSizePx(widthPx, heightPx, dpi, inset);

        int stride = checked(widthPx * 4);
        int required = checked(stride * heightPx);
        if (destBuffer.Length < required)
        {
            return false;
        }

        double outerSpacingPx = _letterSpacingPx;
        _letterSpacingPx = letterSpacingPx;
        try
        {
            if (!RasterizeCore(ctFont, text, widthPx, heightPx, alignWidthPx,
                              color, horizontalAlignment, verticalAlignment,
                              wrapping, wrapWidthPx, trimming, inset, destBuffer))
            {
                return false;
            }
        }
        finally
        {
            _letterSpacingPx = outerSpacingPx;
        }

        actualWidthPx = widthPx;
        actualHeightPx = heightPx;
        return true;
    }

    /// <summary>
    /// Bitmap size for a run box of the given size: two DIP of trailing antialiasing room plus the ink
    /// inset on every side.
    /// </summary>
    public static (int WidthPx, int HeightPx) GetBitmapSizePx(int widthPx, int heightPx, uint dpi, TextInkInsetPx inset)
    {
        int aaExtra = (int)Math.Ceiling(dpi / 96.0 * 2);
        return (checked(widthPx + aaExtra + inset.Left + inset.Right), checked(heightPx + inset.Top + inset.Bottom));
    }

    /// <summary>
    /// Ink of a single-line run that falls outside its run box, in device-independent units: past the
    /// pen origin on the left, past <paramref name="boxWidth"/> on the right, and past the font's
    /// ascent/descent band. Glyphs sit at their advance positions in the font the run is drawn with,
    /// <paramref name="letterSpacingPx"/> after each; code units that font has no glyph for contribute nothing.
    /// </summary>
    public static TextInkOverhang MeasureRunInk(CoreTextFont font, ReadOnlySpan<char> text, uint dpi, double boxWidth,
        double letterSpacingPx = 0)
    {
        const int STACK_LIMIT = 128;
        var ctFont = font.GetFontRef(dpi);
        if (text.IsEmpty || ctFont == 0)
        {
            return TextInkOverhang.None;
        }

        Span<ushort> glyphs = text.Length <= STACK_LIMIT ? stackalloc ushort[text.Length] : new ushort[text.Length];
        Span<CGRect> rects = text.Length <= STACK_LIMIT ? stackalloc CGRect[text.Length] : new CGRect[text.Length];
        Span<CGSize> advances = text.Length <= STACK_LIMIT ? stackalloc CGSize[text.Length] : new CGSize[text.Length];
        fixed (char* characters = text)
        fixed (ushort* glyphPointer = glyphs)
        fixed (CGRect* rectPointer = rects)
        fixed (CGSize* advancePointer = advances)
        {
            // Missing glyphs come back as zero, which the loop below skips.
            _ = CTFontGetGlyphsForCharacters(ctFont, characters, glyphPointer, (nuint)text.Length);
            CTFontGetBoundingRectsForGlyphs(ctFont, CTFontOrientationHorizontal, glyphPointer, rectPointer, (nuint)text.Length);
            CTFontGetAdvancesForGlyphs(ctFont, CTFontOrientationHorizontal, glyphPointer, advancePointer, (nuint)text.Length);
        }

        double ascent = CTFontGetAscent(ctFont);
        double descent = CTFontGetDescent(ctFont);
        double inkLeft = 0;
        double inkRight = 0;
        double above = 0;
        double below = 0;
        double pen = 0;
        // Bounding rects are in glyph space with y up from the baseline.
        for (int index = 0; index < text.Length; index++)
        {
            if (glyphs[index] == 0)
            {
                continue;
            }

            ref readonly var rect = ref rects[index];
            if (rect.size.width > 0)
            {
                inkLeft = Math.Min(inkLeft, pen + rect.origin.x);
                inkRight = Math.Max(inkRight, pen + rect.origin.x + rect.size.width);
                above = Math.Max(above, rect.origin.y + rect.size.height - ascent);
                below = Math.Max(below, -rect.origin.y - descent);
            }
            pen += advances[index].width + letterSpacingPx;
        }

        double scale = dpi / 96.0;
        return TextInkOverhang.FromEdges(-inkLeft / scale, above / scale, inkRight / scale - boxWidth, below / scale);
    }

    /// <summary>
    /// Shared rasterization core used by both <see cref="Rasterize"/> and
    /// <see cref="RasterizeInto"/>. <paramref name="data"/> may be larger than
    /// <c>widthPx * heightPx * 4</c>; only the leading region is written.
    /// </summary>
    private static bool RasterizeCore(
        nint ctFont,
        ReadOnlySpan<char> text,
        int widthPx,
        int heightPx,
        int alignWidthPx,
        Color color,
        TextAlignment horizontalAlignment,
        TextAlignment verticalAlignment,
        TextWrapping wrapping,
        int wrapWidthPx,
        TextTrimming trimming,
        TextInkInsetPx inset,
        byte[] data)
    {
        int stride = widthPx * 4;

        fixed (byte* pData = data)
        {
            var colorspace = CGColorSpaceCreateDeviceRGB();
            if (colorspace == 0)
            {
                return false;
            }

            var ctx = CGBitmapContextCreate(pData, (nuint)widthPx, (nuint)heightPx, 8, (nuint)stride, colorspace, kCGBitmapInfo);
            CGColorSpaceRelease(colorspace);

            if (ctx == 0)
            {
                return false;
            }

            try
            {
                // Clear to transparent.
                CGContextClearRect(ctx, new CGRect(0, 0, widthPx, heightPx));

                // Enable anti-aliasing.
                CGContextSetShouldAntialias(ctx, true);
                CGContextSetAllowsAntialiasing(ctx, true);
                // Disable subpixel font smoothing: rendering onto a transparent background
                // causes RGB channel spread that produces color fringing and visually bolder
                // text when alpha-composited later. Use grayscale AA only.
                CGContextSetAllowsFontSmoothing(ctx, false);
                CGContextSetShouldSmoothFonts(ctx, false);
                CGContextSetShouldSubpixelPositionFonts(ctx, true);
                CGContextSetShouldSubpixelQuantizeFonts(ctx, true);

                // Fill with requested color.
                CGContextSetRGBFillColor(ctx, color.R / 255.0, color.G / 255.0, color.B / 255.0, color.A / 255.0);

                LayoutLines(ctFont, text, heightPx, alignWidthPx, horizontalAlignment, verticalAlignment,
                    wrapping, wrapWidthPx, trimming, inset, new BitmapLineTarget(ctx, heightPx));
                return true;
            }
            finally
            {
                CGContextRelease(ctx);
            }
        }
    }

    /// <summary>
    /// Breaks text into lines, trims and aligns them in a raster of <paramref name="heightPx"/> rows, and hands each
    /// line to <paramref name="target"/> with its pen origin measured from the raster's top-left.
    /// </summary>
    private static void LayoutLines(
        nint ctFont,
        ReadOnlySpan<char> text,
        int heightPx,
        int alignWidthPx,
        TextAlignment horizontalAlignment,
        TextAlignment verticalAlignment,
        TextWrapping wrapping,
        int wrapWidthPx,
        TextTrimming trimming,
        TextInkInsetPx inset,
        ICoreTextLineTarget target)
    {
        var metrics = GetLineMetrics(ctFont);
        // The run box sits inset inside a bitmap grown for glyph ink overhang.
        int innerHeightPx = heightPx - inset.Top - inset.Bottom;
        if (wrapping == TextWrapping.Wrap && wrapWidthPx > 0 && alignWidthPx > wrapWidthPx)
        {
            alignWidthPx = wrapWidthPx;
        }

        int lineWidthPx = wrapping == TextWrapping.Wrap && wrapWidthPx > 0 ? wrapWidthPx : alignWidthPx;

        // Build lines: untrimmed for comparison, trimmed for rendering.
        var linesNoTrim = BuildLines(ctFont, text, lineWidthPx, wrapping);
        var lines = trimming == TextTrimming.CharacterEllipsis
            ? BuildLines(ctFont, text, lineWidthPx, wrapping, trimming)
            : linesNoTrim;

        // Wrap + Ellipsis: if lines exceed available height, trim last visible line.
        bool wrapOverflowTrimmed = false;
        if (trimming == TextTrimming.CharacterEllipsis && wrapping != TextWrapping.NoWrap)
        {
            int maxVisibleLines = Math.Max(1, (int)(innerHeightPx / metrics.LineHeight));
            if (lines.Count > maxVisibleLines)
            {
                lines.Lines.RemoveRange(maxVisibleLines, lines.Count - maxVisibleLines);

                int lastIdx = lines.Count - 1;
                var lastLine = lines[lastIdx];
                if (lastLine.Length > 0)
                {
                    var lineText = text.Slice(lastLine.Start, lastLine.Length);
                    double ellipsisW = MeasureRunWidth(ctFont, "...");
                    double maxTextW = Math.Max(0, lineWidthPx - ellipsisW);

                    // Trim text directly to fit within (lineWidthPx - ellipsisW).
                    // Don't use TrimLineWithEllipsis here because its "text fits" fast path
                    // omits the ellipsis width, which we always need for wrap overflow.
                    int trimLen = lastLine.Length;
                    double textW = MeasureRunWidth(ctFont, lineText);
                    if (textW > maxTextW)
                    {
                        // Estimation-based approach: avgCharWidth → estimatedLen
                        double avgChar = textW / trimLen;
                        trimLen = Math.Clamp((int)(maxTextW / avgChar), 0, lastLine.Length);
                        textW = trimLen > 0 ? MeasureRunWidth(ctFont, lineText.Slice(0, trimLen)) : 0;

                        if (textW > maxTextW)
                        {
                            while (trimLen > 0 && textW > maxTextW)
                            {
                                trimLen--;
                                textW = trimLen > 0 ? MeasureRunWidth(ctFont, lineText.Slice(0, trimLen)) : 0;
                            }
                        }
                        else
                        {
                            while (trimLen < lastLine.Length)
                            {
                                double next = MeasureRunWidth(ctFont, lineText.Slice(0, trimLen + 1));
                                if (next > maxTextW) break;
                                trimLen++;
                                textW = next;
                            }
                        }
                    }

                    lines.Lines[lastIdx] = new LineEntry(lastLine.Start, trimLen, textW + ellipsisW);
                }
                wrapOverflowTrimmed = true;
            }
        }

        // CoreGraphics uses bottom-left origin. We'll compute baselines from top.
        double totalHeight = lines.Count * metrics.LineHeight;
        double topY = verticalAlignment switch
        {
            TextAlignment.Center => (innerHeightPx - totalHeight) / 2.0,
            TextAlignment.Bottom => innerHeightPx - totalHeight,
            _ => 0.0
        } + inset.Top;

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            // Align text to the original content width (alignWidthPx), not the expanded
            // bitmap width (widthPx). The extra bitmap pixels (aaExtra) provide room for
            // anti-aliasing and glyph overhang on the trailing edge.
            double x = horizontalAlignment switch
            {
                TextAlignment.Center => (alignWidthPx - line.Width) / 2.0,
                TextAlignment.Right => Math.Max(0, alignWidthPx - line.Width - 1.0),
                _ => 0.0
            } + inset.Left;

            // Baseline in "top-left" coordinates.
            // Leading trim is handled centrally by GraphicsContextBase.
            double baselineTop = topY + metrics.Ascent + i * metrics.LineHeight;

            if (line.Length > 0)
            {
                target.Line(ctFont, text.Slice(line.Start, line.Length), x, baselineTop);
            }

            // Detect if this line needs an ellipsis.
            bool wasTrimmed;
            if (wrapOverflowTrimmed && i == lines.Count - 1)
                wasTrimmed = true;
            else
                wasTrimmed = i < linesNoTrim.Count && line.Length < linesNoTrim[i].Length;

            if (wasTrimmed)
            {
                double textWidth = line.Length > 0 ? MeasureRunWidth(ctFont, text.Slice(line.Start, line.Length)) : 0;
                target.Line(ctFont, "...", x + textWidth, baselineTop);
            }
        }
    }

    /// <summary>Draws each line through CoreText into a bitmap context, whose origin is its bottom-left.</summary>
    private sealed class BitmapLineTarget(nint context, int heightPx) : ICoreTextLineTarget
    {
        public void Line(nint ctFont, ReadOnlySpan<char> text, double x, double baselineTop)
            => DrawLineGlyphs(context, ctFont, text, x, heightPx - baselineTop);
    }

    /// <summary>
    /// Lays text out as <see cref="Rasterize"/> does in a raster of the size it reports, handing each line to
    /// <paramref name="target"/>; false when the font cannot lay it out.
    /// </summary>
    public static bool Layout(
        CoreTextFont font,
        ReadOnlySpan<char> text,
        int widthPx,
        int heightPx,
        uint dpi,
        TextAlignment horizontalAlignment,
        TextAlignment verticalAlignment,
        TextWrapping wrapping,
        int wrapWidthPx,
        TextTrimming trimming,
        TextInkInsetPx inset,
        double letterSpacingPx,
        ICoreTextLineTarget target,
        out int rasterWidthPx,
        out int rasterHeightPx)
    {
        widthPx = Math.Max(1, widthPx);
        heightPx = Math.Max(1, heightPx);
        (rasterWidthPx, rasterHeightPx) = GetBitmapSizePx(widthPx, heightPx, dpi, inset);
        var ctFont = font.GetFontRef(dpi);
        if (text.IsEmpty || ctFont == 0)
        {
            return false;
        }

        double outerSpacingPx = _letterSpacingPx;
        _letterSpacingPx = letterSpacingPx;
        try
        {
            LayoutLines(ctFont, text, rasterHeightPx, widthPx, horizontalAlignment, verticalAlignment,
                wrapping, wrapWidthPx, trimming, inset, target);
        }
        finally
        {
            _letterSpacingPx = outerSpacingPx;
        }

        return true;
    }

    /// <summary>
    /// Shapes one line as drawing does and hands each glyph to <paramref name="sink"/> with the font of its run and
    /// its pen position relative to the line's origin, y growing down. Letter spacing is the calling entry point's.
    /// </summary>
    public static void ForEachLineGlyph(nint baseFont, ReadOnlySpan<char> text, ICoreTextGlyphSink sink)
    {
        if (text.IsEmpty)
        {
            return;
        }

        nint line = AcquireLine(baseFont, text);
        if (line == 0) return;

        const int STACK_LIMIT = 128;
        Span<ushort> stackGlyphs = stackalloc ushort[STACK_LIMIT];
        Span<CGPoint> stackPositions = stackalloc CGPoint[STACK_LIMIT];
        try
        {
            nint runs = CTLineGetGlyphRuns(line);
            nint runCount = runs == 0 ? 0 : CFArrayGetCount(runs);
            for (nint runIndex = 0; runIndex < runCount; runIndex++)
            {
                nint run = CFArrayGetValueAtIndex(runs, runIndex);
                nint glyphCount = CTRunGetGlyphCount(run);
                if (glyphCount <= 0)
                {
                    continue;
                }

                nint runFont = CFDictionaryGetValue(CTRunGetAttributes(run), _kCTFontAttributeName);
                if (runFont == 0)
                {
                    runFont = baseFont;
                }

                Span<ushort> glyphs = glyphCount <= STACK_LIMIT ? stackGlyphs[..(int)glyphCount] : new ushort[glyphCount];
                Span<CGPoint> positions = glyphCount <= STACK_LIMIT ? stackPositions[..(int)glyphCount] : new CGPoint[glyphCount];
                fixed (ushort* glyphPointer = glyphs)
                fixed (CGPoint* positionPointer = positions)
                {
                    CTRunGetGlyphs(run, new CFRange(0, 0), glyphPointer);
                    CTRunGetPositions(run, new CFRange(0, 0), positionPointer);
                }

                for (int index = 0; index < glyphs.Length; index++)
                {
                    sink.Glyph(runFont, glyphs[index], positions[index].x, -positions[index].y);
                }
            }
        }
        finally
        {
            CFRelease(line);
        }
    }

    /// <summary>A glyph's ink box in glyph space, y up from the baseline; empty for a glyph without ink.</summary>
    public static CoreTextGlyphBounds GetGlyphBounds(nint font, ushort glyph)
    {
        CGRect bounds;
        CTFontGetBoundingRectsForGlyphs(font, CTFontOrientationHorizontal, &glyph, &bounds, 1);
        return new CoreTextGlyphBounds(bounds.origin.x, bounds.origin.y, bounds.size.width, bounds.size.height);
    }

    /// <summary>
    /// Draws single glyphs through one reused bitmap context per pixel format. The pixels of a drawn glyph stay valid
    /// until the next glyph is drawn.
    /// </summary>
    internal sealed class GlyphRasterizer : IDisposable
    {
        // An empty texel ring keeps the glyph's antialiased edge inside its own bitmap.
        private const int PADDING = 1;
        private const uint COLOR_GLYPHS_TRAIT = 1u << 13;

        private readonly Surface _coverage = new(color: false);
        private readonly Surface _color = new(color: true);
        private byte[] _pixels = [];

        /// <summary>
        /// Draws a glyph whose ink box is <paramref name="bounds"/> enlarged by <paramref name="scale"/>, with its pen
        /// at the given fraction of a raster pixel; a glyph without ink gives an empty bitmap.
        /// </summary>
        public bool TryRasterize(nint font, ushort glyph, CoreTextGlyphBounds bounds, double offsetX, double offsetY,
            TextRasterScale scale, out CoreTextGlyphBitmap bitmap)
        {
            bitmap = default;
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return true;
            }

            // The pen sits offsetY below the baseline the bounds are measured from.
            int left = (int)Math.Floor((bounds.X * scale.X) + offsetX) - PADDING;
            int right = (int)Math.Ceiling(((bounds.X + bounds.Width) * scale.X) + offsetX) + PADDING;
            int bottomUp = (int)Math.Floor((bounds.Y * scale.Y) - offsetY) - PADDING;
            int topUp = (int)Math.Ceiling(((bounds.Y + bounds.Height) * scale.Y) - offsetY) + PADDING;
            int width = right - left;
            int height = topUp - bottomUp;
            bool color = (CTFontGetSymbolicTraits(font) & COLOR_GLYPHS_TRAIT) != 0;
            var surface = color ? _color : _coverage;
            if (!surface.Ensure(width, height))
            {
                return false;
            }

            surface.Clear(width, height);
            var position = new CGPoint((offsetX - left) / scale.X, (-offsetY - bottomUp) / scale.Y);
            CGContextSaveGState(surface.Context);
            CGContextScaleCTM(surface.Context, scale.X, scale.Y);
            CTFontDrawGlyphs(font, &glyph, &position, 1, surface.Context);
            CGContextRestoreGState(surface.Context);

            int byteCount = width * height * surface.BytesPerPixel;
            if (_pixels.Length < byteCount)
            {
                _pixels = new byte[Math.Max(byteCount, _pixels.Length * 2)];
            }

            surface.CopyTo(width, height, _pixels);
            bitmap = new CoreTextGlyphBitmap(_pixels, width, height, left, -topUp, color);
            return true;
        }

        public void Dispose()
        {
            _coverage.Dispose();
            _color.Dispose();
        }

        /// <summary>
        /// A bitmap context over native memory, grown to the largest glyph drawn so far. A glyph is drawn in its
        /// lower left corner, which is the end of the memory since the context's first row is its top.
        /// </summary>
        private sealed class Surface(bool color) : IDisposable
        {
            private const uint IMAGE_ALPHA_ONLY = 7;
            private const int MIN_SIZE = 64;

            private byte* _data;
            private int _width;
            private int _height;

            public nint Context { get; private set; }

            public int BytesPerPixel { get; } = color ? 4 : 1;

            public bool Ensure(int width, int height)
            {
                if (Context != 0 && width <= _width && height <= _height)
                {
                    return true;
                }

                int newWidth = Math.Max(MIN_SIZE, Math.Max(width, _width));
                int newHeight = Math.Max(MIN_SIZE, Math.Max(height, _height));
                Dispose();
                _data = (byte*)NativeMemory.AllocZeroed((nuint)(newWidth * newHeight * BytesPerPixel));
                nint colorSpace = color ? CGColorSpaceCreateDeviceRGB() : 0;
                Context = CGBitmapContextCreate(_data, (nuint)newWidth, (nuint)newHeight, 8, (nuint)(newWidth * BytesPerPixel),
                    colorSpace, color ? kCGBitmapInfo : IMAGE_ALPHA_ONLY);
                if (colorSpace != 0)
                {
                    CGColorSpaceRelease(colorSpace);
                }

                if (Context == 0)
                {
                    Dispose();
                    return false;
                }

                _width = newWidth;
                _height = newHeight;
                CGContextSetShouldAntialias(Context, true);
                CGContextSetAllowsAntialiasing(Context, true);
                CGContextSetAllowsFontSmoothing(Context, false);
                CGContextSetShouldSmoothFonts(Context, false);
                CGContextSetShouldSubpixelPositionFonts(Context, true);
                CGContextSetShouldSubpixelQuantizeFonts(Context, false);
                CGContextSetRGBFillColor(Context, 1, 1, 1, 1);
                return true;
            }

            public void Clear(int width, int height)
            {
                int rowBytes = _width * BytesPerPixel;
                for (int row = _height - height; row < _height; row++)
                {
                    new Span<byte>(_data + (row * rowBytes), width * BytesPerPixel).Clear();
                }
            }

            /// <summary>Copies the glyph drawn last, top row first and rows tightly packed.</summary>
            public void CopyTo(int width, int height, byte[] target)
            {
                int rowBytes = _width * BytesPerPixel;
                int glyphRowBytes = width * BytesPerPixel;
                for (int row = 0; row < height; row++)
                {
                    new ReadOnlySpan<byte>(_data + ((_height - height + row) * rowBytes), glyphRowBytes)
                        .CopyTo(target.AsSpan(row * glyphRowBytes, glyphRowBytes));
                }
            }

            public void Dispose()
            {
                if (Context != 0)
                {
                    CGContextRelease(Context);
                    Context = 0;
                }

                if (_data != null)
                {
                    NativeMemory.Free(_data);
                    _data = null;
                }

                _width = 0;
                _height = 0;
            }
        }
    }

    public static Size Measure(CoreTextFont font, ReadOnlySpan<char> text, int maxWidthPx, TextWrapping wrapping)
    {
        uint dpi = 96;
        try
        {
            dpi = DpiHelper.GetSystemDpi();
        }
        catch
        {
            dpi = 96;
        }

        return Measure(font, text, maxWidthPx, wrapping, dpi);
    }

    public static Size Measure(CoreTextFont font, ReadOnlySpan<char> text, int maxWidthPx, TextWrapping wrapping, uint dpi,
        double letterSpacingPx = 0)
    {
        var ctFont = font.GetFontRef(dpi);
        if (text.IsEmpty || ctFont == 0)
        {
            return Size.Empty;
        }

        maxWidthPx = Math.Max(0, maxWidthPx);

        var metrics = GetLineMetrics(ctFont);

        double maxLineWidth = 0;
        int totalLines = 0;

        double outerSpacingPx = _letterSpacingPx;
        _letterSpacingPx = letterSpacingPx;
        try
        {
            // Split by explicit newlines first.
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                bool isBreak = i == text.Length || text[i] == '\n';
                if (!isBreak)
                {
                    continue;
                }

                var segment = text.Slice(start, i - start).TrimEnd('\r');
                MeasureWrappedSegment(ctFont, segment, maxWidthPx, wrapping, ref maxLineWidth, ref totalLines);
                start = i + 1;
            }
        }
        finally
        {
            _letterSpacingPx = outerSpacingPx;
        }

        if (totalLines <= 0)
        {
            totalLines = 1;
        }

        double w = maxLineWidth;

        double h = totalLines * metrics.LineHeight;
        return new Size(w, h);
    }

    private static void DrawLineGlyphs(nint ctx, nint ctFont, ReadOnlySpan<char> text, double x, double baselineY)
    {
        if (text.IsEmpty)
        {
            return;
        }

        // Always render through CTLine so positioning matches MeasureRunWidth (which also uses
        // CTLine via CTLineGetTypographicBounds). The previous fast path used per-glyph advance
        // accumulation (CTFontGetAdvancesForGlyphs), which ignores kerning / ligatures / GPOS
        // positioning that CTLine respects. Result: rendered ink was 1-3 px wider than measured
        // width for typical Latin text, so right/center alignment placed text by measure but
        // the actual ink overshot, getting clipped at the box's right edge by the outer
        // bitmap clip in DrawTextLayoutCore. CTLine end-to-end keeps measure / render in sync.
        DrawLineGlyphsWithFallback(ctx, ctFont, text, x, baselineY);
    }

    private readonly struct LineMetrics
    {
        public required double Ascent { get; init; }

        public required double Descent { get; init; }

        public required double Leading { get; init; }

        public double LineHeight => Ascent + Descent + Leading;
    }

    private static LineMetrics GetLineMetrics(nint ctFont)
        => new()
        {
            Ascent = CTFontGetAscent(ctFont),
            Descent = CTFontGetDescent(ctFont),
            Leading = CTFontGetLeading(ctFont)
        };

    private sealed class LinesBuffer
    {
        public readonly List<LineEntry> Lines = new();

        public int Count => Lines.Count;

        public LineEntry this[int index] => Lines[index];

        public void Add(LineEntry entry) => Lines.Add(entry);
    }

    private readonly record struct LineEntry(int Start, int Length, double Width);

    private static LinesBuffer BuildLines(nint ctFont, ReadOnlySpan<char> text, int widthPx, TextWrapping wrapping, TextTrimming trimming = TextTrimming.None)
    {
        var buffer = new LinesBuffer();

        TextLayoutUtils.EnumerateLines(text, widthPx, wrapping, span => MeasureRunWidth(ctFont, span), line =>
        {
            buffer.Add(new LineEntry(line.Start, line.Length, line.Width));
        });

        if (buffer.Count == 0)
        {
            buffer.Add(new LineEntry(0, 0, 0));
        }

        // Post-pass: apply character-ellipsis trimming.
        if (trimming == TextTrimming.CharacterEllipsis && wrapping == TextWrapping.NoWrap)
        {
            for (int i = 0; i < buffer.Count; i++)
            {
                var entry = buffer[i];
                if (entry.Width > widthPx && entry.Length > 0)
                {
                    var lineText = text.Slice(entry.Start, entry.Length);
                    var trimmed = TextLayoutUtils.TrimLineWithEllipsis(lineText, entry.Start, widthPx, span => MeasureRunWidth(ctFont, span));
                    buffer.Lines[i] = new LineEntry(trimmed.Start, trimmed.Length, trimmed.Width);
                }
            }
        }

        return buffer;
    }

    private static void MeasureWrappedSegment(
        nint ctFont,
        ReadOnlySpan<char> segment,
        int maxWidthPx,
        TextWrapping wrapping,
        ref double maxLineWidth,
        ref int totalLines)
    {
        if (segment.IsEmpty)
        {
            totalLines++;
            return;
        }

        int localLines = 0;

        // Collect line end-char indices for overhang post-pass.
        // ReadOnlySpan<char> can't be captured in the lambda, so we store indices
        // and compute overhang after EnumerateLines returns.
        int lineCapacity = 32;
        var lineWidths = new double[lineCapacity];
        var lineEndIndices = new int[lineCapacity];
        int lineCount = 0;

        TextLayoutUtils.EnumerateLines(segment, maxWidthPx, wrapping, span => MeasureRunWidth(ctFont, span), line =>
        {
            if (lineCount >= lineCapacity)
            {
                lineCapacity *= 2;
                Array.Resize(ref lineWidths, lineCapacity);
                Array.Resize(ref lineEndIndices, lineCapacity);
            }
            lineWidths[lineCount] = line.Width;
            lineEndIndices[lineCount] = line.Length > 0 ? line.Start + line.Length - 1 : -1;
            lineCount++;
            localLines++;
        });

        // Post-pass: compute visual width (advance + last glyph overhang) per line.
        double localMax = maxLineWidth;
        for (int i = 0; i < lineCount; i++)
        {
            double visual = lineWidths[i];
            int endIdx = lineEndIndices[i];
            if (endIdx >= 0 && endIdx < segment.Length)
            {
                visual += GetLastGlyphOverhang(ctFont, segment.Slice(endIdx, 1));
            }
            if (visual > localMax)
            {
                localMax = visual;
            }
        }

        maxLineWidth = localMax;
        totalLines += localLines;
    }

    private static void AppendWrapped(LinesBuffer output, nint ctFont, ReadOnlySpan<char> segment, int widthPx, TextWrapping wrapping)
    {
        TextLayoutUtils.EnumerateLines(segment, widthPx, wrapping, span => MeasureRunWidth(ctFont, span), line =>
        {
            output.Add(new LineEntry(line.Start, line.Length, line.Width));
        });
    }

    private static double MeasureRunWidth(nint ctFont, ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return 0;
        }

        // Always go through CTLine. The previous fast path summed per-glyph advances from
        // CTFontGetAdvancesForGlyphs, which ignores kerning pairs (and any other
        // OpenType GPOS positioning). Visible mismatch: prefix MeasureText with kerning
        // applied vs glyph extent without - produced extra inter-glyph gaps after kerned
        // pairs (e.g. Arial 'Te' on macOS rendered T+e ~5 px apart at 48 px instead of
        // the kerned 0 px). CTLine respects kerning + ligatures + GSUB/GPOS the same way
        // GDI's GetTextExtentPoint32 / DirectWrite's IDWriteTextLayout do. The single-
        // line measurement cost is dominated by CFAttributedString allocation; for the
        // typical SVG text-run sizes this is negligible compared to glyph rasterization.
        return MeasureRunWidthWithFallback(ctFont, text);
    }

    /// <summary>
    /// Returns how many pixels the last glyph extends beyond its advance width (right-side bearing).
    /// Used to prevent bitmap clipping during text alignment.
    /// </summary>
    private static double GetLastGlyphOverhang(nint ctFont, ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return 0;
        }

        // Check only the last character.
        char lastChar = text[text.Length - 1];
        ushort glyph;
        CGSize advance;
        if (!CTFontGetGlyphsForCharacters(ctFont, &lastChar, &glyph, 1) || glyph == 0)
        {
            return 0;
        }

        CTFontGetAdvancesForGlyphs(ctFont, CTFontOrientationHorizontal, &glyph, &advance, 1);
        CGRect bounds;
        CTFontGetBoundingRectsForGlyphs(ctFont, CTFontOrientationHorizontal, &glyph, &bounds, 1);

        double glyphRight = bounds.origin.x + bounds.size.width;
        double overhang = glyphRight - advance.width;
        return overhang > 0 ? overhang : 0;
    }

    private static void DrawLineGlyphsWithFallback(nint ctx, nint baseFont, ReadOnlySpan<char> text, double x, double baselineY)
    {
        // Render the entire line through CTLine. This handles font cascading (emoji → Apple Color Emoji,
        // CJK → system CJK font, etc.) and GSUB shaping (ZWJ sequences → single combined glyph)
        // in one pass, avoiding state corruption from mixing CTLineDraw and CTFontDrawGlyphs.
        nint cfString = CreateCFString(text);
        if (cfString == 0) return;

        nint attrStr = CreateFontAttrStringWithContextColor(cfString, baseFont);
        CFRelease(cfString);
        if (attrStr == 0) return;

        nint line = CTLineCreateWithAttributedString(attrStr);
        CFRelease(attrStr);
        if (line == 0) return;

        CGContextSaveGState(ctx);
        CGContextSetTextPosition(ctx, x, baselineY);
        CTLineDraw(line, ctx);
        CGContextRestoreGState(ctx);
        CFRelease(line);
    }

    /// <summary>
    /// Returns cumulative prefix advances in pixels for each UTF-16 index of the shaped line.
    /// Uses the same CTLine path as drawing so engine cluster positions match rendered glyphs,
    /// <paramref name="letterSpacingPx"/> included.
    /// </summary>
    public static double[]? GetUtf16PrefixAdvancesPx(CoreTextFont font, ReadOnlySpan<char> text, uint dpi,
        double letterSpacingPx = 0)
    {
        var advances = new double[text.Length];
        return TryGetUtf16PrefixAdvancesPx(font, text, dpi, advances, letterSpacingPx) ? advances : null;
    }

    /// <summary>Writes the prefix advances into a caller-owned span of at least one entry per code unit.</summary>
    public static bool TryGetUtf16PrefixAdvancesPx(
        CoreTextFont font,
        ReadOnlySpan<char> text,
        uint dpi,
        Span<double> destination,
        double letterSpacingPx = 0)
    {
        var ctFont = font.GetFontRef(dpi);
        if (text.IsEmpty || ctFont == 0 || destination.Length < text.Length)
        {
            return false;
        }

        double outerSpacingPx = _letterSpacingPx;
        _letterSpacingPx = letterSpacingPx;
        nint line;
        try
        {
            line = AcquireLine(ctFont, text);
        }
        finally
        {
            _letterSpacingPx = outerSpacingPx;
        }

        if (line == 0) return false;

        for (int index = 0; index < text.Length; index++)
        {
            destination[index] = CTLineGetOffsetForStringIndex(line, index + 1, null);
        }
        CFRelease(line);
        return true;
    }

    private static double MeasureRunWidthWithFallback(nint baseFont, ReadOnlySpan<char> text)
    {
        nint line = AcquireLine(baseFont, text);
        if (line == 0) return 0;

        double w = CTLineGetTypographicBounds(line, null, null, null);
        CFRelease(line);
        return w;
    }

    #region CTLine helpers for complex grapheme clusters

    private const nint CF_NUMBER_FLOAT64_TYPE = 6;

    // Kern, in pixels, of the text the calling entry point measures or draws. It is set for the length of that
    // call, so every line built inside it carries the same spacing whichever helper builds the line.
    // Short texts shaped by the same font and spacing reuse one line: measuring, the advances and drawing all
    // shape a text, often in one frame, and a label shapes the same text frame after frame.
    private const int LINE_CACHE_SIZE = 256;
    private const int MAX_CACHED_LINE_LENGTH = 64;

    [ThreadStatic]
    private static LineCacheEntry[]? _lineCache;

    /// <summary>
    /// The line CoreText shapes for a text in a font with the current letter spacing, retained for the caller,
    /// who releases it: from the cache for a short text shaped before, shaped now otherwise.
    /// </summary>
    private static nint AcquireLine(nint font, ReadOnlySpan<char> text)
    {
        bool cacheable = text.Length <= MAX_CACHED_LINE_LENGTH;
        int slot = 0;
        if (cacheable)
        {
            _lineCache ??= new LineCacheEntry[LINE_CACHE_SIZE];
            slot = (HashCode.Combine(font, _letterSpacingPx, string.GetHashCode(text)) & int.MaxValue) % LINE_CACHE_SIZE;
            var entry = _lineCache[slot];
            if (entry.Line != 0 && entry.Font == font && entry.LetterSpacingPx == _letterSpacingPx && text.SequenceEqual(entry.Text))
            {
                return CFRetain(entry.Line);
            }
        }

        nint cfString = CreateCFString(text);
        if (cfString == 0) return 0;

        nint attrStr = CreateFontAttrString(cfString, font);
        CFRelease(cfString);
        if (attrStr == 0) return 0;

        nint line = CTLineCreateWithAttributedString(attrStr);
        CFRelease(attrStr);
        if (line == 0 || !cacheable)
        {
            return line;
        }

        var replaced = _lineCache![slot];
        if (replaced.Line != 0)
        {
            CFRelease(replaced.Line);
            CFRelease(replaced.Font);
        }

        // The entry holds the font too, so no other font can take its address while the entry names it.
        _lineCache[slot] = new LineCacheEntry(CFRetain(font), _letterSpacingPx, text.ToString(), CFRetain(line));
        return line;
    }

    private readonly record struct LineCacheEntry(nint Font, double LetterSpacingPx, string Text, nint Line);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFRetain(nint cf);

    [ThreadStatic]
    private static double _letterSpacingPx;

    private static nint _kCTFontAttributeName;
    private static nint _kCTKernAttributeName;
    private static nint _kCTForegroundColorFromContextAttributeName;
    private static nint _kCFBooleanTrue;
    private static nint _kCFTypeDictKeyCallBacks;
    private static nint _kCFTypeDictValueCallBacks;
    private static bool _ctLineConstantsLoaded;

    private static bool EnsureCTLineConstants()
    {
        if (_ctLineConstantsLoaded) return _kCTFontAttributeName != 0;
        _ctLineConstantsLoaded = true;
        try
        {
            if (!NativeLibrary.TryLoad("/System/Library/Frameworks/CoreText.framework/CoreText", out var ct)) return false;
            if (!NativeLibrary.TryLoad("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", out var cf)) return false;

            if (NativeLibrary.TryGetExport(ct, "kCTFontAttributeName", out var p) && p != 0)
                _kCTFontAttributeName = Marshal.ReadIntPtr(p);
            if (NativeLibrary.TryGetExport(ct, "kCTKernAttributeName", out var kern) && kern != 0)
                _kCTKernAttributeName = Marshal.ReadIntPtr(kern);
            if (NativeLibrary.TryGetExport(ct, "kCTForegroundColorFromContextAttributeName", out var p2) && p2 != 0)
                _kCTForegroundColorFromContextAttributeName = Marshal.ReadIntPtr(p2);
            if (NativeLibrary.TryGetExport(cf, "kCFBooleanTrue", out var p3) && p3 != 0)
                _kCFBooleanTrue = Marshal.ReadIntPtr(p3);
            NativeLibrary.TryGetExport(cf, "kCFTypeDictionaryKeyCallBacks", out _kCFTypeDictKeyCallBacks);
            NativeLibrary.TryGetExport(cf, "kCFTypeDictionaryValueCallBacks", out _kCFTypeDictValueCallBacks);
        }
        catch { }
        return _kCTFontAttributeName != 0;
    }

    /// <summary>
    /// Creates a CFAttributedString with font attribute only (for measurement).
    /// </summary>
    private static nint CreateFontAttrString(nint cfStr, nint font)
    {
        if (!EnsureCTLineConstants()) return 0;
        nint* keys = stackalloc nint[2];
        nint* vals = stackalloc nint[2];
        keys[0] = _kCTFontAttributeName;
        vals[0] = font;
        int count = 1;
        nint kern = AddKern(keys, vals, ref count);
        nint dict = CFDictionaryCreate(0, keys, vals, count, _kCFTypeDictKeyCallBacks, _kCFTypeDictValueCallBacks);
        if (kern != 0) CFRelease(kern);
        if (dict == 0) return 0;
        nint result = CFAttributedStringCreate(0, cfStr, dict);
        CFRelease(dict);
        return result;
    }

    /// <summary>
    /// Adds the letter spacing of the current call as a kern attribute, so a line that is measured and one
    /// that is drawn space their glyphs alike. Returns the number to release once the dictionary holds it, or zero.
    /// </summary>
    private static nint AddKern(nint* keys, nint* vals, ref int count)
    {
        double spacingPx = _letterSpacingPx;
        if (spacingPx == 0 || _kCTKernAttributeName == 0)
        {
            return 0;
        }

        nint number = CFNumberCreate(0, CF_NUMBER_FLOAT64_TYPE, &spacingPx);
        if (number != 0)
        {
            keys[count] = _kCTKernAttributeName;
            vals[count] = number;
            count++;
        }

        return number;
    }

    /// <summary>
    /// Creates a CFAttributedString with font + kCTForegroundColorFromContextAttributeName=true
    /// so CTLineDraw uses the CGContext's current fill color for text rendering.
    /// </summary>
    private static nint CreateFontAttrStringWithContextColor(nint cfStr, nint font)
    {
        if (!EnsureCTLineConstants()) return 0;
        nint* keys = stackalloc nint[3];
        nint* vals = stackalloc nint[3];
        keys[0] = _kCTFontAttributeName;
        vals[0] = font;
        int count = 1;
        if (_kCTForegroundColorFromContextAttributeName != 0 && _kCFBooleanTrue != 0)
        {
            keys[count] = _kCTForegroundColorFromContextAttributeName;
            vals[count] = _kCFBooleanTrue;
            count++;
        }
        nint kern = AddKern(keys, vals, ref count);
        nint dict = CFDictionaryCreate(0, keys, vals, count, _kCFTypeDictKeyCallBacks, _kCFTypeDictValueCallBacks);
        if (kern != 0) CFRelease(kern);
        if (dict == 0) return 0;
        nint result = CFAttributedStringCreate(0, cfStr, dict);
        CFRelease(dict);
        return result;
    }

    #endregion

    private static nint CreateCFString(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return 0;
        }

        fixed (char* pChars = text)
        {
            return CFStringCreateWithCharacters(allocator: 0, pChars, new nint(text.Length));
        }
    }

    #region CoreText/CoreGraphics interop

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CFRange
    {
        public readonly nint location;
        public readonly nint length;

        public CFRange(int location, int length)
        {
            this.location = location;
            this.length = length;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGPoint
    {
        public readonly double x;
        public readonly double y;

        public CGPoint(double x, double y)
        { this.x = x; this.y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGSize
    {
        public readonly double width;
        public readonly double height;

        public CGSize(double width, double height)
        { this.width = width; this.height = height; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGRect
    {
        public readonly CGPoint origin;
        public readonly CGSize size;

        public CGRect(double x, double y, double width, double height)
        {
            origin = new CGPoint(x, y);
            size = new CGSize(width, height);
        }
    }

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial nint CTFontCreateWithName(nint name, double size, nint matrix);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial nint CTFontCreateForString(nint currentFont, nint @string, CFRange range);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial double CTFontGetAscent(nint font);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial double CTFontGetDescent(nint font);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial double CTFontGetLeading(nint font);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool CTFontGetGlyphsForCharacters(nint font, char* characters, ushort* glyphs, nuint count);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial double CTFontGetAdvancesForGlyphs(nint font, int orientation, ushort* glyphs, CGSize* advances, nuint count);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial CGRect CTFontGetBoundingRectsForGlyphs(nint font, int orientation, ushort* glyphs, CGRect* boundingRects, nuint count);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial void CTFontDrawGlyphs(nint font, ushort* glyphs, CGPoint* positions, nuint count, nint context);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial nint CTLineCreateWithAttributedString(nint attrString);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial void CTLineDraw(nint line, nint context);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial double CTLineGetTypographicBounds(nint line, double* ascent, double* descent, double* leading);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial double CTLineGetOffsetForStringIndex(nint line, nint charIndex, double* secondaryOffset);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial CGRect CTLineGetImageBounds(nint line, nint context);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFStringCreateWithCharacters(nint allocator, char* chars, nint numChars);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFAttributedStringCreate(nint allocator, nint str, nint attributes);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFNumberCreate(nint allocator, nint theType, double* valuePtr);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFDictionaryCreate(nint allocator, nint* keys, nint* values, nint numValues, nint keyCallBacks, nint valueCallBacks);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial void CFRelease(nint cf);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFArrayGetCount(nint array);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFArrayGetValueAtIndex(nint array, nint index);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial nint CFDictionaryGetValue(nint dictionary, nint key);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial nint CTLineGetGlyphRuns(nint line);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial nint CTRunGetGlyphCount(nint run);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial nint CTRunGetAttributes(nint run);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial void CTRunGetGlyphs(nint run, CFRange range, ushort* buffer);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial void CTRunGetPositions(nint run, CFRange range, CGPoint* buffer);

    [LibraryImport("/System/Library/Frameworks/CoreText.framework/CoreText")]
    private static partial uint CTFontGetSymbolicTraits(nint font);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetTextPosition(nint context, double x, double y);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetTextMatrix(nint context, CGAffineTransform t);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGAffineTransform
    {
        public readonly double a, b, c, d, tx, ty;
        public CGAffineTransform(double a, double b, double c, double d, double tx, double ty)
        {
            this.a = a;
            this.b = b;
            this.c = c;
            this.d = d;
            this.tx = tx;
            this.ty = ty;
        }
        public static readonly CGAffineTransform Identity = new(1, 0, 0, 1, 0, 0);
    }

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSaveGState(nint context);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextRestoreGState(nint context);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextScaleCTM(nint context, double scaleX, double scaleY);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial nint CGColorSpaceCreateDeviceRGB();

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGColorSpaceRelease(nint colorSpace);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial nint CGBitmapContextCreate(void* data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow, nint colorSpace, nuint bitmapInfo);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextRelease(nint context);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextClearRect(nint context, CGRect rect);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetRGBFillColor(nint context, double red, double green, double blue, double alpha);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetShouldAntialias(nint context, [MarshalAs(UnmanagedType.I1)] bool shouldAntialias);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetAllowsAntialiasing(nint context, [MarshalAs(UnmanagedType.I1)] bool allowsAntialiasing);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetAllowsFontSmoothing(nint context, [MarshalAs(UnmanagedType.I1)] bool allowsFontSmoothing);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetShouldSmoothFonts(nint context, [MarshalAs(UnmanagedType.I1)] bool shouldSmoothFonts);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetShouldSubpixelPositionFonts(nint context, [MarshalAs(UnmanagedType.I1)] bool shouldSubpixelPositionFonts);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGContextSetShouldSubpixelQuantizeFonts(nint context, [MarshalAs(UnmanagedType.I1)] bool shouldSubpixelQuantizeFonts);

    #endregion
}

/// <summary>Receives the lines a CoreText layout places, each with its pen origin from the raster's top-left.</summary>
internal interface ICoreTextLineTarget
{
    void Line(nint ctFont, ReadOnlySpan<char> text, double x, double baselineTop);
}

/// <summary>Receives the glyphs of a shaped line, each with the font of its run and its pen position.</summary>
internal interface ICoreTextGlyphSink
{
    void Glyph(nint font, ushort glyph, double x, double y);
}

/// <summary>A glyph's ink box in glyph space, y up from the baseline.</summary>
internal readonly record struct CoreTextGlyphBounds(double X, double Y, double Width, double Height);

/// <summary>
/// One glyph drawn into a bitmap: 8-bit coverage, or premultiplied BGRA when <see cref="IsColor"/>. Its rows are the first
/// <see cref="Width"/> times <see cref="Height"/> pixels of <see cref="Pixels"/>, tightly packed.
/// </summary>
internal readonly record struct CoreTextGlyphBitmap(byte[] Pixels, int Width, int Height, int Left, int Top, bool IsColor);

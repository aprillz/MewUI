using System.Globalization;
using System.Runtime.InteropServices;

using Aprillz.MewUI.Native.FreeType;

using FT = Aprillz.MewUI.Native.FreeType.FreeType;

namespace Aprillz.MewUI.Rendering.FreeType;

internal static unsafe class FreeTypeText
{
    private static readonly byte[] EmptyPixel = new byte[4];

    public static Size Measure(ReadOnlySpan<char> text, FreeTypeFont font)
    {
        return Measure(text, font, maxWidthPx: 0, TextWrapping.NoWrap);
    }

    public static Size Measure(ReadOnlySpan<char> text, FreeTypeFont font, int maxWidthPx, TextWrapping wrapping)
    {
        if (text.IsEmpty)
        {
            return Size.Empty;
        }

        var face = FreeTypeFaceCache.Instance.Get(font.FontPath, font.PixelHeight, font.Weight, font.IsItalic);
        int lineHeightPx = GetLineHeightPx(font);

        int maxLineWidth = 0;
        int lines = 0;

        TextLayoutUtils.EnumerateLines(text, maxWidthPx, wrapping, span => MeasureRunWidthPx(span, face, font), line =>
        {
            int width = (int)Math.Ceiling(line.Width);
            if (width > maxLineWidth)
            {
                maxLineWidth = width;
            }
            lines++;
        });

        if (lines <= 0)
        {
            lines = 1;
        }

        int heightPx = lines * lineHeightPx;
        return new Size(maxLineWidth, heightPx);
    }

    public static TextBitmap Rasterize(
        ReadOnlySpan<char> text,
        FreeTypeFont font,
        int widthPx,
        int heightPx,
        Color color,
        TextAlignment hAlign,
        TextAlignment vAlign,
        TextWrapping wrapping,
        TextTrimming trimming = TextTrimming.None,
        int insetLeftPx = 0,
        int insetTopPx = 0,
        int letterSpacingPx = 0)
    {
        if (text.IsEmpty)
        {
            return new TextBitmap(1, 1, EmptyPixel);
        }

        widthPx = Math.Max(1, widthPx);
        heightPx = Math.Max(1, heightPx);
        var buffer = new byte[widthPx * heightPx * 4];
        Layout(text, font, widthPx, heightPx, hAlign, vAlign, wrapping, trimming, insetLeftPx, insetTopPx, letterSpacingPx,
            new BitmapGlyphTarget(buffer, widthPx, heightPx, color));
        return new TextBitmap(widthPx, heightPx, buffer);
    }

    /// <summary>
    /// Places the glyphs of <paramref name="text"/> in a raster of <paramref name="widthPx"/> by
    /// <paramref name="heightPx"/> pixels as <see cref="Rasterize"/> draws them, and hands each to
    /// <paramref name="target"/>.
    /// </summary>
    public static void Layout(
        ReadOnlySpan<char> text,
        FreeTypeFont font,
        int widthPx,
        int heightPx,
        TextAlignment hAlign,
        TextAlignment vAlign,
        TextWrapping wrapping,
        TextTrimming trimming,
        int insetLeftPx,
        int insetTopPx,
        int letterSpacingPx,
        IFreeTypeGlyphTarget target)
    {
        if (text.IsEmpty)
        {
            return;
        }

        widthPx = Math.Max(1, widthPx);
        heightPx = Math.Max(1, heightPx);

        // Use cached face for performance.
        var face = FreeTypeFaceCache.Instance.Get(font.FontPath, font.PixelHeight, font.Weight, font.IsItalic);

        int lineHeightPx = GetLineHeightPx(font);

        var lines = new List<LineSegment>();
        int maxLineWidth = 0;
        int effectiveWrapWidth = wrapping == TextWrapping.Wrap ? widthPx : 0;
        TextLayoutUtils.EnumerateLines(text, effectiveWrapWidth, wrapping, span => MeasureRunWidthPx(span, face, font, letterSpacingPx), line =>
        {
            int width = (int)Math.Ceiling(line.Width);
            if (width > maxLineWidth)
            {
                maxLineWidth = width;
            }
            lines.Add(new LineSegment(line.Start, line.Length, width));
        });

        // Post-pass: apply character-ellipsis trimming.
        var trimmedFlags = new List<bool>(lines.Count);
        if (trimming == TextTrimming.CharacterEllipsis)
        {
            if (wrapping == TextWrapping.NoWrap)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    var line = lines[i];
                    if (line.Width > widthPx && line.Length > 0)
                    {
                        var lineText = text.Slice(line.Start, line.Length);
                        var trimmed = TextLayoutUtils.TrimLineWithEllipsis(lineText, line.Start, widthPx, span => MeasureRunWidthPx(span, face, font, letterSpacingPx));
                        lines[i] = new LineSegment(trimmed.Start, trimmed.Length, trimmed.Width);
                        trimmedFlags.Add(true);
                    }
                    else
                    {
                        trimmedFlags.Add(false);
                    }
                }
            }
            else
            {
                // Wrap + Ellipsis: if lines exceed available height, trim last visible line.
                int maxVisibleLines = Math.Max(1, heightPx / lineHeightPx);
                if (lines.Count > maxVisibleLines)
                {
                    lines.RemoveRange(maxVisibleLines, lines.Count - maxVisibleLines);

                    int lastIdx = lines.Count - 1;
                    var lastLine = lines[lastIdx];
                    if (lastLine.Length > 0)
                    {
                        var lineText = text.Slice(lastLine.Start, lastLine.Length);
                        int ellipsisW = MeasureRunWidthPx("...", face, font, letterSpacingPx);
                        int maxTextW = Math.Max(0, widthPx - ellipsisW);

                        // Don't use TrimLineWithEllipsis here - its fast path skips the
                        // ellipsis when text fits, but wrap overflow always needs "...".
                        int trimLen = lastLine.Length;
                        int textW = MeasureRunWidthPx(lineText, face, font, letterSpacingPx);
                        if (textW > maxTextW)
                        {
                            double avgChar = (double)textW / trimLen;
                            trimLen = Math.Clamp((int)(maxTextW / avgChar), 0, lastLine.Length);
                            textW = trimLen > 0 ? MeasureRunWidthPx(lineText.Slice(0, trimLen), face, font, letterSpacingPx) : 0;

                            if (textW > maxTextW)
                            {
                                while (trimLen > 0 && textW > maxTextW)
                                {
                                    trimLen--;
                                    textW = trimLen > 0 ? MeasureRunWidthPx(lineText.Slice(0, trimLen), face, font, letterSpacingPx) : 0;
                                }
                            }
                            else
                            {
                                while (trimLen < lastLine.Length)
                                {
                                    int next = MeasureRunWidthPx(lineText.Slice(0, trimLen + 1), face, font, letterSpacingPx);
                                    if (next > maxTextW) break;
                                    trimLen++;
                                    textW = next;
                                }
                            }
                        }

                        lines[lastIdx] = new LineSegment(lastLine.Start, trimLen, textW + ellipsisW);
                    }

                    for (int i = 0; i < lines.Count - 1; i++)
                        trimmedFlags.Add(false);
                    trimmedFlags.Add(true);
                }
                else
                {
                    for (int i = 0; i < lines.Count; i++)
                        trimmedFlags.Add(false);
                }
            }
        }
        else
        {
            for (int i = 0; i < lines.Count; i++)
                trimmedFlags.Add(false);
        }

        // Use actual text width for centering - padding is for external Measure() only.
        int contentW = Math.Min(widthPx, maxLineWidth);
        int contentH = Math.Min(heightPx, lines.Count * lineHeightPx);

        int startX = hAlign switch
        {
            TextAlignment.Center => (widthPx - contentW) / 2,
            TextAlignment.Right => widthPx - contentW,
            _ => 0
        };

        int startY = vAlign switch
        {
            TextAlignment.Center => (heightPx - contentH) / 2,
            TextAlignment.Bottom => heightPx - contentH,
            _ => 0
        };

        bool useShaping = HarfBuzzAvailability.IsAvailable;

        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            if (line.Length <= 0)
            {
                continue;
            }

            int lineWidthPx = line.Width > 0 ? (int)Math.Ceiling(line.Width) : 0;
            int lineX = hAlign switch
            {
                TextAlignment.Center => startX + (contentW - lineWidthPx) / 2,
                TextAlignment.Right => startX + (contentW - lineWidthPx),
                _ => startX
            };

            // A grown raster for glyph ink overhang keeps the run box inset by these offsets.
            int penX = lineX + insetLeftPx;
            int penY = startY + insetTopPx + (lineIndex * lineHeightPx);

            var lineText = text.Slice(line.Start, line.Length);
            bool trimmed = trimmedFlags[lineIndex];

            if (useShaping)
            {
                // Append ellipsis to shaped text when trimmed.
                ReadOnlySpan<char> shapeInput;
                string? withEllipsis = null;
                if (trimmed)
                {
                    withEllipsis = string.Concat(lineText, "...");
                    shapeInput = withEllipsis.AsSpan();
                }
                else
                {
                    shapeInput = lineText;
                }

                var shaped = HarfBuzzShaper.Shape(shapeInput, face);
                if (shaped != null)
                {
                    // Shaped right to left, the glyphs come in visual order with their clusters falling.
                    bool rightToLeft = shaped.Length > 1 && shaped[0].Cluster > shaped[^1].Cluster;
                    var shapedSpacing = LetterSpacingOffsets.Create(shapeInput, letterSpacingPx, rightToLeft);
                    RenderShapedGlyphs(shaped, face, font, penX, penY, target, shapeInput, in shapedSpacing);
                    continue;
                }
            }

            // Fallback: character-by-character rendering.
            var spacing = LetterSpacingOffsets.Create(lineText, letterSpacingPx);
            RenderLineFallback(text, line, face, font, penX, penY, target, in spacing);

            if (trimmed)
            {
                // Advance penX to end of line for ellipsis placement.
                int lineEndX = penX + MeasureRunWidthPxFallback(lineText, face, font) + spacing.TotalPx;
                var ellipsisSpacing = LetterSpacingOffsets.Create("...", letterSpacingPx);
                RenderEllipsisFallback(face, font, lineEndX, penY, target, in ellipsisSpacing);
            }
        }
    }

    private static int MeasureRunWidthPx(ReadOnlySpan<char> text, FreeTypeFaceCache.FaceEntry face, FreeTypeFont font,
        int letterSpacingPx = 0)
    {
        if (text.IsEmpty)
        {
            return 0;
        }

        int spacingPx = letterSpacingPx == 0 ? 0 : CountTextElements(text) * letterSpacingPx;
        if (HarfBuzzAvailability.IsAvailable)
        {
            var shaped = HarfBuzzShaper.Shape(text, face);
            if (shaped != null)
            {
                return MeasureShapedWidth(shaped, text, face, font) + spacingPx;
            }
        }

        return MeasureRunWidthPxFallback(text, face, font) + spacingPx;
    }

    /// <summary>
    /// Letter spacing as the whole pixels this rasterizer puts after every text element. Whole, as
    /// every advance here is, and the same value in measurement and in drawing.
    /// </summary>
    public static int ToLetterSpacingPx(double letterSpacing, double dpiScale)
        => (int)Math.Round(letterSpacing * (dpiScale > 0 ? dpiScale : 1), MidpointRounding.AwayFromZero);

    private static int CountTextElements(ReadOnlySpan<char> text)
    {
        int count = 0;
        for (int position = 0; position < text.Length; position += ElementLength(text, position))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// Where letter spacing moves the glyphs of one line: every text element sits one spacing further
    /// along than the element before it. The spacing does not depend on how the line was shaped, so a
    /// ligature or a fallback run measures and draws at the same place.
    /// </summary>
    private readonly struct LetterSpacingOffsets
    {
        private readonly int[]? _elementOfUnit;
        private readonly int _elementCount;
        private readonly int _spacingPx;
        private readonly bool _rightToLeft;

        private LetterSpacingOffsets(int[] elementOfUnit, int elementCount, int spacingPx, bool rightToLeft)
        {
            _elementOfUnit = elementOfUnit;
            _elementCount = elementCount;
            _spacingPx = spacingPx;
            _rightToLeft = rightToLeft;
        }

        /// <summary>The spacing of the whole line, the one after its last element included.</summary>
        public int TotalPx => _elementCount * _spacingPx;

        public static LetterSpacingOffsets Create(ReadOnlySpan<char> text, int spacingPx, bool rightToLeft = false)
        {
            if (spacingPx == 0 || text.IsEmpty)
            {
                return default;
            }

            var elementOfUnit = new int[text.Length];
            int element = 0;
            for (int position = 0; position < text.Length; element++)
            {
                int length = Math.Min(ElementLength(text, position), text.Length - position);
                elementOfUnit.AsSpan(position, length).Fill(element);
                position += length;
            }

            return new LetterSpacingOffsets(elementOfUnit, element, spacingPx, rightToLeft);
        }

        /// <summary>How far past its natural place the cluster at <paramref name="unit"/> is drawn.</summary>
        public int OffsetPx(int unit)
        {
            if (_elementOfUnit == null || (uint)unit >= (uint)_elementOfUnit.Length)
            {
                return 0;
            }

            // Drawn right to left, the first glyph is the last element, which nothing is ahead of.
            int elementsAhead = _rightToLeft ? _elementCount - 1 - _elementOfUnit[unit] : _elementOfUnit[unit];
            return elementsAhead * _spacingPx;
        }

        /// <summary>The spacing in the advance that ends the text element <paramref name="unit"/> belongs to.</summary>
        public int AdvancePx(int unit)
            => _elementOfUnit == null || (uint)unit >= (uint)_elementOfUnit.Length ? 0 : (_elementOfUnit[unit] + 1) * _spacingPx;
    }

    /// <summary>
    /// Measures the total width of shaped glyphs, substituting fallback face advances
    /// for .notdef glyphs (glyph ID 0) so that measurement matches rendering.
    /// The text of consecutive .notdef glyphs is re-shaped run by run with the fallback faces that cover it.
    /// When <paramref name="clusterAdvances26_6"/> is provided, each advance is also recorded
    /// at its source cluster index so callers can build per-code-unit prefix advances.
    /// </summary>
    private static int MeasureShapedWidth(ShapedGlyph[] glyphs,
        ReadOnlySpan<char> sourceText, FreeTypeFaceCache.FaceEntry face, FreeTypeFont font,
        long[]? clusterAdvances26_6 = null)
    {
        long total = 0;

        for (int i = 0; i < glyphs.Length; i++)
        {
            ref readonly var g = ref glyphs[i];

            if (g.GlyphId == 0 && !sourceText.IsEmpty)
            {
                int runStart = i;
                var fallbackRuns = ShapeFallbackRange(glyphs, ref i, sourceText, face, font);
                if (fallbackRuns != null)
                {
                    foreach (var run in fallbackRuns)
                    {
                        double scale = (run.Face ?? face).BitmapScale;
                        foreach (var shaped in run.Glyphs)
                        {
                            long advance = SnapAdvanceToPixels((long)Math.Round(shaped.XAdvance26_6 * scale));
                            total += advance;
                            RecordClusterAdvance(clusterAdvances26_6, run.TextStart + (int)shaped.Cluster, advance);
                        }
                    }

                    continue;
                }

                // Fallback: individual codepoint advances
                for (int j = runStart; j <= i; j++)
                {
                    ref readonly var gg = ref glyphs[j];
                    long advance = SnapAdvanceToPixels((long)Math.Round(gg.XAdvance26_6 * face.BitmapScale));
                    uint codepoint = GetCodepointFromCluster(sourceText, gg.Cluster);
                    if (codepoint != 0)
                    {
                        var fb = font.FallbackFace(codepoint);
                        if (fb != null && fb.GetGlyphIndex(codepoint) != 0)
                        {
                            advance = (long)fb.GetAdvancePx(codepoint) << 6;
                        }
                    }
                    total += advance;
                    RecordClusterAdvance(clusterAdvances26_6, (int)gg.Cluster, advance);
                }
                continue;
            }

            long snapped = SnapAdvanceToPixels((long)Math.Round(g.XAdvance26_6 * face.BitmapScale));
            total += snapped;
            RecordClusterAdvance(clusterAdvances26_6, (int)g.Cluster, snapped);
        }

        return (int)Math.Round(total / 64.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Text the primary face could not draw, shaped with one fallback face; <see cref="Face"/> is null when no
    /// installed font covers it, and <see cref="Glyphs"/> then hold the primary face's .notdef glyphs.
    /// Glyph clusters count from <see cref="TextStart"/>.
    /// </summary>
    private readonly record struct FallbackRun(int TextStart, FreeTypeFaceCache.FaceEntry? Face, ShapedGlyph[] Glyphs);

    /// <summary>
    /// Re-shapes the text behind the .notdef glyphs that start at <paramref name="glyphIndex"/>, split into runs
    /// of the fallback face that covers each character, so a script drawn from a fallback font is shaped with
    /// the context it needs (joining, conjuncts, reordering). Moves <paramref name="glyphIndex"/> to the last
    /// glyph the runs replace. Null when HarfBuzz cannot shape a run; the caller then falls back per code point.
    /// </summary>
    private static List<FallbackRun>? ShapeFallbackRange(
        ShapedGlyph[] glyphs,
        ref int glyphIndex,
        ReadOnlySpan<char> text,
        FreeTypeFaceCache.FaceEntry primaryFace,
        FreeTypeFont font)
    {
        // The primary shaping may run right to left, so the text range is taken from the smallest and largest
        // clusters; a glyph inside it (a joiner the primary face has) belongs to the same text.
        int textStart = (int)glyphs[glyphIndex].Cluster;
        int textEnd = textStart + ElementLength(text, textStart);
        int last = glyphIndex;
        while (last + 1 < glyphs.Length)
        {
            int cluster = (int)glyphs[last + 1].Cluster;
            if (glyphs[last + 1].GlyphId != 0 && (cluster < textStart || cluster >= textEnd))
            {
                break;
            }

            last++;
            textStart = Math.Min(textStart, cluster);
            textEnd = Math.Max(textEnd, cluster + ElementLength(text, cluster));
        }

        var runs = new List<FallbackRun>();
        int runStart = textStart;
        FreeTypeFaceCache.FaceEntry? runFace = null;
        for (int position = textStart; position < textEnd;)
        {
            int length = ElementLength(text, position);
            uint codePoint = GetCodepointFromCluster(text, (uint)position);
            var elementFace = codePoint == 0 ? null : font.FallbackFace(codePoint);
            if (position > runStart && !ReferenceEquals(elementFace, runFace))
            {
                if (!TryAddRun(runs, text, runStart, position, runFace, primaryFace))
                {
                    return null;
                }

                runStart = position;
            }

            runFace = elementFace;
            position += length;
        }

        if (!TryAddRun(runs, text, runStart, textEnd, runFace, primaryFace))
        {
            return null;
        }

        glyphIndex = last;
        return runs;
    }

    private static bool TryAddRun(List<FallbackRun> runs, ReadOnlySpan<char> text, int start, int end,
        FreeTypeFaceCache.FaceEntry? face, FreeTypeFaceCache.FaceEntry primaryFace)
    {
        var shaped = HarfBuzzShaper.Shape(text[start..end], face ?? primaryFace);
        if (shaped == null)
        {
            return false;
        }

        runs.Add(new FallbackRun(start, face, shaped));
        return true;
    }

    private static int ElementLength(ReadOnlySpan<char> text, int position)
        => (uint)position < (uint)text.Length ? Math.Max(1, StringInfo.GetNextTextElementLength(text[position..])) : 1;

    private static void RecordClusterAdvance(long[]? clusterAdvances26_6, int clusterIndex, long advance26_6)
    {
        if (clusterAdvances26_6 != null && (uint)clusterIndex < (uint)clusterAdvances26_6.Length)
        {
            clusterAdvances26_6[clusterIndex] += advance26_6;
        }
    }

    private static int MeasureRunWidthPxFallback(ReadOnlySpan<char> text, FreeTypeFaceCache.FaceEntry face, FreeTypeFont font)
    {
        int width = 0;
        uint prevGlyph = 0;
        FreeTypeFaceCache.FaceEntry prevFace = face;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\r' || ch == '\n')
            {
                continue;
            }

            uint code;
            if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                code = (uint)char.ConvertToUtf32(ch, text[i + 1]);
                i++;
            }
            else
            {
                code = ch;
            }

            uint glyph = face.GetGlyphIndex(code);
            var activeFace = face;

            if (glyph == 0)
            {
                var fallbackFace = font.FallbackFace(code);
                if (fallbackFace != null)
                {
                    uint fbGlyph = fallbackFace.GetGlyphIndex(code);
                    if (fbGlyph != 0)
                    {
                        activeFace = fallbackFace;
                        glyph = fbGlyph;
                    }
                }
            }

            // Only apply kerning within the same face
            if (activeFace == prevFace)
            {
                width += GetKerningPx(activeFace, prevGlyph, glyph);
            }
            width += activeFace.GetAdvancePx(code);
            prevGlyph = glyph;
            prevFace = activeFace;
        }

        return width;
    }

    /// <summary>
    /// Computes cumulative prefix advances in pixels per UTF-16 code unit, using the same
    /// metric path as measurement and rendering (shaped when HarfBuzz is available), with
    /// <paramref name="letterSpacingPx"/> after every text element.
    /// </summary>
    public static double[] GetUtf16PrefixAdvancesPx(ReadOnlySpan<char> text, FreeTypeFont font, int letterSpacingPx = 0)
    {
        var prefix = new double[text.Length];
        FillUtf16PrefixAdvancesPx(text, font, prefix, letterSpacingPx);
        return prefix;
    }

    /// <summary>Writes the prefix advances into a caller-owned span of at least one entry per code unit.</summary>
    public static void FillUtf16PrefixAdvancesPx(ReadOnlySpan<char> text, FreeTypeFont font, Span<double> prefix,
        int letterSpacingPx = 0)
    {
        if (text.IsEmpty)
        {
            return;
        }

        FillNaturalPrefixAdvancesPx(text, font, prefix);
        if (letterSpacingPx != 0)
        {
            var spacing = LetterSpacingOffsets.Create(text, letterSpacingPx);
            for (int index = 0; index < text.Length; index++)
            {
                prefix[index] += spacing.AdvancePx(index);
            }
        }
    }

    private static void FillNaturalPrefixAdvancesPx(ReadOnlySpan<char> text, FreeTypeFont font, Span<double> prefix)
    {
        var face = FreeTypeFaceCache.Instance.Get(font.FontPath, font.PixelHeight, font.Weight, font.IsItalic);

        if (HarfBuzzAvailability.IsAvailable)
        {
            var shaped = HarfBuzzShaper.Shape(text, face);
            if (shaped != null)
            {
                var clusterAdvances = new long[text.Length];
                MeasureShapedWidth(shaped, text, face, font, clusterAdvances);
                long running = 0;
                for (int index = 0; index < text.Length; index++)
                {
                    running += clusterAdvances[index];
                    prefix[index] = running / 64.0;
                }
                return;
            }
        }

        // Mirrors MeasureRunWidthPxFallback: same-face kerning plus per-codepoint advances.
        int width = 0;
        uint prevGlyph = 0;
        var prevFace = face;
        for (int index = 0; index < text.Length; index++)
        {
            char ch = text[index];
            if (ch == '\r' || ch == '\n')
            {
                prefix[index] = width;
                continue;
            }

            bool isSurrogatePair = char.IsHighSurrogate(ch) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]);
            uint code = isSurrogatePair ? (uint)char.ConvertToUtf32(ch, text[index + 1]) : ch;

            uint glyph = face.GetGlyphIndex(code);
            var activeFace = face;
            if (glyph == 0)
            {
                var fallbackFace = font.FallbackFace(code);
                if (fallbackFace != null)
                {
                    uint fallbackGlyph = fallbackFace.GetGlyphIndex(code);
                    if (fallbackGlyph != 0)
                    {
                        activeFace = fallbackFace;
                        glyph = fallbackGlyph;
                    }
                }
            }

            // Only apply kerning within the same face
            if (activeFace == prevFace)
            {
                width += GetKerningPx(activeFace, prevGlyph, glyph);
            }
            width += activeFace.GetAdvancePx(code);
            prefix[index] = width;
            if (isSurrogatePair)
            {
                prefix[index + 1] = width;
                index++;
            }
            prevGlyph = glyph;
            prevFace = activeFace;
        }
    }

    /// <summary>
    /// Snaps one 26.6 glyph advance to a whole pixel, as the GDI and DirectWrite paths already
    /// report. Reported metrics and rasterization both go through this, so a glyph is drawn where
    /// the layout says it is. Every advance is snapped rather than the running total: the renderer
    /// draws a run at a whole pixel, and only whole advances make the sum of a run's advances
    /// independent of where the run was cut, which is what an inline object does to a line.
    /// </summary>
    private static long SnapAdvanceToPixels(long advance26_6) => ((advance26_6 + 32) >> 6) << 6;

    private static int GetKerningPx(FreeTypeFaceCache.FaceEntry face, uint leftGlyph, uint rightGlyph)
    {
        if (leftGlyph == 0 || rightGlyph == 0)
        {
            return 0;
        }

        lock (face.SyncRoot)
        {
            int err = FT.FT_Get_Kerning(face.Face, leftGlyph, rightGlyph, FreeTypeKerning.FT_KERNING_DEFAULT, out var v);
            if (err != 0)
            {
                return 0;
            }

            return (int)((long)v.x >> 6);
        }
    }

    /// <summary>
    /// Returns the layout baseline in DIPs after snapping it to the same device pixel the
    /// FreeType rasterizer uses. The requested pixel height is the em size, not the baseline.
    /// </summary>
    internal static double GetRasterBaseline(FreeTypeFont font)
    {
        double dpiScale = font.Size > 0 ? font.PixelHeight / font.Size : 1.0;
        return GetBaselinePx(font, dpiScale) / dpiScale;
    }

    private static int GetBaselinePx(FreeTypeFont font)
    {
        double dpiScale = font.Size > 0 ? font.PixelHeight / font.Size : 1.0;
        return GetBaselinePx(font, dpiScale);
    }

    private static int GetBaselinePx(FreeTypeFont font, double dpiScale)
    {
        return Math.Max(1, (int)Math.Round(font.Ascent * dpiScale));
    }

    private static int GetLineHeightPx(FreeTypeFont font)
    {
        double dpiScale = font.Size > 0 ? font.PixelHeight / font.Size : 1.0;
        double height = (font.Ascent + font.Descent + font.InternalLeading) * dpiScale;
        return Math.Max(1, (int)Math.Ceiling(height));
    }

    private static void RenderShapedGlyphs(
        ShapedGlyph[] glyphs,
        FreeTypeFaceCache.FaceEntry face,
        FreeTypeFont font,
        int startPenX,
        int penY,
        IFreeTypeGlyphTarget target,
        ReadOnlySpan<char> sourceText = default,
        in LetterSpacingOffsets spacing = default)
    {
        // The pen keeps the natural advances; the spacing is added where each cluster is drawn.
        long penX26_6 = (long)startPenX << 6;
        int baseY = penY + GetBaselinePx(font);

        for (int i = 0; i < glyphs.Length; i++)
        {
            ref readonly var g = ref glyphs[i];

            // A .notdef glyph starts text the primary face lacks: re-shape it with the fallback faces that cover it.
            if (g.GlyphId == 0 && !sourceText.IsEmpty)
            {
                int runStart = i;
                var fallbackRuns = ShapeFallbackRange(glyphs, ref i, sourceText, face, font);
                if (fallbackRuns != null)
                {
                    foreach (var run in fallbackRuns)
                    {
                        if (run.Face == null)
                        {
                            // Nothing covers these characters; they keep the primary face's advance and draw nothing.
                            foreach (var shaped in run.Glyphs)
                            {
                                penX26_6 += SnapAdvanceToPixels((long)Math.Round(shaped.XAdvance26_6 * face.BitmapScale));
                            }
                        }
                        else
                        {
                            penX26_6 += RenderShapedGlyphsDirect(
                                run.Glyphs, run.Face, font, penX26_6, baseY,
                                target, in spacing, run.TextStart);
                        }
                    }

                    continue;
                }

                // Fallback: render individual codepoints
                for (int j = runStart; j <= i; j++)
                {
                    ref readonly var gg = ref glyphs[j];
                    uint codepoint = GetCodepointFromCluster(sourceText, gg.Cluster);
                    if (codepoint != 0)
                    {
                        var fb = font.FallbackFace(codepoint);
                        if (fb != null)
                        {
                            uint fbGlyph = fb.GetGlyphIndex(codepoint);
                            if (fbGlyph != 0)
                            {
                                int drawX = (int)(penX26_6 >> 6) + spacing.OffsetPx((int)gg.Cluster);
                                RenderFallbackCodepoint(fb, codepoint, fbGlyph, drawX, baseY, target, out int advancePx);
                                penX26_6 += (long)advancePx << 6;
                                continue;
                            }
                        }
                    }
                    penX26_6 += SnapAdvanceToPixels((long)Math.Round(gg.XAdvance26_6 * face.BitmapScale));
                }
                continue;
            }

            // The primary face draws through the same path as a fallback face, so a bitmap colour font scales and
            // keeps its colours when it is the font asked for.
            penX26_6 += RenderShapedGlyphsDirect(
                glyphs.AsSpan(i, 1), face, font, penX26_6, baseY,
                target, in spacing);
        }
    }

    /// <summary>
    /// Renders shaped glyphs from a specific face (typically a fallback emoji font).
    /// Handles color emoji (BGRA) and BitmapScale. Does NOT attempt further fallback for .notdef.
    /// Returns total advance in 26.6 fixed-point, each glyph snapped to a whole pixel as measurement snaps it.
    /// The advance leaves the letter spacing out: <paramref name="spacing"/> only moves where each cluster is
    /// drawn, by the place its text has in the line, <paramref name="clusterBase"/> being where the glyphs'
    /// clusters count from.
    /// </summary>
    private static long RenderShapedGlyphsDirect(
        ReadOnlySpan<ShapedGlyph> glyphs,
        FreeTypeFaceCache.FaceEntry face,
        FreeTypeFont font,
        long startPenX26_6,
        int baseY,
        IFreeTypeGlyphTarget target,
        in LetterSpacingOffsets spacing = default,
        int clusterBase = 0)
    {
        long penX26_6 = startPenX26_6;
        bool isColorFont = FT.FT_HAS_COLOR(face.Face);
        double scale = face.BitmapScale;

        for (int i = 0; i < glyphs.Length; i++)
        {
            ref readonly var g = ref glyphs[i];
            long scaledAdvance = SnapAdvanceToPixels((long)Math.Round(g.XAdvance26_6 * scale));
            if (g.GlyphId == 0) { penX26_6 += scaledAdvance; continue; }

            int glyphDrawX = (int)((penX26_6 + (long)Math.Round(g.XOffset26_6 * scale)) >> 6)
                + spacing.OffsetPx(clusterBase + (int)g.Cluster);
            int drawYOffset = (int)((long)Math.Round(g.YOffset26_6 * scale) >> 6);

            if (isColorFont)
            {
                PlaceColorGlyph(face, g.GlyphId, glyphDrawX, baseY - drawYOffset, target);
            }
            else if (face.TryGetCoverage(g.GlyphId, out var cached) || TryRenderCoverage(face, g.GlyphId, out cached))
            {
                // The glyph is rendered at a whole-pixel origin, so its coverage is the same wherever it is drawn.
                PlaceCoverage(face, g.GlyphId, cached, glyphDrawX, baseY - drawYOffset, scale, target);
            }

            penX26_6 += scaledAdvance;
        }

        return penX26_6 - startPenX26_6;
    }

    /// <summary>Renders a glyph through FreeType and keeps its coverage on the face; false when FreeType cannot load or render it.</summary>
    private static bool TryRenderCoverage(FreeTypeFaceCache.FaceEntry face, uint glyphId, out FreeTypeFaceCache.FaceEntry.CoverageGlyph glyph)
    {
        lock (face.SyncRoot)
        {
            if (!TryRasterizeCoverage(face, glyphId, out glyph))
            {
                return false;
            }

            face.CacheCoverage(glyphId, glyph);
            return true;
        }
    }

    /// <summary>Renders an outline glyph enlarged by <paramref name="scale"/>; the result is not kept on the face, whose size stays as it was.</summary>
    internal static bool TryRenderScaledCoverage(FreeTypeFaceCache.FaceEntry face, uint glyphId, TextRasterScale scale, out FreeTypeFaceCache.FaceEntry.CoverageGlyph glyph)
    {
        glyph = default;
        lock (face.SyncRoot)
        {
            if (!face.TrySetScaledSize(scale))
            {
                return false;
            }

            try
            {
                return TryRasterizeCoverage(face, glyphId, out glyph);
            }
            finally
            {
                face.RestoreSize();
            }
        }
    }

    /// <summary>Renders a glyph at the face's current size; called under the face's lock.</summary>
    private static bool TryRasterizeCoverage(FreeTypeFaceCache.FaceEntry face, uint glyphId, out FreeTypeFaceCache.FaceEntry.CoverageGlyph glyph)
    {
        glyph = default;
        int flags = FreeTypeLoad.FT_LOAD_DEFAULT | FreeTypeLoad.FT_LOAD_TARGET_LIGHT;
        if (FT.FT_Load_Glyph(face.Face, glyphId, flags) != 0)
        {
            return false;
        }

        var slotPtr = face.GetGlyphSlotPointer();
        if (slotPtr == 0 || FT.FT_Get_Glyph(slotPtr, out var glyphPtr) != 0 || glyphPtr == 0)
        {
            return false;
        }

        nint bmpGlyphPtr = glyphPtr;
        try
        {
            if (FT.FT_Glyph_To_Bitmap(ref bmpGlyphPtr, FreeTypeRenderMode.FT_RENDER_MODE_NORMAL, origin: 0, destroy: false) != 0 || bmpGlyphPtr == 0)
            {
                return false;
            }

            var bmpGlyph = Marshal.PtrToStructure<FT_BitmapGlyphRec>(bmpGlyphPtr);
            var bitmap = bmpGlyph.bitmap;
            int width = (int)bitmap.width;
            int rows = (int)bitmap.rows;

            // Only grey coverage is drawn; any other bitmap draws nothing, as before, and is kept as empty.
            if (bitmap.pixel_mode != 2 || bitmap.pitch == 0 || bitmap.buffer == null || width <= 0 || rows <= 0)
            {
                glyph = new FreeTypeFaceCache.FaceEntry.CoverageGlyph([], 0, 0, 0, 0);
                return true;
            }

            var coverage = new byte[width * rows];
            for (int row = 0; row < rows; row++)
            {
                new ReadOnlySpan<byte>(bitmap.buffer + (row * bitmap.pitch), width).CopyTo(coverage.AsSpan(row * width, width));
            }

            glyph = new FreeTypeFaceCache.FaceEntry.CoverageGlyph(coverage, width, rows, bmpGlyph.left, bmpGlyph.top);
            return true;
        }
        finally
        {
            if (bmpGlyphPtr != 0 && bmpGlyphPtr != glyphPtr)
            {
                FT.FT_Done_Glyph(bmpGlyphPtr);
            }

            FT.FT_Done_Glyph(glyphPtr);
        }
    }

    /// <summary>Hands kept glyph coverage to the target with its pen origin at <paramref name="drawX"/> and its baseline at <paramref name="baseY"/>.</summary>
    private static void PlaceCoverage(
        FreeTypeFaceCache.FaceEntry face,
        uint glyphId,
        in FreeTypeFaceCache.FaceEntry.CoverageGlyph glyph,
        int drawX,
        int baseY,
        double scale,
        IFreeTypeGlyphTarget target)
    {
        if (glyph.Width <= 0)
        {
            return;
        }

        target.Coverage(face, glyphId, glyph, drawX + (int)(glyph.Left * scale), baseY - (int)(glyph.Top * scale), scale);
    }

    /// <summary>Hands a colour glyph to the target with its pen origin at <paramref name="drawX"/> and its baseline at <paramref name="baseY"/>.</summary>
    private static void PlaceColorGlyph(FreeTypeFaceCache.FaceEntry face, uint glyphId, int drawX, int baseY, IFreeTypeGlyphTarget target)
    {
        if (TryGetColorGlyph(face, glyphId, out var bitmap))
        {
            target.Color(face, glyphId, bitmap, drawX + bitmap.Left, baseY - bitmap.Top);
        }
    }

    private static uint GetCodepointFromCluster(ReadOnlySpan<char> text, uint cluster)
    {
        int offset = (int)cluster;
        if ((uint)offset >= (uint)text.Length) return 0;

        char ch = text[offset];
        if (char.IsHighSurrogate(ch) && offset + 1 < text.Length && char.IsLowSurrogate(text[offset + 1]))
        {
            return (uint)char.ConvertToUtf32(ch, text[offset + 1]);
        }

        return ch;
    }

    private static void RenderFallbackCodepoint(
        FreeTypeFaceCache.FaceEntry fallbackFace,
        uint codepoint,
        uint glyphId,
        int penX,
        int baseY,
        IFreeTypeGlyphTarget target,
        out int advancePx)
    {
        advancePx = fallbackFace.GetAdvancePx(codepoint);

        if (FT.FT_HAS_COLOR(fallbackFace.Face))
        {
            PlaceColorGlyph(fallbackFace, glyphId, penX, baseY, target);
        }
        else if (fallbackFace.TryGetCoverage(glyphId, out var cached) || TryRenderCoverage(fallbackFace, glyphId, out cached))
        {
            PlaceCoverage(fallbackFace, glyphId, cached, penX, baseY, fallbackFace.BitmapScale, target);
        }
    }

    private static void RenderLineFallback(
        ReadOnlySpan<char> text,
        LineSegment line,
        FreeTypeFaceCache.FaceEntry face,
        FreeTypeFont font,
        int penX,
        int penY,
        IFreeTypeGlyphTarget target,
        in LetterSpacingOffsets spacing = default)
    {
        uint prevGlyph = 0;
        FreeTypeFaceCache.FaceEntry prevFace = face;
        int baseY = penY + GetBaselinePx(font);

        for (int i = 0; i < line.Length; i++)
        {
            char ch = text[line.Start + i];
            if (ch == '\r' || ch == '\n')
            {
                continue;
            }

            // The pen keeps the natural advances; the spacing only moves where this code point is drawn.
            int spacingOffsetPx = spacing.OffsetPx(i);
            uint code;
            if (char.IsHighSurrogate(ch) && i + 1 < line.Length && char.IsLowSurrogate(text[line.Start + i + 1]))
            {
                code = (uint)char.ConvertToUtf32(ch, text[line.Start + i + 1]);
                i++;
            }
            else
            {
                code = ch;
            }

            uint glyph = face.GetGlyphIndex(code);
            var activeFace = face;

            if (glyph == 0)
            {
                var fallbackFace = font.FallbackFace(code);
                if (fallbackFace != null && fallbackFace.GetGlyphIndex(code) != 0)
                {
                    activeFace = fallbackFace;
                    glyph = fallbackFace.GetGlyphIndex(code);
                }
            }

            // Only apply kerning within the same face
            if (activeFace == prevFace)
            {
                penX += GetKerningPx(activeFace, prevGlyph, glyph);
            }
            prevGlyph = glyph;
            prevFace = activeFace;

            // Check for color emoji (CBDT/CBLC bitmap fonts)
            bool isColorFont = FT.FT_HAS_COLOR(activeFace.Face);

            if (isColorFont && glyph != 0)
            {
                PlaceColorGlyph(activeFace, glyph, penX + spacingOffsetPx, baseY, target);
            }
            else if (glyph != 0 &&
                (activeFace.TryGetCoverage(glyph, out var cached) || TryRenderCoverage(activeFace, glyph, out cached)))
            {
                PlaceCoverage(activeFace, glyph, cached, penX + spacingOffsetPx, baseY, activeFace.BitmapScale, target);
            }

            penX += activeFace.GetAdvancePx(code);
        }
    }

    private static void RenderEllipsisFallback(
        FreeTypeFaceCache.FaceEntry face,
        FreeTypeFont font,
        int penX,
        int penY,
        IFreeTypeGlyphTarget target,
        in LetterSpacingOffsets spacing = default)
    {
        // Render "..." as three period glyphs.
        const string dots = "...";
        var seg = new LineSegment(0, dots.Length, 0);
        RenderLineFallback(dots, seg, face, font, penX, penY, target, in spacing);
    }

    /// <summary>
    /// Returns a colour glyph as premultiplied BGRA scaled to the face's size, loading, area-averaging and keeping it
    /// on the face the first time; false when FreeType cannot render it.
    /// </summary>
    private static bool TryGetColorGlyph(FreeTypeFaceCache.FaceEntry face, uint glyphId, out FreeTypeFaceCache.FaceEntry.ScaledBitmap bitmap)
    {
        var cached = face.GetScaledBitmap(glyphId);
        if (cached != null)
        {
            bitmap = cached.Value;
            return true;
        }

        lock (face.SyncRoot)
        {
            // Re-check under lock (another thread may have populated the cache).
            cached = face.GetScaledBitmap(glyphId);
            if (cached != null)
            {
                bitmap = cached.Value;
                return true;
            }

            if (!TryRasterizeColor(face, glyphId, face.BitmapScale, face.BitmapScale, out bitmap))
            {
                return false;
            }

            face.CacheScaledBitmap(glyphId, bitmap);
            return true;
        }
    }

    /// <summary>
    /// Renders a colour glyph enlarged by <paramref name="scale"/>: an outline face at that size, a bitmap face from its
    /// strike. The result is not kept on the face, whose size stays as it was.
    /// </summary>
    internal static bool TryRenderScaledColor(FreeTypeFaceCache.FaceEntry face, uint glyphId, TextRasterScale scale, out FreeTypeFaceCache.FaceEntry.ScaledBitmap bitmap)
    {
        lock (face.SyncRoot)
        {
            if (!face.TrySetScaledSize(scale))
            {
                return TryRasterizeColor(face, glyphId, face.BitmapScale * scale.X, face.BitmapScale * scale.Y, out bitmap);
            }

            try
            {
                return TryRasterizeColor(face, glyphId, 1.0, 1.0, out bitmap);
            }
            finally
            {
                face.RestoreSize();
            }
        }
    }

    /// <summary>Renders a colour glyph at the face's current size and resamples it; called under the face's lock.</summary>
    private static bool TryRasterizeColor(FreeTypeFaceCache.FaceEntry face, uint glyphId, double scaleX, double scaleY, out FreeTypeFaceCache.FaceEntry.ScaledBitmap bitmap)
    {
        bitmap = default;
        int flags = FreeTypeLoad.FT_LOAD_DEFAULT | FreeTypeLoad.FT_LOAD_TARGET_LIGHT | FreeTypeLoad.FT_LOAD_COLOR;
        if (FT.FT_Load_Glyph(face.Face, glyphId, flags) != 0) return false;

        var slotPtr = face.GetGlyphSlotPointer();
        if (slotPtr == 0) return false;
        if (FT.FT_Get_Glyph(slotPtr, out var glyphPtr) != 0 || glyphPtr == 0) return false;

        nint bmpGlyphPtr = glyphPtr;
        try
        {
            if (FT.FT_Glyph_To_Bitmap(ref bmpGlyphPtr, FreeTypeRenderMode.FT_RENDER_MODE_NORMAL, origin: 0, destroy: false) != 0 || bmpGlyphPtr == 0)
                return false;

            var bmpGlyph = Marshal.PtrToStructure<FT_BitmapGlyphRec>(bmpGlyphPtr);
            int srcW = (int)bmpGlyph.bitmap.width;
            int srcH = (int)bmpGlyph.bitmap.rows;
            int left = (int)(bmpGlyph.left * scaleX);
            int top = (int)(bmpGlyph.top * scaleY);

            if (srcW <= 0 || srcH <= 0 || bmpGlyph.bitmap.buffer == null)
                return false;

            int outW = Math.Max(1, (int)(srcW * scaleX));
            int outH = Math.Max(1, (int)(srcH * scaleY));
            byte[] scaled = ScaleColorBitmap(bmpGlyph.bitmap, srcW, srcH, outW, outH);

            bitmap = new FreeTypeFaceCache.FaceEntry.ScaledBitmap(scaled, outW, outH, left, top);
            return true;
        }
        finally
        {
            if (bmpGlyphPtr != 0 && bmpGlyphPtr != glyphPtr)
                FT.FT_Done_Glyph(bmpGlyphPtr);
            FT.FT_Done_Glyph(glyphPtr);
        }
    }

    /// <summary>
    /// Pre-scales a BGRA bitmap using area averaging (box filter).
    /// </summary>
    private static unsafe byte[] ScaleColorBitmap(FT_Bitmap bitmap, int srcW, int srcH, int outW, int outH)
    {
        var result = new byte[outW * outH * 4];
        int pitch = bitmap.pitch;
        double invScaleX = (double)srcW / outW;
        double invScaleY = (double)srcH / outH;

        for (int y = 0; y < outH; y++)
        {
            double areaY0 = y * invScaleY;
            double areaY1 = (y + 1) * invScaleY;
            int isy0 = (int)areaY0;
            int isy1 = Math.Min((int)Math.Ceiling(areaY1), srcH);

            for (int x = 0; x < outW; x++)
            {
                double areaX0 = x * invScaleX;
                double areaX1 = (x + 1) * invScaleX;
                int isx0 = (int)areaX0;
                int isx1 = Math.Min((int)Math.Ceiling(areaX1), srcW);

                double totalB = 0, totalG = 0, totalR = 0, totalA = 0;
                double totalWeight = 0;

                for (int sy = isy0; sy < isy1; sy++)
                {
                    double wy = Math.Min(sy + 1, areaY1) - Math.Max(sy, areaY0);
                    byte* srcRow = bitmap.buffer + sy * pitch;

                    for (int sx = isx0; sx < isx1; sx++)
                    {
                        double wx = Math.Min(sx + 1, areaX1) - Math.Max(sx, areaX0);
                        double w = wx * wy;

                        byte* p = srcRow + sx * 4;
                        totalB += p[0] * w;
                        totalG += p[1] * w;
                        totalR += p[2] * w;
                        totalA += p[3] * w;
                        totalWeight += w;
                    }
                }

                int di = (y * outW + x) * 4;
                if (totalWeight > 0)
                {
                    double inv = 1.0 / totalWeight;
                    result[di + 0] = (byte)Math.Min(255, (int)(totalB * inv + 0.5));
                    result[di + 1] = (byte)Math.Min(255, (int)(totalG * inv + 0.5));
                    result[di + 2] = (byte)Math.Min(255, (int)(totalR * inv + 0.5));
                    result[di + 3] = (byte)Math.Min(255, (int)(totalA * inv + 0.5));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Blits a pre-scaled BGRA buffer (no further scaling needed).
    /// </summary>
    private static void BlitPreScaledBgra(
        byte[] src, int srcW, int srcH,
        int dstX0, int dstY0,
        byte[] dstBgra, int dstW, int dstH)
    {
        for (int y = 0; y < srcH; y++)
        {
            int dy = dstY0 + y;
            if ((uint)dy >= (uint)dstH) continue;

            for (int x = 0; x < srcW; x++)
            {
                int dx = dstX0 + x;
                if ((uint)dx >= (uint)dstW) continue;

                int si = (y * srcW + x) * 4;
                byte srcA = src[si + 3];
                if (srcA == 0) continue;

                int di = (dy * dstW + dx) * 4;

                if (srcA == 255)
                {
                    dstBgra[di + 0] = src[si + 0];
                    dstBgra[di + 1] = src[si + 1];
                    dstBgra[di + 2] = src[si + 2];
                    dstBgra[di + 3] = 255;
                    continue;
                }

                byte dstA0 = dstBgra[di + 3];
                int invAlpha = 255 - srcA;

                dstBgra[di + 0] = (byte)(src[si + 0] + dstBgra[di + 0] * invAlpha / 255);
                dstBgra[di + 1] = (byte)(src[si + 1] + dstBgra[di + 1] * invAlpha / 255);
                dstBgra[di + 2] = (byte)(src[si + 2] + dstBgra[di + 2] * invAlpha / 255);
                dstBgra[di + 3] = (byte)(srcA + dstA0 * invAlpha / 255);
            }
        }
    }

    private static void BlitGlyph(
        FT_Bitmap bitmap,
        int glyphW,
        int glyphH,
        int dstX0,
        int dstY0,
        byte[] dstBgra,
        int dstW,
        int dstH,
        Color color,
        double scale = 1.0)
    {
        if (bitmap.buffer == null || glyphW <= 0 || glyphH <= 0)
        {
            return;
        }

        if (bitmap.pixel_mode == 7) return;
        if (bitmap.pixel_mode != 2) return;

        int pitch = bitmap.pitch;
        if (pitch == 0) return;

        byte r = color.R;
        byte g = color.G;
        byte b = color.B;
        byte a0 = color.A;

        int outW = (int)(glyphW * scale);
        int outH = (int)(glyphH * scale);
        double invScale = 1.0 / scale;
        bool unscaled = scale == 1.0;

        for (int y = 0; y < outH; y++)
        {
            int dy = dstY0 + y;
            if ((uint)dy >= (uint)dstH) continue;

            int srcY = unscaled ? y : Math.Min((int)(y * invScale), glyphH - 1);
            byte* srcRow = bitmap.buffer + srcY * pitch;

            for (int x = 0; x < outW; x++)
            {
                int dx = dstX0 + x;
                if ((uint)dx >= (uint)dstW) continue;

                int srcX = unscaled ? x : Math.Min((int)(x * invScale), glyphW - 1);
                byte cov = srcRow[srcX];
                if (cov == 0) continue;

                int a = cov * a0 / 255;
                int di = (dy * dstW + dx) * 4;

                // Alpha blend over existing.
                byte dstA = dstBgra[di + 3];
                if (dstA == 0)
                {
                    // Over an empty pixel the blend below gives the colour itself at the glyph's alpha.
                    if (a != 0)
                    {
                        dstBgra[di + 0] = b;
                        dstBgra[di + 1] = g;
                        dstBgra[di + 2] = r;
                        dstBgra[di + 3] = (byte)a;
                    }

                    continue;
                }

                byte dstB = dstBgra[di + 0];
                byte dstG = dstBgra[di + 1];
                byte dstR = dstBgra[di + 2];

                int outA = a + dstA * (255 - a) / 255;
                if (outA == 0)
                {
                    continue;
                }

                int outB = (b * a + dstB * dstA * (255 - a) / 255) / outA;
                int outG = (g * a + dstG * dstA * (255 - a) / 255) / outA;
                int outR = (r * a + dstR * dstA * (255 - a) / 255) / outA;

                dstBgra[di + 0] = (byte)outB;
                dstBgra[di + 1] = (byte)outG;
                dstBgra[di + 2] = (byte)outR;
                dstBgra[di + 3] = (byte)outA;
            }
        }
    }

    /// <summary>
    /// Blits a BGRA color bitmap glyph (e.g., color emoji from CBDT/CBLC tables).
    /// pixel_mode == 7 (FT_PIXEL_MODE_BGRA): each pixel is 4 bytes (B, G, R, A premultiplied).
    /// Uses area averaging (box filter) for downscaling, bilinear for upscaling.
    /// </summary>
    private static unsafe void BlitColorGlyph(
        FT_Bitmap bitmap,
        int glyphW,
        int glyphH,
        int dstX0,
        int dstY0,
        byte[] dstBgra,
        int dstW,
        int dstH,
        double scale = 1.0)
    {
        if (bitmap.buffer == null || glyphW <= 0 || glyphH <= 0)
        {
            return;
        }

        int pitch = bitmap.pitch;
        if (pitch == 0)
        {
            return;
        }

        int outW = (int)(glyphW * scale);
        int outH = (int)(glyphH * scale);
        if (outW <= 0 || outH <= 0) return;
        double invScale = 1.0 / scale;
        bool downscale = scale < 1.0;

        for (int y = 0; y < outH; y++)
        {
            int dy = dstY0 + y;
            if ((uint)dy >= (uint)dstH) continue;

            for (int x = 0; x < outW; x++)
            {
                int dx = dstX0 + x;
                if ((uint)dx >= (uint)dstW) continue;

                byte srcB, srcG, srcR, srcA;

                if (downscale)
                {
                    // Area averaging: each output pixel covers a rectangle in source space.
                    // Average all source pixels weighted by their overlap area.
                    double areaX0 = x * invScale;
                    double areaX1 = (x + 1) * invScale;
                    double areaY0 = y * invScale;
                    double areaY1 = (y + 1) * invScale;

                    int isx0 = (int)areaX0;
                    int isx1 = Math.Min((int)Math.Ceiling(areaX1), glyphW);
                    int isy0 = (int)areaY0;
                    int isy1 = Math.Min((int)Math.Ceiling(areaY1), glyphH);

                    double totalB = 0, totalG = 0, totalR = 0, totalA = 0;
                    double totalWeight = 0;

                    for (int sy = isy0; sy < isy1; sy++)
                    {
                        double wy = Math.Min(sy + 1, areaY1) - Math.Max(sy, areaY0);
                        byte* srcRow = bitmap.buffer + sy * pitch;

                        for (int sx = isx0; sx < isx1; sx++)
                        {
                            double wx = Math.Min(sx + 1, areaX1) - Math.Max(sx, areaX0);
                            double w = wx * wy;

                            byte* p = srcRow + sx * 4;
                            totalB += p[0] * w;
                            totalG += p[1] * w;
                            totalR += p[2] * w;
                            totalA += p[3] * w;
                            totalWeight += w;
                        }
                    }

                    if (totalWeight <= 0) continue;
                    double inv = 1.0 / totalWeight;
                    srcB = (byte)Math.Min(255, (int)(totalB * inv + 0.5));
                    srcG = (byte)Math.Min(255, (int)(totalG * inv + 0.5));
                    srcR = (byte)Math.Min(255, (int)(totalR * inv + 0.5));
                    srcA = (byte)Math.Min(255, (int)(totalA * inv + 0.5));
                }
                else
                {
                    // Bilinear interpolation for upscaling or 1:1
                    double srcXf = x * invScale;
                    double srcYf = y * invScale;
                    int sx0 = Math.Min((int)srcXf, glyphW - 1);
                    int sx1 = Math.Min(sx0 + 1, glyphW - 1);
                    int sy0 = Math.Min((int)srcYf, glyphH - 1);
                    int sy1 = Math.Min(sy0 + 1, glyphH - 1);
                    double fx = srcXf - sx0;
                    double fy = srcYf - sy0;

                    byte* r00 = bitmap.buffer + sy0 * pitch + sx0 * 4;
                    byte* r01 = bitmap.buffer + sy0 * pitch + sx1 * 4;
                    byte* r10 = bitmap.buffer + sy1 * pitch + sx0 * 4;
                    byte* r11 = bitmap.buffer + sy1 * pitch + sx1 * 4;

                    double w00 = (1 - fx) * (1 - fy);
                    double w01 = fx * (1 - fy);
                    double w10 = (1 - fx) * fy;
                    double w11 = fx * fy;

                    srcB = (byte)(r00[0] * w00 + r01[0] * w01 + r10[0] * w10 + r11[0] * w11);
                    srcG = (byte)(r00[1] * w00 + r01[1] * w01 + r10[1] * w10 + r11[1] * w11);
                    srcR = (byte)(r00[2] * w00 + r01[2] * w01 + r10[2] * w10 + r11[2] * w11);
                    srcA = (byte)(r00[3] * w00 + r01[3] * w01 + r10[3] * w10 + r11[3] * w11);
                }

                if (srcA == 0) continue;

                int di = (dy * dstW + dx) * 4;

                if (srcA == 255)
                {
                    dstBgra[di + 0] = srcB;
                    dstBgra[di + 1] = srcG;
                    dstBgra[di + 2] = srcR;
                    dstBgra[di + 3] = 255;
                    continue;
                }

                byte dstA0 = dstBgra[di + 3];
                int invAlpha = 255 - srcA;

                dstBgra[di + 0] = (byte)(srcB + dstBgra[di + 0] * invAlpha / 255);
                dstBgra[di + 1] = (byte)(srcG + dstBgra[di + 1] * invAlpha / 255);
                dstBgra[di + 2] = (byte)(srcR + dstBgra[di + 2] * invAlpha / 255);
                dstBgra[di + 3] = (byte)(srcA + dstA0 * invAlpha / 255);
            }
        }
    }

    /// <summary>Draws placed glyphs into a straight-alpha BGRA raster, clipped to it.</summary>
    private sealed class BitmapGlyphTarget(byte[] buffer, int widthPx, int heightPx, Color color) : IFreeTypeGlyphTarget
    {
        public void Coverage(FreeTypeFaceCache.FaceEntry face, uint glyphId, in FreeTypeFaceCache.FaceEntry.CoverageGlyph glyph, int left, int top, double scale)
        {
            fixed (byte* coverage = glyph.Coverage)
            {
                var bitmap = new FT_Bitmap
                {
                    rows = (uint)glyph.Rows,
                    width = (uint)glyph.Width,
                    pitch = glyph.Width,
                    buffer = coverage,
                    pixel_mode = 2,
                };
                BlitGlyph(bitmap, glyph.Width, glyph.Rows, left, top, buffer, widthPx, heightPx, color, scale);
            }
        }

        public void Color(FreeTypeFaceCache.FaceEntry face, uint glyphId, in FreeTypeFaceCache.FaceEntry.ScaledBitmap bitmap, int left, int top)
            => BlitPreScaledBgra(bitmap.Bgra, bitmap.Width, bitmap.Height, left, top, buffer, widthPx, heightPx);
    }

    /// <summary>
    /// Extracts the pixel height from a FaceEntry by reading the FT_Size metrics.
    /// Used when we only have a FaceEntry and need the pixel height for fallback resolution.
    /// </summary>
    private static int GetPixelHeight(FreeTypeFaceCache.FaceEntry face)
    {
        var metrics = FreeTypeFaceCache.GetSizeMetrics(face.Face);
        return metrics.y_ppem;
    }

}

/// <summary>Receives the glyphs a FreeType text layout places, each with its top-left in raster pixels.</summary>
internal interface IFreeTypeGlyphTarget
{
    /// <summary>A grey coverage glyph, drawn in the text colour at <paramref name="scale"/> times its size.</summary>
    void Coverage(FreeTypeFaceCache.FaceEntry face, uint glyphId, in FreeTypeFaceCache.FaceEntry.CoverageGlyph glyph, int left, int top, double scale);

    /// <summary>A colour glyph of premultiplied BGRA pixels, drawn at its size.</summary>
    void Color(FreeTypeFaceCache.FaceEntry face, uint glyphId, in FreeTypeFaceCache.FaceEntry.ScaledBitmap bitmap, int left, int top);
}

using System.Runtime.InteropServices;

using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.DirectWrite;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.DirectWrite;

/// <summary>
/// DirectWrite text measurement shared by every backend. Needs only a factory handle and a font,
/// so it runs without a device context, a render target or a window.
/// </summary>
internal static unsafe class DirectWriteTextMeasure
{
    /// <summary>
    /// Measured size in device-independent units. <paramref name="maxWidthDip"/> may be infinite.
    /// </summary>
    internal static Size Measure(nint factory, DirectWriteFont font, DWriteTextFormatCache? formatCache,
        ReadOnlySpan<char> text, double maxWidthDip, TextWrapping wrapping, TextTrimming trimming,
        float pixelsPerDip, out double contentHeight)
    {
        contentHeight = 0;
        if (text.IsEmpty || factory == 0)
        {
            return Size.Empty;
        }

        nint textFormat = AcquireTextFormat(factory, font, formatCache, wrapping, out bool ownFormat);
        if (textFormat == 0)
        {
            return Size.Empty;
        }

        nint textLayout = 0;
        try
        {
            double clamped = double.IsPositiveInfinity(maxWidthDip) ? float.MaxValue : Math.Max(0, maxWidthDip);
            float width = clamped >= float.MaxValue ? float.MaxValue : (float)clamped;

            int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)factory, text, textFormat, width, float.MaxValue, pixelsPerDip,
                useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0)
            {
                return Size.Empty;
            }

            ApplyCustomFontFallback(factory, textLayout, font);

            if (trimming == TextTrimming.CharacterEllipsis)
            {
                DWriteVTable.CreateEllipsisTrimmingSign((IDWriteFactory*)factory, textFormat, out nint trimmingSign);
                var dwriteTrimming = new DWRITE_TRIMMING { granularity = DWRITE_TRIMMING_GRANULARITY.CHARACTER };
                DWriteVTable.SetTrimming(textLayout, dwriteTrimming, trimmingSign);
                ComHelpers.Release(trimmingSign);
            }

            if (DWriteVTable.GetMetrics(textLayout, out var metrics) < 0)
            {
                return Size.Empty;
            }

            double height = metrics.height;
            if (metrics.top < 0)
            {
                height += -metrics.top;
            }

            contentHeight = height;
            return new Size(metrics.widthIncludingTrailingWhitespace, height);
        }
        finally
        {
            ComHelpers.Release(textLayout);
            if (ownFormat)
            {
                ComHelpers.Release(textFormat);
            }
        }
    }

    /// <summary>Baseline and height of one laid-out line at this pixel grid, in device-independent units.</summary>
    internal static bool TryGetLineMetrics(nint factory, DirectWriteFont font, float pixelsPerDip,
        out double baseline, out double height)
    {
        baseline = 0;
        height = 0;
        if (factory == 0)
        {
            return false;
        }

        // The natural line is what the pinned spacing is derived from, so this format is left unpinned.
        nint textFormat = AcquireTextFormat(factory, font, null, TextWrapping.NoWrap, out bool ownFormat, fontLineSpacing: false);
        if (textFormat == 0)
        {
            return false;
        }

        nint textLayout = 0;
        try
        {
            int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)factory, "H", textFormat, float.MaxValue, float.MaxValue, pixelsPerDip,
                useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0 || DWriteVTable.GetFirstLineMetrics(textLayout, out var line) < 0)
            {
                return false;
            }

            baseline = line.baseline;
            height = line.height;
            return baseline > 0;
        }
        finally
        {
            ComHelpers.Release(textLayout);
            if (ownFormat)
            {
                ComHelpers.Release(textFormat);
            }
        }
    }

    /// <summary>
    /// Baseline of the first line of <paramref name="text"/> laid out single-line and top-aligned, in
    /// device-independent units from the top. A fallback glyph can lift it above the font's own baseline.
    /// </summary>
    internal static bool TryGetRunBaseline(nint factory, DirectWriteFont font, DWriteTextFormatCache? formatCache,
        ReadOnlySpan<char> text, float pixelsPerDip, out double baseline)
    {
        baseline = 0;
        if (text.IsEmpty || factory == 0)
        {
            return false;
        }

        nint textFormat = AcquireTextFormat(factory, font, formatCache, TextWrapping.NoWrap, out bool ownFormat);
        if (textFormat == 0)
        {
            return false;
        }

        nint textLayout = 0;
        try
        {
            int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)factory, text, textFormat, float.MaxValue, float.MaxValue, pixelsPerDip,
                useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0)
            {
                return false;
            }

            ApplyCustomFontFallback(factory, textLayout, font);
            if (DWriteVTable.GetFirstLineMetrics(textLayout, out var line) < 0)
            {
                return false;
            }

            baseline = line.baseline;
            return baseline > 0;
        }
        finally
        {
            ComHelpers.Release(textLayout);
            if (ownFormat)
            {
                ComHelpers.Release(textFormat);
            }
        }
    }

    /// <summary>
    /// Ink of a single-line run drawn with <paramref name="letterSpacing"/> that falls outside its layout
    /// box, in device-independent units.
    /// </summary>
    internal static TextInkOverhang GetRunInkOverhang(nint factory, DirectWriteFont font,
        DWriteTextFormatCache? formatCache, ReadOnlySpan<char> text, float pixelsPerDip, double letterSpacing)
    {
        if (text.IsEmpty || factory == 0)
        {
            return TextInkOverhang.None;
        }

        nint textFormat = AcquireTextFormat(factory, font, formatCache, TextWrapping.NoWrap, out bool ownFormat);
        if (textFormat == 0)
        {
            return TextInkOverhang.None;
        }

        nint textLayout = 0;
        try
        {
            int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)factory, text, textFormat, float.MaxValue, float.MaxValue, pixelsPerDip,
                useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0)
            {
                return TextInkOverhang.None;
            }

            ApplyCustomFontFallback(factory, textLayout, font);
            ApplyLetterSpacing(textLayout, text.Length, letterSpacing);

            // DirectWrite reports overhangs against the layout's max width and height, not the text, so
            // the run is laid out again in a box of exactly its own size, the one the caller reserves.
            if (DWriteVTable.GetMetrics(textLayout, out var metrics) < 0)
            {
                return TextInkOverhang.None;
            }

            ComHelpers.Release(textLayout);
            textLayout = 0;
            hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)factory, text, textFormat, metrics.widthIncludingTrailingWhitespace, metrics.height,
                pixelsPerDip, useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0)
            {
                return TextInkOverhang.None;
            }

            ApplyCustomFontFallback(factory, textLayout, font);
            ApplyLetterSpacing(textLayout, text.Length, letterSpacing);
            if (DWriteVTable.GetOverhangMetrics(textLayout, out var overhangs) < 0)
            {
                return TextInkOverhang.None;
            }

            return TextInkOverhang.FromEdges(overhangs.left, overhangs.top, overhangs.right, overhangs.bottom);
        }
        finally
        {
            ComHelpers.Release(textLayout);
            if (ownFormat)
            {
                ComHelpers.Release(textFormat);
            }
        }
    }

    /// <summary>
    /// Writes the cumulative advance after each UTF-16 code unit of a run laid out with
    /// <paramref name="letterSpacing"/>, in device-independent units.
    /// </summary>
    internal static void FillPrefixAdvances(nint factory, DirectWriteFont font,
        DWriteTextFormatCache? formatCache, ReadOnlySpan<char> text, float pixelsPerDip, double letterSpacing,
        Span<double> result)
    {
        nint textFormat = AcquireTextFormat(factory, font, formatCache, TextWrapping.NoWrap, out bool ownFormat);
        if (textFormat == 0)
        {
            throw new InvalidOperationException("DirectWrite could not create a text format for this font.");
        }

        nint textLayout = 0;
        try
        {
            int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)factory, text, textFormat, float.MaxValue, float.MaxValue, pixelsPerDip,
                useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0)
            {
                Marshal.ThrowExceptionForHR(hr);
            }

            ApplyCustomFontFallback(factory, textLayout, font);
            ApplyLetterSpacing(textLayout, text.Length, letterSpacing);

            foreach (var run in DWriteGlyphRunExtractor.Capture(textLayout, pixelsPerDip))
            {
                var glyphPrefix = new double[run.Advances.Length + 1];
                for (int i = 0; i < run.Advances.Length; i++)
                {
                    glyphPrefix[i + 1] = glyphPrefix[i] + run.Advances[i];
                }

                int local = 0;
                while (local < run.ClusterMap.Length)
                {
                    ushort glyphStart = run.ClusterMap[local];
                    int nextLocal = local + 1;
                    while (nextLocal < run.ClusterMap.Length && run.ClusterMap[nextLocal] == glyphStart)
                    {
                        nextLocal++;
                    }

                    // A run whose glyphs were all deleted still maps every character to a glyph
                    // slot, so the map runs past the glyph array. Those slots carry no width.
                    int clusterStart = Math.Min(glyphStart, run.GlyphIndices.Length);
                    int nextGlyph = nextLocal < run.ClusterMap.Length
                        ? run.ClusterMap[nextLocal]
                        : run.GlyphIndices.Length;
                    nextGlyph = Math.Clamp(nextGlyph, clusterStart, run.GlyphIndices.Length);
                    double clusterEnd = run.BaselineOriginX + glyphPrefix[nextGlyph];
                    for (int textIndex = local; textIndex < nextLocal; textIndex++)
                    {
                        int destination = checked((int)run.TextPosition + textIndex);
                        if ((uint)destination < (uint)result.Length)
                        {
                            result[destination] = clusterEnd;
                        }
                    }
                    local = nextLocal;
                }
            }

            double previous = 0;
            for (int i = 0; i < result.Length; i++)
            {
                if (result[i] <= 0)
                {
                    result[i] = previous;
                }
                previous = Math.Max(previous, result[i]);
                result[i] = previous;
            }
        }
        finally
        {
            ComHelpers.Release(textLayout);
            if (ownFormat)
            {
                ComHelpers.Release(textFormat);
            }
        }
    }

    internal static void ApplyCustomFontFallback(nint factory, nint textLayout, DirectWriteFont font)
    {
        if (textLayout == 0)
        {
            return;
        }

        var fallback = DWriteFontFallbackHelper.GetOrCreate((IDWriteFactory*)factory, font);
        if (fallback == 0)
        {
            return;
        }

        _ = DWriteTextLayout2VTable.SetFontFallback(textLayout, fallback);
    }

    /// <summary>
    /// Gives every cluster of the layout <paramref name="letterSpacing"/> DIPs of trailing space. Every
    /// layout of one run takes the same value, so measuring and drawing agree; a system without the
    /// interface leaves them all at their natural advances.
    /// </summary>
    internal static void ApplyLetterSpacing(nint textLayout, int textLength, double letterSpacing)
    {
        if (textLayout != 0 && letterSpacing != 0)
        {
            _ = DWriteTextLayout1VTable.SetTrailingCharacterSpacing(textLayout, (float)letterSpacing, (uint)textLength);
        }
    }

    /// <summary>
    /// The format to lay this font's text out with; the caller releases it when
    /// <paramref name="ownFormat"/> says so, and <paramref name="formatCache"/> keeps it otherwise.
    /// </summary>
    private static nint AcquireTextFormat(nint factory, DirectWriteFont font,
        DWriteTextFormatCache? formatCache, TextWrapping wrapping, out bool ownFormat, bool fontLineSpacing = true)
    {
        ownFormat = false;
        if (formatCache is not null)
        {
            return formatCache.GetOrCreate(factory, font, TextAlignment.Left, TextAlignment.Top, wrapping);
        }

        nint textFormat = fontLineSpacing
            ? font.AcquireMeasureFormat(wrapping)
            : CreateTextFormat(factory, font, wrapping, fontLineSpacing: false);
        ownFormat = textFormat != 0;
        return textFormat;
    }

    /// <summary>Creates a left and top aligned format for <paramref name="font"/>, or returns 0; the caller releases it.</summary>
    internal static nint CreateTextFormat(nint factory, DirectWriteFont font, TextWrapping wrapping, bool fontLineSpacing)
    {
        int hr = DWriteVTable.CreateTextFormat(
            (IDWriteFactory*)factory,
            font.Family,
            font.PrivateFontCollection,
            (DWRITE_FONT_WEIGHT)(int)font.Weight,
            font.IsItalic ? DWRITE_FONT_STYLE.ITALIC : DWRITE_FONT_STYLE.NORMAL,
            (float)font.Size,
            out nint textFormat);
        if (hr < 0 || textFormat == 0)
        {
            return 0;
        }

        DWriteVTable.SetWordWrapping(textFormat,
            wrapping == TextWrapping.NoWrap ? DWRITE_WORD_WRAPPING.NO_WRAP : DWRITE_WORD_WRAPPING.WRAP);
        if (fontLineSpacing)
        {
            ApplyFontLineSpacing(textFormat, font);
        }

        return textFormat;
    }

    /// <summary>
    /// Pins the format's line spacing to the font's own line height and baseline. Without it DirectWrite
    /// sizes a line by the tallest font that drew a glyph in it, so one fallback glyph grows the line and
    /// moves every glyph down; the FreeType and CoreText engines never do that.
    /// </summary>
    internal static void ApplyFontLineSpacing(nint textFormat, DirectWriteFont font)
    {
        if (textFormat != 0 && font.TryGetNaturalLineSpacing(out float lineHeight, out float baseline))
        {
            DWriteVTable.SetLineSpacing(textFormat, DWRITE_LINE_SPACING_METHOD.UNIFORM, lineHeight, baseline);
        }
    }
}

using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native;
using Aprillz.MewUI.Native.Constants;
using Aprillz.MewUI.Native.DirectWrite;
using Aprillz.MewUI.Native.Structs;
using Aprillz.MewUI.Resources;
using Aprillz.MewUI.Rendering.Win32;
using Aprillz.MewUI.Text;
namespace Aprillz.MewUI.Rendering.DirectWrite;

internal sealed unsafe partial class DirectWriteFont : FontBase, IGlyphOutlineFont, IWin32TextFace
{
    /// <summary>
    /// Non-zero DWrite custom font collection for private fonts.
    /// Stored so CreateTextFormat can use it.
    /// </summary>
    internal nint PrivateFontCollection { get; private set; }

    /// <summary>The installed families after this one in the requested list, which supply the characters it lacks.</summary>
    internal ListedFontFamily[] ListedFallbacks
    {
        get;
        init
        {
            field = value;
            var families = new string[value.Length];
            for (int i = 0; i < families.Length; i++)
            {
                families[i] = value[i].Family;
            }

            ListedFallbackKey = string.Join(',', families);
        }
    } = [];

    /// <summary>Names the <see cref="ListedFallbacks"/>, for caching what is built from them.</summary>
    internal string ListedFallbackKey { get; private init; } = string.Empty;

    // Cache raw metrics per (family, weight, italic, collection) - size-independent. A family that gains a file gets a new collection.
    // Avoids repeated COM calls (FindFamilyName → GetFontFamily → GetFirstMatchingFont → GetMetrics).
    private static readonly ConcurrentDictionary<(string family, FontWeight weight, bool italic, nint collection), DWRITE_FONT_METRICS?> _metricsCache = new();

    // Native DWrite resources retained for the lifetime of this font for outline
    // extraction (IDWriteFontFace::GetGlyphRunOutline). Cached lazily on first use.
    private readonly nint _dwriteFactoryHandle;
    private readonly uint _outlineDpi;
    private nint _cachedFontFace;
    private bool _faceLookupAttempted;

    // Text formats this font is measured with, one per wrapping: they never change, and every new text needs one.
    private readonly object _measureFormatGate = new();
    private nint _lineMeasureFormat;
    private nint _wrapMeasureFormat;
    private bool _disposed;

    public DirectWriteFont(string family, double size, FontWeight weight, bool italic,
        bool underline, bool strikethrough, nint dwriteFactory, nint privateFontCollection = 0, uint outlineDpi = 96,
        bool gridFitMetrics = false)
        : base(ValidateFamilyName(family), size, weight, italic, underline, strikethrough)
    {
        _dwriteFactoryHandle = dwriteFactory;
        _outlineDpi = outlineDpi;
        if (dwriteFactory == 0 || size <= 0)
        {
            return;
        }

        LoadMetrics(dwriteFactory, privateFontCollection, size, weight, italic);
        if (gridFitMetrics)
        {
            ApplyGridFittedMetrics();
        }
    }

    private void LoadMetrics(nint dwriteFactory, nint privateFontCollection, double size, FontWeight weight, bool italic)
    {
        PrivateFontCollection = privateFontCollection;

        var resolvedFamily = Family;
        var cacheKey = (resolvedFamily, weight, italic, collection: privateFontCollection);

        if (_metricsCache.TryGetValue(cacheKey, out var cached))
        {
            if (cached.HasValue)
            {
                ApplyMetrics(cached.Value, size);
            }

            return;
        }

        // Not cached - do the full COM lookup
        var factory = (IDWriteFactory*)dwriteFactory;
        DWRITE_FONT_METRICS? metrics = null;

        if (privateFontCollection != 0)
        {
            metrics = LoadMetricsFromCollection(factory, privateFontCollection, resolvedFamily, weight, italic);
        }

        metrics ??= LoadMetricsFromCollection(factory, 0, resolvedFamily, weight, italic);

        if (metrics == null)
        {
            var resolved = FontRegistry.Resolve(resolvedFamily);
            if (resolved != null)
            {
                metrics = LoadMetricsFromFile(factory, resolved.Value.SelectFace(weight, italic).FilePath);
            }
        }

        _metricsCache[cacheKey] = metrics;

        if (metrics.HasValue)
        {
            ApplyMetrics(metrics.Value, size);
        }
    }

    private static string ValidateFamilyName(string? family)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            throw new ArgumentException("Font family must be provided by the caller.", nameof(family));
        }

        return family.Trim();
    }

    private static DWRITE_FONT_METRICS? LoadMetricsFromCollection(IDWriteFactory* factory, nint fontCollection,
        string family, FontWeight weight, bool italic)
    {
        nint collection = fontCollection, fontFamily = 0, dwriteFont = 0;
        bool ownCollection = false;
        try
        {
            if (collection == 0)
            {
                int hr2 = DWriteVTable.GetSystemFontCollection(factory, out collection, checkForUpdates: false);
                if (hr2 < 0 || collection == 0)
                {
                    return null;
                }

                ownCollection = true;
            }

            int hr = DWriteVTable.FindFamilyName(collection, family, out uint familyIndex, out int exists);
            if (hr < 0 || exists == 0)
            {
                return null;
            }

            hr = DWriteVTable.GetFontFamily(collection, familyIndex, out fontFamily);
            if (hr < 0 || fontFamily == 0)
            {
                return null;
            }

            var dwWeight = (DWRITE_FONT_WEIGHT)(uint)weight;
            var dwStyle = italic ? DWRITE_FONT_STYLE.ITALIC : DWRITE_FONT_STYLE.NORMAL;
            hr = DWriteVTable.GetFirstMatchingFont(fontFamily, dwWeight,
                DWRITE_FONT_STRETCH.NORMAL, dwStyle, out dwriteFont);
            if (hr < 0 || dwriteFont == 0)
            {
                return null;
            }

            DWriteVTable.GetFontMetrics(dwriteFont, out DWRITE_FONT_METRICS metrics);
            return metrics;
        }
        finally
        {
            ComHelpers.Release(dwriteFont);
            ComHelpers.Release(fontFamily);
            if (ownCollection)
            {
                ComHelpers.Release(collection);
            }
        }
    }

    private static DWRITE_FONT_METRICS? LoadMetricsFromFile(IDWriteFactory* factory, string filePath)
    {
        nint fontFile = 0, fontFace = 0;
        try
        {
            int hr = DWriteVTable.CreateFontFileReference(factory, filePath, out fontFile);
            if (hr < 0 || fontFile == 0)
            {
                return null;
            }

            var faceType = filePath.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)
                ? DWRITE_FONT_FACE_TYPE.CFF
                : DWRITE_FONT_FACE_TYPE.TRUETYPE;

            hr = DWriteVTable.CreateFontFace(factory, faceType, fontFile, 0,
                DWRITE_FONT_SIMULATIONS.NONE, out fontFace);
            if (hr < 0 || fontFace == 0)
            {
                faceType = faceType == DWRITE_FONT_FACE_TYPE.CFF
                    ? DWRITE_FONT_FACE_TYPE.TRUETYPE
                    : DWRITE_FONT_FACE_TYPE.CFF;
                hr = DWriteVTable.CreateFontFace(factory, faceType, fontFile, 0,
                    DWRITE_FONT_SIMULATIONS.NONE, out fontFace);
                if (hr < 0 || fontFace == 0)
                {
                    return null;
                }
            }

            DWriteVTable.GetFontFaceMetrics(fontFace, out DWRITE_FONT_METRICS metrics);
            return metrics;
        }
        finally
        {
            ComHelpers.Release(fontFace);
            ComHelpers.Release(fontFile);
        }
    }

    private void ApplyMetrics(DWRITE_FONT_METRICS metrics, double size)
    {
        if (metrics.designUnitsPerEm == 0)
        {
            return;
        }

        double scale = size / metrics.designUnitsPerEm;
        Ascent = metrics.ascent * scale;
        Descent = metrics.descent * scale;
        double leading = (metrics.ascent + metrics.descent + metrics.lineGap
            - metrics.designUnitsPerEm) * scale;
        InternalLeading = Math.Max(0, leading);
        CapHeight = metrics.capHeight > 0 ? metrics.capHeight * scale : Ascent * 0.7;
        XHeight = metrics.xHeight > 0 ? metrics.xHeight * scale : CapHeight * 0.72;
    }

    /// <summary>
    /// Replaces the design metrics with the ones the GDI-classic rasterizer draws with at this font's
    /// pixel grid, so the baseline and the cap line a line box is trimmed to are where the ink lands.
    /// </summary>
    private void ApplyGridFittedMetrics()
    {
        nint face = ResolveFontFace();
        if (face == 0)
        {
            return;
        }

        if (DWriteVTable.GetGdiCompatibleMetrics(face, (float)Size, PixelsPerDip, out var metrics) < 0
            || metrics.designUnitsPerEm == 0)
        {
            return;
        }

        ApplyMetrics(metrics, Size);
        // The face metrics round each size on their own; the layout the rasterizer draws is what places
        // the baseline, and at some sizes the two land a device pixel apart.
        if (TryGetNaturalLineSpacing(out float lineHeight, out float baseline))
        {
            Ascent = baseline;
            Descent = Math.Max(0, lineHeight - baseline);
        }

        double scale = Size / metrics.designUnitsPerEm;
        if (TryGetGridFittedGlyphTop(face, 'H', out int capTop))
        {
            CapHeight = capTop * scale;
        }

        if (TryGetGridFittedGlyphTop(face, 'x', out int xTop))
        {
            XHeight = xTop * scale;
        }
    }

    private bool TryGetGridFittedGlyphTop(nint face, char character, out int top)
    {
        top = 0;
        uint codePoint = character;
        ushort glyphIndex = 0;
        if (DWriteVTable.GetGlyphIndices(face, &codePoint, 1, &glyphIndex) < 0 || glyphIndex == 0)
        {
            return false;
        }

        DWRITE_GLYPH_METRICS glyphMetrics;
        if (DWriteVTable.GetGdiCompatibleGlyphMetrics(
                face, (float)Size, PixelsPerDip, useGdiNatural: 0, &glyphIndex, 1, &glyphMetrics, isSideways: 0) < 0)
        {
            return false;
        }

        top = glyphMetrics.verticalOriginY - glyphMetrics.topSideBearing;
        return top > 0;
    }

    /// <summary>
    /// Pixel grid the measurements are fitted to. DirectWrite lays glyphs out on this grid, so it
    /// has to match the surface the text is drawn on; 96 DPI leaves the layout unhinted.
    /// </summary>
    private float PixelsPerDip => _outlineDpi > 0 ? _outlineDpi / 96f : 1f;

    private bool _naturalLineResolved;
    private float _naturalLineHeight;
    private float _naturalLineBaseline;

    /// <summary>
    /// Height and baseline, in DIPs, of a line set in this font alone. Every layout of this font pins its
    /// line spacing to these, so a glyph drawn from a fallback font neither grows the line nor moves the
    /// baseline, as the FreeType and CoreText engines keep it.
    /// </summary>
    internal bool TryGetNaturalLineSpacing(out float lineHeight, out float baseline)
    {
        if (!_naturalLineResolved)
        {
            _naturalLineResolved = true;
            if (DirectWriteTextMeasure.TryGetLineMetrics(_dwriteFactoryHandle, this, PixelsPerDip, out double naturalBaseline, out double naturalHeight))
            {
                _naturalLineHeight = (float)naturalHeight;
                _naturalLineBaseline = (float)naturalBaseline;
            }
        }

        lineHeight = _naturalLineHeight;
        baseline = _naturalLineBaseline;
        return lineHeight > 0 && baseline > 0;
    }

    /// <summary>Returns the format this font's text is measured with, or 0; the caller releases it.</summary>
    internal nint AcquireMeasureFormat(TextWrapping wrapping)
    {
        lock (_measureFormatGate)
        {
            // A disposed font has nothing left to release a kept format, so the caller gets the only reference.
            if (_disposed)
            {
                return DirectWriteTextMeasure.CreateTextFormat(_dwriteFactoryHandle, this, wrapping, fontLineSpacing: true);
            }

            ref nint format = ref wrapping == TextWrapping.NoWrap ? ref _lineMeasureFormat : ref _wrapMeasureFormat;
            if (format == 0)
            {
                format = DirectWriteTextMeasure.CreateTextFormat(_dwriteFactoryHandle, this, wrapping, fontLineSpacing: true);
            }

            if (format != 0)
            {
                ComHelpers.AddRef(format);
            }

            return format;
        }
    }

    public TextInkOverhang GetRunInkOverhang(ReadOnlySpan<char> text, double letterSpacing = 0)
        => DirectWriteTextMeasure.GetRunInkOverhang(_dwriteFactoryHandle, this, null, text, PixelsPerDip, letterSpacing);

    public bool TryGetRunBaseline(ReadOnlySpan<char> text, double dpiScale, out double baseline)
    {
        baseline = 0;
        if (text.IsEmpty || _dwriteFactoryHandle == 0)
        {
            return false;
        }

        return DirectWriteTextMeasure.TryGetRunBaseline(
            _dwriteFactoryHandle, this, null, text, dpiScale > 0 ? (float)dpiScale : 1f, out baseline);
    }

    public bool TryGetPrefixAdvances(ReadOnlySpan<char> text, double dpiScale, double letterSpacing, Span<double> destination)
    {
        if (destination.Length < text.Length)
        {
            return false;
        }

        if (text.IsEmpty)
        {
            return true;
        }

        if (_dwriteFactoryHandle == 0)
        {
            return false;
        }

        DirectWriteTextMeasure.FillPrefixAdvances(
            _dwriteFactoryHandle, this, null, text, dpiScale > 0 ? (float)dpiScale : 1f, letterSpacing, destination);
        return true;
    }

    public Size Measure(ReadOnlySpan<char> text, double maxWidthDip, TextWrapping wrapping, double dpiScale)
    {
        if (text.IsEmpty || _dwriteFactoryHandle == 0)
        {
            return default;
        }

        return DirectWriteTextMeasure.Measure(
            _dwriteFactoryHandle, this, null, text, maxWidthDip, wrapping, TextTrimming.None,
            dpiScale > 0 ? (float)dpiScale : 1f, out _);
    }

    public bool TryRasterize(ReadOnlySpan<char> text, in Win32TextRasterizeRequest request, out TextBitmap bitmap)
    {
        if (_dwriteFactoryHandle == 0)
        {
            bitmap = default;
            return false;
        }

        bitmap = DirectWriteTextRasterizer.Rasterize(
            _dwriteFactoryHandle, this, text, request.WidthPx, request.HeightPx, request.Color,
            request.HorizontalAlignment, request.VerticalAlignment, request.Wrapping, request.Trimming,
            request.DpiScale > 0 ? (float)request.DpiScale : 1f, request.Buffer, request.InkInset,
            request.LetterSpacing, request.RasterScale);
        return true;
    }

    public bool TryRasterizeSubpixel(ReadOnlySpan<char> text, in Win32TextRasterizeRequest request,
        out Win32TextCoverage coverage)
    {
        if (_dwriteFactoryHandle == 0)
        {
            coverage = default;
            return false;
        }

        return DirectWriteTextRasterizer.TryRasterizeSubpixel(
            _dwriteFactoryHandle, this, text, request.WidthPx, request.HeightPx,
            request.HorizontalAlignment, request.VerticalAlignment, request.Wrapping, request.Trimming,
            request.DpiScale > 0 ? (float)request.DpiScale : 1f, request.InkInset, request.Buffer,
            request.LetterSpacing, out coverage);
    }

    /// <summary>The DirectWrite factory this font lays text out with, or zero when it has none.</summary>
    internal nint FactoryHandle => _dwriteFactoryHandle;

    /// <summary>
    /// Lays the text out as <see cref="TryRasterize"/> does and hands its glyphs to <paramref name="target"/> instead of
    /// drawing them; false when it cannot be laid out glyph by glyph.
    /// </summary>
    internal bool TryLayoutGlyphs(ReadOnlySpan<char> text, in Win32TextRasterizeRequest request, IDirectWriteGlyphTarget target)
        => _dwriteFactoryHandle != 0 && DirectWriteTextRasterizer.LayoutGlyphs(
            _dwriteFactoryHandle, this, text, request.WidthPx, request.HeightPx,
            request.HorizontalAlignment, request.VerticalAlignment, request.Wrapping, request.Trimming,
            request.DpiScale > 0 ? (float)request.DpiScale : 1f, request.InkInset, request.LetterSpacing,
            request.RasterScale, target);

    public unsafe bool TryAppendGlyphOutline(PathGeometry path, char ch, Point baselineOrigin, out double advance)
    {
        advance = 0;
        if (path is null || Size <= 0)
        {
            return false;
        }

        nint face = ResolveFontFace();
        if (face == 0) return false;

        uint codePoint = ch;
        ushort glyphIndex = 0;
        int hr = DWriteVTable.GetGlyphIndices(face, &codePoint, 1, &glyphIndex);
        if (hr < 0 || glyphIndex == 0) return false;

        // Compute design-units-per-em for advance scaling. Use the cached face's metrics.
        DWriteVTable.GetFontFaceMetrics(face, out var fm);
        if (fm.designUnitsPerEm == 0)
        {
            return false;
        }

        DWRITE_GLYPH_METRICS gm;
        hr = DWriteVTable.GetDesignGlyphMetrics(face, &glyphIndex, 1, &gm, 0);
        if (hr >= 0)
        {
            advance = (double)gm.advanceWidth * Size / fm.designUnitsPerEm;
        }

        nint sink = DWriteGeometrySink.Create(path, baselineOrigin.X, baselineOrigin.Y);
        try
        {
            // emSize = font size in DIPs. DWrite emits outline coords directly in DIPs
            // (no DPI scaling, no hinting grid-fit) - sink handles the Y-flip into SVG
            // top-down screen coords against the supplied baseline origin.
            hr = DWriteVTable.GetGlyphRunOutline(
                face,
                (float)Size,
                &glyphIndex,
                null,    // glyphAdvances - null = use natural advances (we don't need them since we pass advance back manually)
                null,    // glyphOffsets
                1,
                isSideways: 0,
                isRightToLeft: 0,
                sink);
        }
        finally
        {
            DWriteGeometrySink.Destroy(sink);
        }

        return hr >= 0;
    }

    /// <summary>Lazily resolves and caches an <c>IDWriteFontFace</c> for this font's
    /// (family, weight, italic). Lookup goes through the private collection (if any)
    /// first, then the system collection, then a sans-serif fallback if the requested
    /// family isn't installed (e.g. SVG specifies an Apple-only "Optima" on Windows).
    /// Returns 0 on failure; result is cached so repeated calls don't re-walk COM.</summary>
    private unsafe nint ResolveFontFace()
    {
        if (_faceLookupAttempted)
        {
            return _cachedFontFace;
        }
        _faceLookupAttempted = true;

        if (_dwriteFactoryHandle == 0)
        {
            return 0;
        }

        var factory = (IDWriteFactory*)_dwriteFactoryHandle;
        nint face = TryCreateFontFace(factory, PrivateFontCollection, Family);
        if (face == 0)
        {
            face = TryCreateFontFace(factory, 0, Family);
        }
        if (face == 0)
        {
            // Family not installed - fall back to sans-serif so glyphs still render
            // instead of dropping the whole text element. Refresh metrics so callers
            // (cursor advance, baseline) match the substituted face.
            face = TryCreateFontFace(factory, 0, "Segoe UI");
            if (face != 0)
            {
                DWriteVTable.GetFontFaceMetrics(face, out var fmFallback);
                if (fmFallback.designUnitsPerEm > 0)
                {
                    ApplyMetrics(fmFallback, Size);
                }
            }
        }
        _cachedFontFace = face;
        return face;
    }

    public override void Dispose()
    {
        var fontFace = _cachedFontFace;
        _cachedFontFace = 0;
        _faceLookupAttempted = true;
        ComHelpers.Release(fontFace);
        lock (_measureFormatGate)
        {
            _disposed = true;
            ComHelpers.Release(_lineMeasureFormat);
            ComHelpers.Release(_wrapMeasureFormat);
            _lineMeasureFormat = 0;
            _wrapMeasureFormat = 0;
        }

        base.Dispose();
    }

    private unsafe nint TryCreateFontFace(IDWriteFactory* factory, nint fontCollection, string familyName)
    {
        nint collection = fontCollection;
        bool ownCollection = false;
        nint fontFamily = 0;
        nint dwriteFont = 0;
        try
        {
            if (collection == 0)
            {
                int hr = DWriteVTable.GetSystemFontCollection(factory, out collection, checkForUpdates: false);
                if (hr < 0 || collection == 0)
                {
                    return 0;
                }
                ownCollection = true;
            }

            int hr2 = DWriteVTable.FindFamilyName(collection, familyName, out uint familyIndex, out int exists);
            if (hr2 < 0 || exists == 0)
            {
                return 0;
            }

            hr2 = DWriteVTable.GetFontFamily(collection, familyIndex, out fontFamily);
            if (hr2 < 0 || fontFamily == 0)
            {
                return 0;
            }

            var dwWeight = (DWRITE_FONT_WEIGHT)(uint)Weight;
            var dwStyle = IsItalic ? DWRITE_FONT_STYLE.ITALIC : DWRITE_FONT_STYLE.NORMAL;
            hr2 = DWriteVTable.GetFirstMatchingFont(fontFamily, dwWeight,
                DWRITE_FONT_STRETCH.NORMAL, dwStyle, out dwriteFont);
            if (hr2 < 0 || dwriteFont == 0)
            {
                return 0;
            }

            hr2 = DWriteVTable.CreateFontFace(dwriteFont, out nint face);
            if (hr2 < 0 || face == 0)
            {
                return 0;
            }
            return face;
        }
        finally
        {
            ComHelpers.Release(dwriteFont);
            ComHelpers.Release(fontFamily);
            if (ownCollection)
            {
                ComHelpers.Release(collection);
            }
        }
    }
}

/// <summary>A family listed after the one a font draws with, and the collection it lives in (0 for the system's).</summary>
internal readonly record struct ListedFontFamily(string Family, nint Collection);

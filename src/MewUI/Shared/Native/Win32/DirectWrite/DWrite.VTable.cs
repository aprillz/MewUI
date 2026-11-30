using Aprillz.MewUI.Native.Com;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native.DirectWrite;

#pragma warning disable CS0649 // Assigned by native code (COM vtable)

internal unsafe struct IDWriteFactory
{
    public void** lpVtbl;
}

internal static unsafe class DWriteVTable
{
    private const uint GetSystemFontCollectionIndex = 3;
    private const uint CreateRenderingParamsIndex = 10;
    private const uint CreateCustomRenderingParamsIndex = 12;
    private const uint CreateTextFormatIndex = 15;
    private const uint CreateTextLayoutIndex = 18;

    /// <summary>IDWriteFactory::CreateRenderingParams (vtable index 10). Returns the system
    /// default rendering params, which carry the user's per-monitor ClearType calibration
    /// (gamma, enhanced contrast, ClearType level, subpixel geometry). Caller must Release.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateRenderingParams(IDWriteFactory* factory, out nint renderingParams)
    {
        renderingParams = 0;
        nint prms = 0;
        var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, nint*, int>)factory->lpVtbl[CreateRenderingParamsIndex];
        int hr = fn(factory, &prms);
        renderingParams = prms;
        return hr;
    }

    /// <summary>IDWriteFactory::CreateCustomRenderingParams (vtable index 12). Caller must Release.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateCustomRenderingParams(
        IDWriteFactory* factory,
        float gamma,
        float enhancedContrast,
        float clearTypeLevel,
        DWRITE_PIXEL_GEOMETRY pixelGeometry,
        DWRITE_RENDERING_MODE renderingMode,
        out nint renderingParams)
    {
        renderingParams = 0;
        nint prms = 0;
        var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, float, float, float, DWRITE_PIXEL_GEOMETRY, DWRITE_RENDERING_MODE, nint*, int>)factory->lpVtbl[CreateCustomRenderingParamsIndex];
        int hr = fn(factory, gamma, enhancedContrast, clearTypeLevel, pixelGeometry, renderingMode, &prms);
        renderingParams = prms;
        return hr;
    }

    /// <summary>
    /// IDWriteFactory1::CreateCustomRenderingParams (vtable index 25), which additionally carries the
    /// contrast used for grayscale antialiasing. Caller must Release.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateCustomRenderingParams1(
        nint factory1,
        float gamma,
        float enhancedContrast,
        float grayscaleEnhancedContrast,
        float clearTypeLevel,
        DWRITE_PIXEL_GEOMETRY pixelGeometry,
        DWRITE_RENDERING_MODE renderingMode,
        out nint renderingParams)
    {
        renderingParams = 0;
        nint prms = 0;
        var vtbl = *(nint**)factory1;
        var fn = (delegate* unmanaged[Stdcall]<nint, float, float, float, float, DWRITE_PIXEL_GEOMETRY, DWRITE_RENDERING_MODE, nint*, int>)vtbl[25];
        int hr = fn(factory1, gamma, enhancedContrast, grayscaleEnhancedContrast, clearTypeLevel, pixelGeometry, renderingMode, &prms);
        renderingParams = prms;
        return hr;
    }

    /// <summary>
    /// IDWriteFactory2::CreateCustomRenderingParams (vtable index 29), which additionally sets whether glyph
    /// outlines are fitted to the pixel grid. Caller must Release.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateCustomRenderingParams2(
        nint factory2,
        float gamma,
        float enhancedContrast,
        float grayscaleEnhancedContrast,
        float clearTypeLevel,
        DWRITE_PIXEL_GEOMETRY pixelGeometry,
        DWRITE_RENDERING_MODE renderingMode,
        DWRITE_GRID_FIT_MODE gridFitMode,
        out nint renderingParams)
    {
        renderingParams = 0;
        nint prms = 0;
        var vtbl = *(nint**)factory2;
        var fn = (delegate* unmanaged[Stdcall]<nint, float, float, float, float, DWRITE_PIXEL_GEOMETRY, DWRITE_RENDERING_MODE, DWRITE_GRID_FIT_MODE, nint*, int>)vtbl[29];
        int hr = fn(factory2, gamma, enhancedContrast, grayscaleEnhancedContrast, clearTypeLevel, pixelGeometry, renderingMode, gridFitMode, &prms);
        renderingParams = prms;
        return hr;
    }

    /// <summary>Reads the four IDWriteRenderingParams getters (vtable indices 3..6), each a
    /// by-value return: GetGamma, GetEnhancedContrast, GetClearTypeLevel, GetPixelGeometry.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadRenderingParams(
        nint renderingParams,
        out float gamma,
        out float enhancedContrast,
        out float clearTypeLevel,
        out DWRITE_PIXEL_GEOMETRY pixelGeometry)
    {
        var vtbl = *(nint**)renderingParams;
        gamma = ((delegate* unmanaged[Stdcall]<nint, float>)vtbl[3])(renderingParams);
        enhancedContrast = ((delegate* unmanaged[Stdcall]<nint, float>)vtbl[4])(renderingParams);
        clearTypeLevel = ((delegate* unmanaged[Stdcall]<nint, float>)vtbl[5])(renderingParams);
        pixelGeometry = ((delegate* unmanaged[Stdcall]<nint, DWRITE_PIXEL_GEOMETRY>)vtbl[6])(renderingParams);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetSystemFontCollection(IDWriteFactory* factory, out nint fontCollection, bool checkForUpdates)
    {
        fontCollection = 0;
        nint collection = 0;
        int check = checkForUpdates ? 1 : 0;
        var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, nint*, int, int>)factory->lpVtbl[GetSystemFontCollectionIndex];
        int hr = fn(factory, &collection, check);
        fontCollection = collection;
        return hr;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateTextFormat(
        IDWriteFactory* factory,
        string family,
        DWRITE_FONT_WEIGHT weight,
        DWRITE_FONT_STYLE style,
        float size,
        out nint textFormat)
        => CreateTextFormat(factory, family, 0, weight, style, size, out textFormat);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateTextFormat(
        IDWriteFactory* factory,
        string family,
        nint fontCollection,
        DWRITE_FONT_WEIGHT weight,
        DWRITE_FONT_STYLE style,
        float size,
        out nint textFormat)
        => CreateTextFormat(factory, family, fontCollection, weight, style, size,
            Rendering.FontFallback.ResolvedLocale, out textFormat);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateTextFormat(
        IDWriteFactory* factory,
        string family,
        nint fontCollection,
        DWRITE_FONT_WEIGHT weight,
        DWRITE_FONT_STYLE style,
        float size,
        string locale,
        out nint textFormat)
    {
        nint format = 0;
        fixed (char* pFamily = family)
        fixed (char* pLocale = locale)
        {
            var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, char*, nint, DWRITE_FONT_WEIGHT, DWRITE_FONT_STYLE, DWRITE_FONT_STRETCH, float, char*, nint*, int>)factory->lpVtbl[CreateTextFormatIndex];
            int hr = fn(factory, pFamily, fontCollection, weight, style, DWRITE_FONT_STRETCH.NORMAL, size, pLocale, &format);
            textFormat = format;
            return hr;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateTextLayout(
        IDWriteFactory* factory,
        string text,
        nint textFormat,
        float maxWidth,
        float maxHeight,
        out nint textLayout)
    {
        nint layout = 0;
        fixed (char* pText = text)
        {
            var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, char*, uint, nint, float, float, nint*, int>)factory->lpVtbl[CreateTextLayoutIndex];
            int hr = fn(factory, pText, (uint)text.Length, textFormat, maxWidth, maxHeight, &layout);
            textLayout = layout;
            return hr;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateTextLayout(
        IDWriteFactory* factory,
        ReadOnlySpan<char> text,
        nint textFormat,
        float maxWidth,
        float maxHeight,
        out nint textLayout)
    {
        nint layout = 0;
        fixed (char* pText = text)
        {
            var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, char*, uint, nint, float, float, nint*, int>)factory->lpVtbl[CreateTextLayoutIndex];
            int hr = fn(factory, pText, (uint)text.Length, textFormat, maxWidth, maxHeight, &layout);
            textLayout = layout;
            return hr;
        }
    }

    /// <summary>
    /// IDWriteFactory::CreateGdiCompatibleTextLayout (vtable index 19). Lays text out on GDI's
    /// metrics for the given pixels-per-DIP.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateGdiCompatibleTextLayout(
        IDWriteFactory* factory,
        ReadOnlySpan<char> text,
        nint textFormat,
        float maxWidth,
        float maxHeight,
        float pixelsPerDip,
        bool useGdiNatural,
        out nint textLayout)
    {
        nint layout = 0;
        fixed (char* pText = text)
        {
            var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, char*, uint, nint, float, float, float, void*, int, nint*, int>)factory->lpVtbl[19];
            int hr = fn(factory, pText, (uint)text.Length, textFormat, maxWidth, maxHeight, pixelsPerDip, null, useGdiNatural ? 1 : 0, &layout);
            textLayout = layout;
            return hr;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SetTextAlignment(nint textFormat, DWRITE_TEXT_ALIGNMENT alignment)
    {
        var vtbl = *(nint**)textFormat;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_TEXT_ALIGNMENT, int>)vtbl[3];
        return fn(textFormat, alignment);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SetParagraphAlignment(nint textFormat, DWRITE_PARAGRAPH_ALIGNMENT alignment)
    {
        var vtbl = *(nint**)textFormat;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_PARAGRAPH_ALIGNMENT, int>)vtbl[4];
        return fn(textFormat, alignment);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SetWordWrapping(nint textFormat, DWRITE_WORD_WRAPPING wrapping)
    {
        var vtbl = *(nint**)textFormat;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_WORD_WRAPPING, int>)vtbl[5];
        return fn(textFormat, wrapping);
    }

    /// <summary>IDWriteTextFormat::SetLineSpacing (vtable index 10); spacing and baseline are in DIPs.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SetLineSpacing(nint textFormat, DWRITE_LINE_SPACING_METHOD method, float lineSpacing, float baseline)
    {
        var vtbl = *(nint**)textFormat;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_LINE_SPACING_METHOD, float, float, int>)vtbl[10];
        return fn(textFormat, method, lineSpacing, baseline);
    }

    /// <summary>
    /// IDWriteTextFormat::SetTrimming (vtable index 9).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SetTrimming(nint textFormat, in DWRITE_TRIMMING trimming, nint trimmingSign)
    {
        var vtbl = *(nint**)textFormat;
        fixed (DWRITE_TRIMMING* pTrimming = &trimming)
        {
            var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_TRIMMING*, nint, int>)vtbl[9];
            return fn(textFormat, pTrimming, trimmingSign);
        }
    }

    /// <summary>
    /// IDWriteFactory::CreateEllipsisTrimmingSign (vtable index 20).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateEllipsisTrimmingSign(IDWriteFactory* factory, nint textFormat, out nint trimmingSign)
    {
        trimmingSign = 0;
        nint sign = 0;
        var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, nint, nint*, int>)factory->lpVtbl[20];
        int hr = fn(factory, textFormat, &sign);
        trimmingSign = sign;
        return hr;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetMetrics(nint textLayout, out DWRITE_TEXT_METRICS metrics)
    {
        metrics = default;
        var vtbl = *(nint**)textLayout;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_TEXT_METRICS*, int>)vtbl[60];
        fixed (DWRITE_TEXT_METRICS* p = &metrics)
        {
            return fn(textLayout, p);
        }
    }

    /// <summary>IDWriteTextLayout::GetLineMetrics (vtable index 59).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetFirstLineMetrics(nint textLayout, out DWRITE_LINE_METRICS metrics)
    {
        metrics = default;
        uint actualLineCount = 0;
        var vtbl = *(nint**)textLayout;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_LINE_METRICS*, uint, uint*, int>)vtbl[59];
        fixed (DWRITE_LINE_METRICS* metricsPointer = &metrics)
        {
            return fn(textLayout, metricsPointer, 1, &actualLineCount);
        }
    }

    /// <summary>IDWriteTextLayout::GetOverhangMetrics (vtable index 61).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetOverhangMetrics(nint textLayout, out DWRITE_OVERHANG_METRICS overhangs)
    {
        overhangs = default;
        var vtbl = *(nint**)textLayout;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_OVERHANG_METRICS*, int>)vtbl[61];
        fixed (DWRITE_OVERHANG_METRICS* p = &overhangs)
        {
            return fn(textLayout, p);
        }
    }

    // --- IDWriteFactory: CreateFontFileReference (vtable index 7) ---

    /// <summary>IDWriteFactory::CreateFontFileReference (vtable index 7).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateFontFileReference(IDWriteFactory* factory, string filePath, out nint fontFile)
    {
        fontFile = 0;
        nint ff = 0;
        fixed (char* pPath = filePath)
        {
            // IDWriteFactory::CreateFontFileReference(filePath, lastWriteTime, fontFile)
            // lastWriteTime = null → use current file time
            var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, char*, void*, nint*, int>)factory->lpVtbl[7];
            int hr = fn(factory, pPath, null, &ff);
            fontFile = ff;
            return hr;
        }
    }

    // --- IDWriteFactory: CreateFontFace (vtable index 9) ---

    /// <summary>IDWriteFactory::CreateFontFace (vtable index 9).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateFontFace(IDWriteFactory* factory, DWRITE_FONT_FACE_TYPE faceType,
        nint fontFile, uint faceIndex, DWRITE_FONT_SIMULATIONS simulations, out nint fontFace)
    {
        fontFace = 0;
        nint face = 0;
        nint pFile = fontFile;
        // IDWriteFactory::CreateFontFace(faceType, numberOfFiles, fontFiles[], faceIndex, simulations, fontFace)
        var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, DWRITE_FONT_FACE_TYPE, uint, nint*, uint, DWRITE_FONT_SIMULATIONS, nint*, int>)factory->lpVtbl[9];
        int hr = fn(factory, faceType, 1, &pFile, faceIndex, simulations, &face);
        fontFace = face;
        return hr;
    }

    // --- IDWriteFontFace: GetMetrics (vtable index 7) ---

    /// <summary>IDWriteFontFace::GetMetrics (vtable index 8). void return.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void GetFontFaceMetrics(nint fontFace, out DWRITE_FONT_METRICS metrics)
    {
        metrics = default;
        var vtbl = *(nint**)fontFace;
        // IDWriteFontFace: IUnknown(3) + GetType(3) + GetFiles(4) + GetIndex(5)
        //                  + GetSimulations(6) + IsSymbolFont(7) + GetMetrics(8)
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_FONT_METRICS*, void>)vtbl[8];
        fixed (DWRITE_FONT_METRICS* p = &metrics)
        {
            fn(fontFace, p);
        }
    }

    // --- IDWriteFontCollection vtable ---

    /// <summary>IDWriteFontCollection::FindFamilyName (vtable index 5).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FindFamilyName(nint fontCollection, string familyName, out uint index, out int exists)
    {
        index = 0;
        exists = 0;
        uint idx = 0;
        int ex = 0;
        var vtbl = *(nint**)fontCollection;
        fixed (char* pName = familyName)
        {
            var fn = (delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)vtbl[5];
            int hr = fn(fontCollection, pName, &idx, &ex);
            index = idx;
            exists = ex;
            return hr;
        }
    }

    /// <summary>IDWriteFontCollection::GetFontFamily (vtable index 4).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetFontFamily(nint fontCollection, uint index, out nint fontFamily)
    {
        fontFamily = 0;
        nint ff = 0;
        var vtbl = *(nint**)fontCollection;
        var fn = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)vtbl[4];
        int hr = fn(fontCollection, index, &ff);
        fontFamily = ff;
        return hr;
    }

    /// <summary>IDWriteFontFamily::GetFirstMatchingFont (vtable index 7).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetFirstMatchingFont(nint fontFamily, DWRITE_FONT_WEIGHT weight, DWRITE_FONT_STRETCH stretch, DWRITE_FONT_STYLE style, out nint matchingFont)
    {
        matchingFont = 0;
        nint mf = 0;
        var vtbl = *(nint**)fontFamily;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_FONT_WEIGHT, DWRITE_FONT_STRETCH, DWRITE_FONT_STYLE, nint*, int>)vtbl[7];
        int hr = fn(fontFamily, weight, stretch, style, &mf);
        matchingFont = mf;
        return hr;
    }

    /// <summary>IDWriteFont::GetMetrics (vtable index 11).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void GetFontMetrics(nint dwriteFont, out DWRITE_FONT_METRICS metrics)
    {
        metrics = default;
        var vtbl = *(nint**)dwriteFont;
        // IDWriteFont::GetMetrics is void return (not HRESULT).
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_FONT_METRICS*, void>)vtbl[11];
        fixed (DWRITE_FONT_METRICS* p = &metrics)
        {
            fn(dwriteFont, p);
        }
    }

    /// <summary>IDWriteFont::CreateFontFace (vtable index 13). Caller must Release.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateFontFace(nint dwriteFont, out nint fontFace)
    {
        fontFace = 0;
        nint ff = 0;
        var vtbl = *(nint**)dwriteFont;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[13];
        int hr = fn(dwriteFont, &ff);
        fontFace = ff;
        return hr;
    }

    /// <summary>IDWriteFontFace::GetGlyphIndices (vtable index 11).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetGlyphIndices(nint fontFace, uint* codePoints, uint codePointCount, ushort* glyphIndices)
    {
        var vtbl = *(nint**)fontFace;
        var fn = (delegate* unmanaged[Stdcall]<nint, uint*, uint, ushort*, int>)vtbl[11];
        return fn(fontFace, codePoints, codePointCount, glyphIndices);
    }

    /// <summary>IDWriteFontFace::GetGlyphRunOutline (vtable index 14).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetGlyphRunOutline(
        nint fontFace,
        float emSize,
        ushort* glyphIndices,
        float* glyphAdvances,
        DWRITE_GLYPH_OFFSET* glyphOffsets,
        uint glyphCount,
        int isSideways,
        int isRightToLeft,
        nint geometrySink)
    {
        var vtbl = *(nint**)fontFace;
        var fn = (delegate* unmanaged[Stdcall]<nint, float, ushort*, float*, DWRITE_GLYPH_OFFSET*, uint, int, int, nint, int>)vtbl[14];
        return fn(fontFace, emSize, glyphIndices, glyphAdvances, glyphOffsets, glyphCount, isSideways, isRightToLeft, geometrySink);
    }

    /// <summary>IDWriteFontFace::GetDesignGlyphMetrics (vtable index 10).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetDesignGlyphMetrics(nint fontFace, ushort* glyphIndices, uint glyphCount, DWRITE_GLYPH_METRICS* glyphMetrics, int isSideways)
    {
        var vtbl = *(nint**)fontFace;
        var fn = (delegate* unmanaged[Stdcall]<nint, ushort*, uint, DWRITE_GLYPH_METRICS*, int, int>)vtbl[10];
        return fn(fontFace, glyphIndices, glyphCount, glyphMetrics, isSideways);
    }

    /// <summary>IDWriteFontFace::GetGdiCompatibleMetrics (vtable index 16). Null transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetGdiCompatibleMetrics(nint fontFace, float emSize, float pixelsPerDip, out DWRITE_FONT_METRICS metrics)
    {
        metrics = default;
        var vtbl = *(nint**)fontFace;
        var fn = (delegate* unmanaged[Stdcall]<nint, float, float, nint, DWRITE_FONT_METRICS*, int>)vtbl[16];
        fixed (DWRITE_FONT_METRICS* pointer = &metrics)
        {
            return fn(fontFace, emSize, pixelsPerDip, 0, pointer);
        }
    }

    /// <summary>IDWriteFontFace::GetGdiCompatibleGlyphMetrics (vtable index 17). Null transform.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetGdiCompatibleGlyphMetrics(nint fontFace, float emSize, float pixelsPerDip, int useGdiNatural,
        ushort* glyphIndices, uint glyphCount, DWRITE_GLYPH_METRICS* glyphMetrics, int isSideways)
    {
        var vtbl = *(nint**)fontFace;
        var fn = (delegate* unmanaged[Stdcall]<nint, float, float, nint, int, ushort*, uint, DWRITE_GLYPH_METRICS*, int, int>)vtbl[17];
        return fn(fontFace, emSize, pixelsPerDip, 0, useGdiNatural, glyphIndices, glyphCount, glyphMetrics, isSideways);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_GLYPH_OFFSET
{
    public float advanceOffset;
    public float ascenderOffset;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_GLYPH_METRICS
{
    public int leftSideBearing;
    public uint advanceWidth;
    public int rightSideBearing;
    public int topSideBearing;
    public uint advanceHeight;
    public int bottomSideBearing;
    public int verticalOriginY;
}

/// <summary>
/// IDWriteFactory2+ vtable helpers for font fallback builder.
/// IDWriteFactory2 inherits from IDWriteFactory1 which inherits from IDWriteFactory.
/// </summary>
internal static unsafe class DWriteFactory2VTable
{
    // IDWriteFactory:  3 (IUnknown) + 21 methods = vtable[0..23]
    // IDWriteFactory1: extends with 2 methods   = vtable[24..25]
    // IDWriteFactory2: extends with 4 methods   = vtable[26..29]

    /// <summary>
    /// IDWriteFactory2::GetSystemFontFallback (vtable index 26).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetSystemFontFallback(IDWriteFactory* factory, out nint fontFallback)
    {
        fontFallback = 0;
        nint fb = 0;
        var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, nint*, int>)factory->lpVtbl[26];
        int hr = fn(factory, &fb);
        fontFallback = fb;
        return hr;
    }

    /// <summary>
    /// IDWriteFactory2::CreateFontFallbackBuilder (vtable index 27).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateFontFallbackBuilder(IDWriteFactory* factory, out nint builder)
    {
        builder = 0;
        nint b = 0;
        var fn = (delegate* unmanaged[Stdcall]<IDWriteFactory*, nint*, int>)factory->lpVtbl[27];
        int hr = fn(factory, &b);
        builder = b;
        return hr;
    }
}

/// <summary>
/// IDWriteFontFallbackBuilder vtable helpers.
/// </summary>
internal static unsafe class DWriteFontFallbackBuilderVTable
{
    /// <summary>
    /// IDWriteFontFallbackBuilder::AddMapping (vtable index 3).
    /// Maps a set of Unicode ranges to one or more font families with a locale and scale.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AddMapping(
        nint builder,
        DWRITE_UNICODE_RANGE* ranges,
        uint rangesCount,
        char** targetFamilyNames,
        uint targetFamilyNamesCount,
        nint fontCollection,
        char* localeName,
        char* baseFamilyName,
        float scale)
    {
        var vtbl = *(nint**)builder;
        var fn = (delegate* unmanaged[Stdcall]<nint, DWRITE_UNICODE_RANGE*, uint, char**, uint, nint, char*, char*, float, int>)vtbl[3];
        return fn(builder, ranges, rangesCount, targetFamilyNames, targetFamilyNamesCount, fontCollection, localeName, baseFamilyName, scale);
    }

    /// <summary>
    /// IDWriteFontFallbackBuilder::AddMappings (vtable index 4).
    /// Copies all mappings from an existing IDWriteFontFallback.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AddMappings(nint builder, nint fontFallback)
    {
        var vtbl = *(nint**)builder;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[4];
        return fn(builder, fontFallback);
    }

    /// <summary>
    /// IDWriteFontFallbackBuilder::CreateFontFallback (vtable index 5).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CreateFontFallback(nint builder, out nint fontFallback)
    {
        fontFallback = 0;
        nint fb = 0;
        var vtbl = *(nint**)builder;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[5];
        int hr = fn(builder, &fb);
        fontFallback = fb;
        return hr;
    }
}

/// <summary>IDWriteTextLayout1 vtable helper for per-cluster character spacing.</summary>
internal static unsafe class DWriteTextLayout1VTable
{
    private static readonly Guid IID_IDWriteTextLayout1 = new("9064D822-80A7-465C-A986-DF65F78B8FEB");

    /// <summary>
    /// IDWriteTextLayout1::SetCharacterSpacing (vtable index 69) over the first
    /// <paramref name="textLength"/> code units: <paramref name="trailingSpacing"/> DIPs after every
    /// cluster, no advance pushed below zero. QIs for IDWriteTextLayout1 first; returns E_NOINTERFACE
    /// where the system has none, and the layout then keeps its natural advances.
    /// </summary>
    public static int SetTrailingCharacterSpacing(nint textLayout, float trailingSpacing, uint textLength)
    {
        int hr = ComHelpers.QueryInterface(textLayout, in IID_IDWriteTextLayout1, out nint layout1);
        if (hr < 0 || layout1 == 0) return hr;

        var vtbl = *(nint**)layout1;
        var fn = (delegate* unmanaged[Stdcall]<nint, float, float, float, DWRITE_TEXT_RANGE, int>)vtbl[69];
        hr = fn(layout1, 0f, trailingSpacing, 0f, new DWRITE_TEXT_RANGE { startPosition = 0, length = textLength });
        ComHelpers.Release(layout1);
        return hr;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_TEXT_RANGE
{
    public uint startPosition;
    public uint length;
}

/// <summary>
/// IDWriteTextLayout vtable helper for setting custom font fallback.
/// IDWriteTextLayout2 extends IDWriteTextLayout1 extends IDWriteTextLayout extends IDWriteTextFormat.
/// </summary>
internal static unsafe class DWriteTextLayout2VTable
{
    // IDWriteTextLayout2 IID - required for SetFontFallback.
    private static readonly Guid IID_IDWriteTextLayout2 = new("1093C18F-8D5E-43F0-B064-0917311B525E");

    // IDWriteTextFormat:  3 (IUnknown) + 25 methods = vtable[0..27]
    // IDWriteTextLayout:  +39 methods               = vtable[28..66]
    // IDWriteTextLayout1: +4 methods                 = vtable[67..70]
    // IDWriteTextLayout2: +9 methods                 = vtable[71..79]
    //   SetFontFallback = 78

    /// <summary>
    /// IDWriteTextLayout2::SetFontFallback (vtable index 78).
    /// QIs for IDWriteTextLayout2 first; returns E_NOINTERFACE if unavailable.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SetFontFallback(nint textLayout, nint fontFallback)
    {
        int hr = ComHelpers.QueryInterface(textLayout, in IID_IDWriteTextLayout2, out nint layout2);
        if (hr < 0 || layout2 == 0) return hr;

        var vtbl = *(nint**)layout2;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[78];
        hr = fn(layout2, fontFallback);
        ComHelpers.Release(layout2);
        return hr;
    }
}

/// <summary>IDWriteFont2 vtable helper; the interface is available from Windows 8.1.</summary>
internal static unsafe class DWriteFont2VTable
{
    private static readonly Guid IID_IDWriteFont2 = new("29748ED6-8C9C-4A6A-BE0B-D912E8538944");

    /// <summary>IDWriteFont2::IsColorFont (vtable index 18). False where the interface is unavailable.</summary>
    public static bool IsColorFont(nint font)
    {
        if (ComHelpers.QueryInterface(font, in IID_IDWriteFont2, out nint font2) < 0 || font2 == 0)
        {
            return false;
        }

        var vtbl = *(nint**)font2;
        var fn = (delegate* unmanaged[Stdcall]<nint, int>)vtbl[18];
        bool isColor = fn(font2) != 0;
        ComHelpers.Release(font2);
        return isColor;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_UNICODE_RANGE
{
    public uint first;
    public uint last;
}

#pragma warning restore CS0649

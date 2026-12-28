using System.Numerics;

using Aprillz.MewUI.Native;
using Aprillz.MewUI.Rendering.DirectWrite;
using Aprillz.MewUI.Rendering.Gdi;
using Aprillz.MewUI.Rendering.OpenGL;
using Aprillz.MewUI.Text;
using Aprillz.MewVG;
using Aprillz.MewUI.Rendering.Win32;

namespace Aprillz.MewUI.Rendering.MewVG;

internal sealed partial class MewVGWin32GraphicsContext
{
    private readonly IWin32FrameSession _frameSession;
    private readonly MewVGTextCache _textCache;
    private readonly Action<GpuInteropInvalidatedEventArgs>? _gpuInteropInvalidated;
    private readonly HashSet<GpuDeviceIdentity> _reportedExternalMismatches = new();
    private readonly MewVGGlyphRunBuilder _glyphRunBuilder = new();
    private MewVGDirectWriteGlyphTarget? _glyphTarget;
    private GdiMeasurementContext? _measureContext;

    private MewVGWin32GraphicsContext(
        IWin32FrameSession frameSession,
        Action<GpuInteropInvalidatedEventArgs>? gpuInteropInvalidated)
    {
        _frameSession = frameSession;
        _vg = frameSession.Vg;
        _textCache = frameSession.TextCache;
        _gpuInteropInvalidated = gpuInteropInvalidated;
    }

    internal static MewVGWin32GraphicsContext CreateForWindow(
        MewVGWin32WindowResources resources,
        IMewVGOffscreenSurfaceProvider offscreenProvider,
        nint hwnd,
        nint hdc,
        Action<GpuInteropInvalidatedEventArgs>? gpuInteropInvalidated)
        => new(new WindowBackbufferFrameSession(resources, offscreenProvider, hwnd, hdc), gpuInteropInvalidated);

    /// <summary>
    /// Builds a graphics context that renders into a pixel surface (FBO) while
    /// piggybacking on the WGL context that is already current on the calling
    /// thread. The supplied <paramref name="offscreen"/> resources must have
    /// been borrowed via
    /// <see cref="IMewVGOffscreenSurfaceProvider.AcquireSurface"/>; the
    /// context takes ownership and returns it to the provider on Dispose.
    /// </summary>
    internal static MewVGWin32GraphicsContext CreateForOffscreen(
        MewVGGLOffscreenSurface offscreen,
        IMewVGOffscreenSurfaceProvider offscreenProvider,
        OpenGLPixelRenderSurface pixelSurface,
        nint hdc)
        => new(new OffscreenPixelSurfaceFrameSession(offscreen, offscreenProvider, pixelSurface, hdc), gpuInteropInvalidated: null);

    internal static MewVGWin32GraphicsContext CreateForLayeredWindow(
        MewVGWin32WindowResources resources,
        IMewVGOffscreenSurfaceProvider offscreenProvider,
        nint hwnd,
        nint hdc,
        OpenGLPixelRenderSurface pixelSurface)
        => new(new WindowPixelSurfaceFrameSession(resources, offscreenProvider, hwnd, hdc, pixelSurface), gpuInteropInvalidated: null);

    internal void SetWindowTarget(nint hwnd, nint hdc)
        => (_frameSession as WindowBackbufferFrameSession)?.SetTarget(hwnd, hdc);

    /// <summary>Binds the framebuffer this frame draws into.</summary>
    private void BindFrameTarget() => _frameSession.BindFrameTarget();

    /// <summary>The surface this frame draws into, or null for a window frame.</summary>
    private OpenGLPixelRenderSurface? FramePixelSurface => _frameSession.PixelSurfaceTarget;

    private static nint GetCurrentGLContext() => Native.OpenGL32.wglGetCurrentContext();

    partial void DestroyPlatform()
    {
        // Drop the resources' cached reference to this instance. Without this
        // step, MewVGWindowResources.GetOrCreateContext keeps handing out the
        // disposed context after a window resize. Reusing it is doubly broken:
        // its _saveStack has already been Returned to the pool, so any later
        // Rent (e.g. by an offscreen context creation) hands back the
        // same Stack instance and the two contexts end up sharing state.
        _frameSession.DisposeContext(this);

        // Return our borrowed offscreen NVG to the pool so a sibling or
        // subsequent offscreen pass can reuse it. Done after the NVG's frame
        // has fully ended (OnEndFrame was called before OnDispose).
    }

    partial void BeginFramePlatform()
    {
        // Main rendering: take ownership of the WGL context for this frame.
        // Offscreen rendering: caller already has the main context current;
        // reuse it so there is no wglMakeCurrent roundtrip.
        try
        {
            _frameSession.BeginFrame();

            _frameSession.PixelSurfaceTarget?.SetContentSize(_viewportWidthPx, _viewportHeightPx);
            GL.Viewport(0, 0, _viewportWidthPx, _viewportHeightPx);

            _vg.BeginFrame((float)_viewportWidthDip, (float)_viewportHeightDip, (float)DpiScale);
            _vg.ResetTransform();
            _vg.ResetScissor();
            if (_frameSession is WindowBackbufferFrameSession window && window.IsTopDown)
            {
                SetTargetOrientation(true);
            }
        }
        catch
        {
            _frameSession.AbortFrame();
            throw;
        }
    }

    partial void EndFramePlatform()
    {
        _measureContext?.Dispose();
        _measureContext = null;

        // MewVGContext.Flush rebinds program / VAO / textures unconditionally, but
        // does NOT touch glViewport or the framebuffer binding. Restore both
        // to OUR target before flushing so nested offscreen passes (which
        // bind their own FBO and unbind to 0 on EndFrame) cannot leave us
        // flushing into the wrong target. Without this, an outer pass whose
        // BeginFrame bound FBO_A, then ran an inner pass that ended with
        // FBO=0, would Flush into the default backbuffer (or a tiny inner
        // viewport), losing every queued outer draw.
        try
        {
            _frameSession.BindFrameTarget();
            GL.Viewport(0, 0, _viewportWidthPx, _viewportHeightPx);

            FlushGlyphUploads();
            _vg.EndFrame();

            _frameSession.EndFrame();
        }
        catch
        {
            _frameSession.AbortFrame();
            throw;
        }
    }

    partial void FlushGlyphUploads() => _textCache.FlushGlyphUploads();

    private static int GetSwapInterval()
    {
        if (!Application.IsRunning)
        {
            return 1;
        }

        // The continuous loop and opt-in host pacing both wait outside SwapBuffers.
        return Application.Current.RenderLoopSettings.PresentWaitsForDisplay && !MewVGWin32GraphicsFactory.UseHostFramePacing ? 1 : 0;
    }

    #region Text Rendering

    private GdiMeasurementContext EnsureMeasureContext()
        => _measureContext ??= new GdiMeasurementContext((uint)Math.Round(DpiScale * 96));

    /// <summary>Cache identity for a face that has no native font handle to key on.</summary>
    private static string DescribeFace(IFont font)
        => string.Create(null, stackalloc char[128],
            $"{font.Family}|{(int)font.Weight}|{(font.IsItalic ? 1 : 0)}{(font.IsUnderline ? 1 : 0)}{(font.IsStrikethrough ? 1 : 0)}");

    private Size MeasureTextCore(ReadOnlySpan<char> text, IFont font)
        => EnsureMeasureContext().MeasureText(text, font);

    private Size MeasureTextCore(ReadOnlySpan<char> text, IFont font, double maxWidth)
        => EnsureMeasureContext().MeasureText(text, font, maxWidth);

    protected override TextInkOverhang MeasureRunInkOverhang(ReadOnlySpan<char> text, BackendTextFormat format, BackendTextLayout layout)
        => format.Font is IWin32TextFace face
            ? Win32TextFaceRuns.ShiftInkOverhang(face.GetRunInkOverhang(text, format.LetterSpacing), layout.RasterOriginOffsetY)
            : TextInkOverhang.None;

    public override Size MeasureText(ReadOnlySpan<char> text, IFont font)
        => MeasureTextCore(text, font);

    public override Size MeasureText(ReadOnlySpan<char> text, IFont font, double maxWidth)
        => MeasureTextCore(text, font, maxWidth);

    public override BackendTextLayout CreateBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, in BackendTextLayoutConstraints constraints)
    {
        var bounds = constraints.Bounds;
        var safeBounds = new Rect(bounds.X, bounds.Y,
            double.IsPositiveInfinity(bounds.Width) ? 0 : bounds.Width,
            double.IsPositiveInfinity(bounds.Height) ? 0 : bounds.Height);

        Size measured;
        if (format.Wrapping == TextWrapping.NoWrap && safeBounds.Width > 0 && safeBounds.Height > 0)
        {
            // A run arrives with the box the text engine measured for it, and drawing here reads only that
            // box; measuring the text again would shape it a second time for nothing.
            measured = new Size(safeBounds.Width, safeBounds.Height);
        }
        else if (format.Wrapping == TextWrapping.NoWrap)
        {
            measured = MeasureTextCore(text, format.Font);
        }
        else
        {
            double maxWidth = safeBounds.Width > 0 ? safeBounds.Width : MeasureTextCore(text, format.Font).Width;
            measured = MeasureTextCore(text, format.Font, maxWidth);
        }

        var boundsPx = ToPixelRect(safeBounds);
        int widthPx = boundsPx.Width;
        int heightPx = boundsPx.Height;

        if (widthPx <= 0 || heightPx <= 0)
        {
            widthPx = Math.Max(1, RenderingUtil.CeilToPixelInt(measured.Width, DpiScale));
            heightPx = Math.Max(1, RenderingUtil.CeilToPixelInt(measured.Height, DpiScale));
        }

        double effectiveMaxWidth = safeBounds.Width > 0 ? safeBounds.Width : measured.Width;
        var effectiveBounds = new Rect(safeBounds.X, safeBounds.Y,
            widthPx / DpiScale, heightPx / DpiScale);

        return new BackendTextLayout
        {
            MeasuredSize = measured,
            EffectiveBounds = effectiveBounds,
            EffectiveMaxWidth = effectiveMaxWidth,
            ContentHeight = measured.Height,
            RasterOriginOffsetY = Win32TextFaceRuns.ResolveOriginOffsetY(text, format.Font, format.Wrapping, DpiScale)
        };
    }

    // Set while a transient run is drawn: text that changes every frame goes through the cache's
    // per-frame scratch textures instead of its keyed entries.
    private bool _transientText;

    public override void DrawBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, BackendTextLayout layout, Color color, object? owner)
    {
        _transientText = ReferenceEquals(owner, Aprillz.MewUI.Text.TransientText.Owner);
        try
        {
            DrawBackendTextLayout(text, format, layout, color);
        }
        finally
        {
            _transientText = false;
        }
    }

    public override void DrawBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, BackendTextLayout layout, Color color)
    {
        if (text.IsEmpty) return;
        if (format.Font is not IWin32TextFace face) return;
        // Null on the DirectWrite branch, where the face rasterizes the run itself.
        var gdiFont = format.Font as GdiFont;

        var bounds = layout.EffectiveBounds;
        var boundsPx = ToPixelRect(bounds);
        int widthPx = boundsPx.Width;
        int heightPx = boundsPx.Height;

        if (widthPx <= 0 || heightPx <= 0) return;

        // A text-engine run rasterizes into a bitmap grown by its ink overhang plus one antialiasing
        // pixel per side, and lays out in the inner box, so ink past the run box is kept.
        var inkInset = TextInkInsetPx.FromOverhang(layout.InkOverhang, DpiScale);
        if (inkInset.HasInset)
        {
            widthPx += inkInset.Left + inkInset.Right;
            heightPx += inkInset.Top + inkInset.Bottom;
            boundsPx = new PixelRect(boundsPx.Left - inkInset.Left, boundsPx.Top - inkInset.Top, widthPx, heightPx);
        }
        double insetLeftDip = inkInset.Left / DpiScale;
        double insetTopDip = inkInset.Top / DpiScale;
        // A text-engine run is pulled back to the baseline the engine placed it on, by whole pixels.
        double originOffsetDip = layout.InkOverhang.HasValue
            ? RenderingUtil.RoundToPixelInt(layout.RasterOriginOffsetY, DpiScale) / DpiScale
            : 0;

        widthPx = ClampTextRasterExtent(widthPx, boundsPx, axis: 0);
        heightPx = ClampTextRasterExtent(heightPx, boundsPx, axis: 1);
        boundsPx = new PixelRect(boundsPx.Left, boundsPx.Top, widthPx, heightPx);

        if (_clipBoundsWorld.HasValue)
        {
            var c = _clipBoundsWorld.Value;
            // Transform the full text rect (rotation/skew aware, not just translation) before the clip test, so
            // rotated text is not wrongly culled and skipped.
            var worldText = TransformRectToWorldAABB(new Rect(
                bounds.X - insetLeftDip, bounds.Y - insetTopDip + originOffsetDip, widthPx / DpiScale, heightPx / DpiScale));
            if (worldText.Right <= c.X || worldText.X >= c.Right || worldText.Bottom <= c.Y || worldText.Y >= c.Bottom)
                return;
        }

        var originalBounds = layout.EffectiveBounds;
        double drawX = originalBounds.X;
        double drawY = originalBounds.Y;
        double widthDip = widthPx / DpiScale;
        double heightDip = heightPx / DpiScale;

        if (originalBounds.Width > 0)
        {
            drawX = format.HorizontalAlignment switch
            {
                TextAlignment.Center => originalBounds.X + (originalBounds.Width - widthDip) * 0.5,
                TextAlignment.Right => originalBounds.X + originalBounds.Width - widthDip,
                _ => originalBounds.X
            };
        }

        if (originalBounds.Height > 0)
        {
            drawY = format.VerticalAlignment switch
            {
                TextAlignment.Center => originalBounds.Y + (originalBounds.Height - heightDip) * 0.5,
                TextAlignment.Bottom => originalBounds.Y + originalBounds.Height - heightDip,
                _ => originalBounds.Y
            };
        }

        if (_textPixelSnap)
        {
            if (_transform.M12 == 0f && _transform.M21 == 0f)
            {
                var snappedOrigin = RenderingUtil.SnapTextOriginToDevice(new Point(drawX, drawY), _transform, DpiScale);
                drawX = snappedOrigin.X;
                drawY = snappedOrigin.Y;
            }
            else if (Matrix3x2.Invert(_transform, out var inv))
            {
                // Rotated: snap the glyph origin on the DEVICE grid (post-transform), then map back to local, so a
                // quarter turn lands texel-on-pixel regardless of where the rotation centre fell (odd/even parity).
                var world = Vector2.Transform(new Vector2((float)drawX, (float)drawY), _transform);
                var snapped = new Vector2(
                    (float)(RenderingUtil.RoundToPixelInt(world.X, DpiScale) / DpiScale),
                    (float)(RenderingUtil.RoundToPixelInt(world.Y, DpiScale) / DpiScale));
                var local = Vector2.Transform(snapped, inv);
                drawX = local.X;
                drawY = local.Y;
            }
        }

        // The raster origin sits one inset up and left of the layout origin.
        drawX -= insetLeftDip;
        drawY -= insetTopDip;
        drawY += originOffsetDip;

        var rasterScale = TextRasterScale.Resolve(_transform, format.Font.Size * DpiScale)
            .LimitedTo(widthPx, heightPx, MAX_TEXT_RASTER_EXTENT_PX);
        if (!rasterScale.IsIdentity)
        {
            // Text rasterized at its final size only stays sharp if its texels land on device pixels.
            var snappedRaster = RenderingUtil.SnapTextOriginToDevice(new Point(drawX, drawY), _transform, DpiScale);
            drawX = snappedRaster.X;
            drawY = snappedRaster.Y;
        }

        int rasterWidthPx = TextRasterScale.ScaledExtent(widthPx, rasterScale.X);
        int rasterHeightPx = TextRasterScale.ScaledExtent(heightPx, rasterScale.Y);
        bool needsLinear = NeedsLinearTextFilter(rasterScale);
        var textHash = string.GetHashCode(text);
        // An HFONT already encodes family, weight, style and size. A DirectWrite face has no such
        // handle, so its identity goes in the name and size fields instead.
        var key = new MewVGTextCacheKey(new TextCacheKey(
            textHash,
            gdiFont?.Handle ?? 0,
            gdiFont is null ? DescribeFace(format.Font) : string.Empty,
            gdiFont is null ? (int)Math.Round(format.Font.Size * DpiScale * 64) : 0,
            color.ToArgb(),
            widthPx,
            heightPx,
            (int)format.HorizontalAlignment,
            (int)format.VerticalAlignment,
            (int)format.Wrapping,
            (int)format.Trimming,
            inkInset.Left,
            inkInset.Top,
            (float)format.LetterSpacing), needsLinear, rasterScale);

        var rasterRequest = new Win32TextRasterizeRequest(
            widthPx, heightPx, color,
            format.HorizontalAlignment, format.VerticalAlignment,
            format.Wrapping, format.Trimming, DpiScale, inkInset, LetterSpacing: format.LetterSpacing, RasterScale: rasterScale);
        if (format.Font is DirectWriteFont directWriteFont
            && TryDrawGlyphRun(directWriteFont, text, key, rasterRequest, drawX, drawY, color, rasterScale))
        {
            return;
        }

        int characterExtraPx = GdiTextAdvances.ToCharacterExtraPx(format.LetterSpacing, DpiScale);

        MewVGTextEntry entry;
        if (_transientText)
        {
            var transientBuffer = _textCache.RentTransientBuffer(rasterWidthPx * rasterHeightPx * 4);
            if (!face.TryRasterize(text, rasterRequest with { Buffer = transientBuffer }, out var bmp))
            {
                bmp = OpenGLTextRasterizer.Rasterize(
                    _frameSession.Hdc, gdiFont!, text, widthPx, heightPx, color,
                    format.HorizontalAlignment, format.VerticalAlignment,
                    format.Wrapping, format.Trimming, transientBuffer, inkInset, characterExtraPx, rasterScale);
            }
            entry = _textCache.UseTransient(bmp.Data.AsSpan(0, bmp.WidthPx * bmp.HeightPx * 4), bmp.WidthPx, bmp.HeightPx, needsLinear);
        }
        else if (!_textCache.TryGet(key, text, out entry))
        {
            if (!face.TryRasterize(text, rasterRequest, out var bmp))
            {
                bmp = OpenGLTextRasterizer.Rasterize(
                    _frameSession.Hdc, gdiFont!, text, widthPx, heightPx, color,
                    format.HorizontalAlignment, format.VerticalAlignment,
                    format.Wrapping, format.Trimming, inkInset: inkInset, characterExtraPx: characterExtraPx, rasterScale: rasterScale);
            }
            entry = _textCache.CreateImage(key, text, ref bmp);
        }

        if (entry.ImageId == 0) return;

        var drawRect = new Rect(drawX, drawY, rasterWidthPx / (DpiScale * rasterScale.X), rasterHeightPx / (DpiScale * rasterScale.Y));
        var srcRect = new Rect(entry.X, entry.Y, entry.WidthPx, entry.HeightPx);
        DrawImagePattern(entry.ImageId, drawRect, alpha: 1f, sourceRect: srcRect, entry.AtlasWidthPx, entry.AtlasHeightPx);
    }

    /// <summary>
    /// Draws a DirectWrite text as quads from the glyph atlas, kept from an earlier frame or laid out now; false when the
    /// text cannot be laid out glyph by glyph and is rasterized whole instead.
    /// </summary>
    private bool TryDrawGlyphRun(DirectWriteFont font, ReadOnlySpan<char> text, MewVGTextCacheKey key,
        in Win32TextRasterizeRequest request, double drawX, double drawY, Color color, TextRasterScale rasterScale)
    {
        // The colour is applied when the quads are drawn, so one layout serves a text in every colour, unless colour
        // glyphs took the text colour in.
        var uncoloredKey = key with { Core = key.Core with { ColorArgb = 0 } };
        if (!_transientText
            && (_textCache.TryGetGlyphRun(uncoloredKey, text, out var cached) || _textCache.TryGetGlyphRun(key, text, out cached)))
        {
            DrawGlyphQuads(cached.Quads, cached.Segments, drawX, drawY, color, rasterScale);
            return true;
        }

        _glyphTarget ??= new MewVGDirectWriteGlyphTarget(_glyphRunBuilder);
        _glyphTarget.Begin(_textCache.GlyphAtlasFor(key.Linear), font.FactoryHandle, (float)DpiScale,
            request.WidthPx, request.HeightPx, rasterScale, color);
        if (!font.TryLayoutGlyphs(text, request, _glyphTarget))
        {
            return false;
        }

        if (_transientText)
        {
            DrawGlyphQuads(_glyphRunBuilder.Quads, _glyphRunBuilder.Segments, drawX, drawY, color, rasterScale);
        }
        else
        {
            var run = _glyphRunBuilder.ToRun();
            _textCache.StoreGlyphRun(_glyphTarget.PlacedColorGlyph ? key : uncoloredKey, text, run);
            DrawGlyphQuads(run.Quads, run.Segments, drawX, drawY, color, rasterScale);
        }

        return true;
    }

    #endregion

    #region Image Rendering

    public override void DrawImage(IImage image, Point location)
    {
        ArgumentNullException.ThrowIfNull(image);
        // Size from the logical image: a pooled surface behind it can be larger than the
        // content, and the backend image reports that whole allocation.
        var dest = new Rect(location.X, location.Y, image.PixelWidth, image.PixelHeight);
        DrawImageCore(ImageResource.ResolveBackendImage(image), dest, new Rect(0, 0, dest.Width, dest.Height));
    }

    protected override void DrawImageCore(IImage image, Rect destRect)
    {
        ArgumentNullException.ThrowIfNull(image);

        if (image is MewVGExternalRasterImage extImage)
        {
            var lease = EnsureExternalAcquired(extImage.Source);
            if (!IsExternalRasterLeaseCompatible(lease))
            {
                return;
            }

            int extImageId = extImage.GetOrCreateImageId(_vg, lease, GetImageFlags());
            if (extImageId == 0) return;
            DrawImagePattern(extImageId, destRect, alpha: 1f, sourceRect: null,
                image.PixelWidth, image.PixelHeight);
            return;
        }

        if (image is not MewVGImage vgImage)
        {
            throw new ArgumentException("Image must be a MewVGImage.", nameof(image));
        }

        int imageId = vgImage.GetOrCreateImageId(_vg, GetImageFlags());
        if (imageId == 0)
        {
            return;
        }

        DrawImagePattern(imageId, destRect, alpha: 1f, AdjustSourceRectForContent(vgImage, null), vgImage.PixelWidth, vgImage.PixelHeight);
    }

    protected override void DrawImageCore(IImage image, Rect destRect, Rect sourceRect)
    {
        ArgumentNullException.ThrowIfNull(image);

        if (image is MewVGExternalRasterImage extImage)
        {
            var lease = EnsureExternalAcquired(extImage.Source);
            if (!IsExternalRasterLeaseCompatible(lease))
            {
                return;
            }

            int extImageId = extImage.GetOrCreateImageId(_vg, lease, GetImageFlags());
            if (extImageId == 0) return;
            DrawImagePattern(extImageId, destRect, alpha: 1f, sourceRect: sourceRect,
                image.PixelWidth, image.PixelHeight);
            return;
        }

        if (image is not MewVGImage vgImage)
        {
            throw new ArgumentException("Image must be a MewVGImage.", nameof(image));
        }

        int imageId = vgImage.GetOrCreateImageId(_vg, GetImageFlags());
        if (imageId == 0)
        {
            return;
        }

        DrawImagePattern(imageId, destRect, alpha: 1f, AdjustSourceRectForContent(vgImage, sourceRect), vgImage.PixelWidth, vgImage.PixelHeight);
    }

    /// <summary>
    /// Maps a content-space source rect to the sampled image space of a pooled FBO surface.
    /// </summary>
    private static Rect? AdjustSourceRectForContent(MewVGImage vgImage, Rect? sourceRect)
    {
        if (vgImage.Source is not OpenGLPixelRenderSurface surface || !surface.IsFboInitialized)
        {
            return sourceRect;
        }

        int contentWidth = surface.ContentWidthPx;
        int contentHeight = surface.ContentHeightPx;
        int offsetY = surface.PixelHeight - contentHeight;
        if (offsetY == 0 && contentWidth == surface.PixelWidth)
        {
            return sourceRect;
        }

        // FlipY sampling anchors the FBO's rendered content at the bottom of the image space,
        // so on a pooled allocation taller than the content the crop must shift down by the
        // unrendered band or it samples cleared texels above the content.
        var src = sourceRect ?? new Rect(0, 0, contentWidth, contentHeight);
        return new Rect(src.X, src.Y + offsetY, src.Width, src.Height);
    }

    private bool IsExternalRasterLeaseCompatible(IExternalRasterLease lease)
    {
        // No-opinion bail-outs: nothing to compare against. The share-group equality check below
        // is the real signal - cross-API pointer collisions (a Metal device pointer matching a
        // WGL HGLRC) don't happen in practice, so a typed-backend discriminator isn't needed.
        if (lease is not IGpuResourceAffinityProvider affinityProvider ||
            affinityProvider.Affinity?.Device is not { } sourceDevice ||
            sourceDevice.IsEmpty)
        {
            return true;
        }

        nint currentContext = OpenGL32.wglGetCurrentContext();
        nint targetShareGroup = _frameSession.OpenGLShareGroup;
        if (currentContext == 0 ||
            sourceDevice.NativeHandle == currentContext ||
            (targetShareGroup != 0 && sourceDevice.NativeHandle == targetShareGroup))
        {
            return true;
        }

        if (_reportedExternalMismatches.Add(sourceDevice))
        {
            _gpuInteropInvalidated?.Invoke(new GpuInteropInvalidatedEventArgs(
                GpuInteropInvalidationReason.ExternalResourceMismatch,
                renderTargetDeviceChanged: true,
                externalResourceMismatch: true));
        }

        return false;
    }

    #endregion

    // A text raster is one texture, so its scaled size stays within what every GL driver can allocate.
    private const int MAX_TEXT_RASTER_EXTENT_PX = 4096;

    private int ClampTextRasterExtent(int extentPx, PixelRect boundsPx, int axis)
    {
        int viewport = axis == 0 ? _viewportWidthPx : _viewportHeightPx;
        if (extentPx <= 0)
        {
            return 1;
        }

        int hardMax = Math.Max(256, viewport * 4);
        if (extentPx <= hardMax)
        {
            return extentPx;
        }

        // boundsPx.Left/Top is in this context's LOCAL space; viewport is in world (FBO) space.
        // When rendering into an offscreen cache the context is translated by -elementOrigin, so the
        // local position must be shifted by the transform to find the true start within the viewport.
        // Without this, an element at a non-zero layout X clamps the raster extent as if the text
        // started that far into a viewport that is only element-sized → text truncated (only works at
        // X=0 where translate==local). The window path has an identity transform, so it is unchanged.
        int translatePx = RenderingUtil.RoundToPixelInt(axis == 0 ? _transform.M31 : _transform.M32, DpiScale);
        int worldStart = (axis == 0 ? boundsPx.Left : boundsPx.Top) + translatePx;
        int remaining = Math.Max(1, viewport - worldStart);
        return Math.Clamp(remaining, 1, hardMax);
    }

    private PixelRect ToPixelRect(Rect rect)
    {
        int left = RenderingUtil.RoundToPixelInt(rect.X, DpiScale);
        int top = RenderingUtil.RoundToPixelInt(rect.Y, DpiScale);
        int width = RenderingUtil.RoundToPixelInt(rect.Width, DpiScale);
        int height = RenderingUtil.RoundToPixelInt(rect.Height, DpiScale);
        return new PixelRect(left, top, Math.Max(0, width), Math.Max(0, height));
    }

    private readonly record struct PixelRect(int Left, int Top, int Width, int Height);

    private interface IWin32FrameSession
    {
        MewVGGL Vg { get; }
        MewVGTextCache TextCache { get; }
        nint Hdc { get; }
        nint OpenGLShareGroup { get; }
        OpenGLPixelRenderSurface? PixelSurfaceTarget { get; }
        void BeginFrame();
        void BindFrameTarget();
        void EndFrame();
        void AbortFrame();
        void DisposeContext(MewVGWin32GraphicsContext context);
    }

    private sealed class WindowBackbufferFrameSession : IWin32FrameSession
    {
        private readonly MewVGWin32WindowResources _resources;
        private readonly IMewVGOffscreenSurfaceProvider _offscreenProvider;
        private nint _hwnd;
        private nint _hdc;

        public WindowBackbufferFrameSession(MewVGWin32WindowResources resources, IMewVGOffscreenSurfaceProvider offscreenProvider, nint hwnd, nint hdc)
        {
            _resources = resources;
            _offscreenProvider = offscreenProvider;
            _hwnd = hwnd;
            _hdc = hdc;
        }

        public MewVGGL Vg => _resources.Vg;
        public MewVGTextCache TextCache => _resources.TextCache;
        public nint Hdc => _hdc;
        public nint OpenGLShareGroup => _resources.OpenGLShareGroup;
        public OpenGLPixelRenderSurface? PixelSurfaceTarget => null;

        public void SetTarget(nint hwnd, nint hdc)
        {
            _hwnd = hwnd;
            _hdc = hdc;
        }

        internal bool IsTopDown => _resources.SwapChain != null;

        public void BeginFrame()
        {
            _resources.MakeCurrent(_hdc);
            _resources.SwapChain?.Acquire();
        }

        public void BindFrameTarget()
        {
            if (_resources.SwapChain is WglSwapChain chain)
            {
                chain.Bind();
                return;
            }

            OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);
        }

        public void EndFrame()
        {
            // Per-NVG drain only - we mustn't touch image-ids that belong to other NVG
            // instances (e.g. worker offscreen NVGs currently mid-frame). Each NVG drains
            // its own pending bucket from its own EndFrame on the thread that owns it.
            _offscreenProvider.ReleasePendingImagesForVg(_resources.Vg);
            TextCache.ReleasePendingDeletes();
            NvgStrokeHelper.ReleasePendingGradientLutDeletes(_resources.Vg);
            if (_resources.SwapChain is WglSwapChain chain)
            {
                chain.Present();
                return;
            }

            _resources.SetSwapInterval(_resources.IsWindowWorker ? 0 : GetSwapInterval());
            _resources.SwapBuffers(_hdc, _hwnd);
        }

        public void AbortFrame()
        {
            _resources.SwapChain?.Release();
            _resources.ReleaseCurrent();
        }

        public void DisposeContext(MewVGWin32GraphicsContext context)
            => _resources.InvalidateCachedContext(context);
    }

    private sealed class WindowPixelSurfaceFrameSession : IWin32FrameSession
    {
        private readonly MewVGWin32WindowResources _resources;
        private readonly IMewVGOffscreenSurfaceProvider _offscreenProvider;
        private readonly nint _hdc;
        private readonly OpenGLPixelRenderSurface _pixelSurface;

        public WindowPixelSurfaceFrameSession(MewVGWin32WindowResources resources, IMewVGOffscreenSurfaceProvider offscreenProvider, nint hwnd, nint hdc, OpenGLPixelRenderSurface pixelSurface)
        {
            _resources = resources;
            _offscreenProvider = offscreenProvider;
            _hdc = hdc;
            _pixelSurface = pixelSurface;
        }

        public MewVGGL Vg => _resources.Vg;
        public MewVGTextCache TextCache => _resources.TextCache;
        public nint Hdc => _hdc;
        public nint OpenGLShareGroup => _resources.OpenGLShareGroup;
        public OpenGLPixelRenderSurface? PixelSurfaceTarget => _pixelSurface;

        public void BeginFrame()
        {
            _resources.MakeCurrent(_hdc);
            _offscreenProvider.EnterSession();
            PreparePixelSurface(_offscreenProvider, _pixelSurface);
        }

        public void BindFrameTarget()
            => OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, _pixelSurface.Fbo);

        public void EndFrame()
        {
            // Eager readback - the layered-window present path consumes pixels via
            // GetPixelSpan() **after** EndFrame returns, by which time ReleaseCurrent()
            // has dropped the GL context. A deferred RequestDeferredReadback flag would
            // then trigger glReadPixels with no current context - silently a no-op on
            // most drivers - leaving the staging DIB zero-filled and the layered window
            // fully transparent. The offscreen frame session can stay deferred (its
            // consumer reads back under the same active context).
            if (_pixelSurface.PresentDestination != 0)
            {
                // Straight into the layered bitmap, whose bottom-up rows match GL's.
                _pixelSurface.ReadbackInto(_pixelSurface.PresentDestination, _resources.SupportsBgra);
            }
            else
            {
                _pixelSurface.ReadbackFromFbo();
            }
            OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);
            _offscreenProvider.ReleasePendingImagesForVg(_resources.Vg);
            bool outermost = _offscreenProvider.ExitSession();
            if (outermost)
            {
                _offscreenProvider.ReleasePendingTargetsUnderCurrentContext();
            }
            TextCache.ReleasePendingDeletes();
            NvgStrokeHelper.ReleasePendingGradientLutDeletes(_resources.Vg);
            _resources.ReleaseCurrent();
        }

        public void AbortFrame()
        {
            _offscreenProvider.ExitSession();
            OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);
            _resources.ReleaseCurrent();
        }

        public void DisposeContext(MewVGWin32GraphicsContext context)
        {
        }
    }

    private sealed class OffscreenPixelSurfaceFrameSession : IWin32FrameSession
    {
        private readonly MewVGGLOffscreenSurface _offscreen;
        private readonly IMewVGOffscreenSurfaceProvider _offscreenProvider;
        private readonly OpenGLPixelRenderSurface _pixelSurface;

        public OffscreenPixelSurfaceFrameSession(
            MewVGGLOffscreenSurface offscreen,
            IMewVGOffscreenSurfaceProvider offscreenProvider,
            OpenGLPixelRenderSurface pixelSurface,
            nint hdc)
        {
            _offscreen = offscreen;
            _offscreenProvider = offscreenProvider;
            _pixelSurface = pixelSurface;
            Hdc = hdc;
        }

        public MewVGGL Vg => _offscreen.Vg;
        public MewVGTextCache TextCache => _offscreen.TextCache;
        public nint Hdc { get; }
        public nint OpenGLShareGroup => _pixelSurface.CreationContext;
        public OpenGLPixelRenderSurface? PixelSurfaceTarget => _pixelSurface;

        public void BeginFrame()
        {
            _offscreenProvider.EnterSession();
            PreparePixelSurface(_offscreenProvider, _pixelSurface);
        }

        public void BindFrameTarget()
            => OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, _pixelSurface.Fbo);

        public void EndFrame()
        {
            // Deferred - Lock/CopyPixels/GetPixelSpan flush lazily. Avoids 100s of sync
            // barriers per frame when many filtered elements each create their own
            // source layer (each EndFrame here was a glReadPixels + flip + RGBA→BGRA pass).
            _pixelSurface.RequestDeferredReadback();
            OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);
            // Drain pending image deletions queued against this offscreen NVG. We're inside
            // its EndFrame on the thread that owns it - only safe time to call DeleteImage
            // on this NVG instance without racing a concurrent BeginFrame...EndFrame on the
            // window thread.
            _offscreenProvider.ReleasePendingImagesForVg(_offscreen.Vg);
            TextCache.ReleasePendingDeletes();
            NvgStrokeHelper.ReleasePendingGradientLutDeletes(_offscreen.Vg);
            bool outermost = _offscreenProvider.ExitSession();
            if (outermost)
            {
                // Headless / standalone offscreen rendering case (no window wrapper). All
                // NVG queues have flushed; safe to drain FBO disposals.
                _offscreenProvider.ReleasePendingTargetsUnderCurrentContext();
            }
        }

        public void AbortFrame()
        {
            _offscreenProvider.ExitSession();
            OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);
        }

        public void DisposeContext(MewVGWin32GraphicsContext context)
            => _offscreenProvider.ReturnSurface(_offscreen);
    }

    private static void PreparePixelSurface(IMewVGOffscreenSurfaceProvider offscreenProvider, OpenGLPixelRenderSurface pixelSurface)
    {
        // Don't drain pending target disposals here. NVG defers its draw commands until the
        // OUTER frame's EndFrame, and the pending queue holds textures (e.g. blur scratch
        // FBOs) that prior filter passes wrapped via CreateImageFromHandle in the deferred
        // batch. Draining at offscreen-session BeginFrame deletes those textures while NVG
        // still has draw commands referencing them → samples garbage at flush time
        // (visible as horizontal stripes / wrong patches in filtered output).
        // The drain now happens after each session's EndFrame (post-NVG-flush).
        pixelSurface.InitializeFbo();
        if (!pixelSurface.IsFboInitialized || pixelSurface.Fbo == 0)
        {
            throw new PlatformNotSupportedException("OpenGL FBOs are required for Win32 pixel-surface rendering.");
        }

        // Record the HGLRC that owns the FBO/RB handles so deferred disposal can
        // route the glDeleteFramebuffers / glDeleteRenderbuffers calls back to this
        // same context (worker FBOs must not be released under the UI window context
        // - different namespaces, silent no-op + leak).
        pixelSurface.RecordCreationContext(OpenGL32.wglGetCurrentContext());

        OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, pixelSurface.Fbo);

        // Explicit colormask BEFORE clear: a flush may have left color writes masked.
        // glClear honors the mask, so a sticky mask leaves alpha undefined on a freshly
        // allocated FBO - rendering as opaque-black filter results downstream when the
        // alpha channel reads as 1 instead of 0.
        GL.ColorMask(true, true, true, true);
        if (!pixelSurface.PreserveContentsOnBeginFrame)
        {
            GL.ClearColor(0f, 0f, 0f, 0f);
            GL.Clear(GL.GL_COLOR_BUFFER_BIT);
        }
    }
}

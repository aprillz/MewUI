using System.Numerics;
using System.Runtime.CompilerServices;

using Aprillz.MewVG;

namespace Aprillz.MewUI.Rendering.MewVG;

#if MEWUI_MEWVG_MACOS
internal sealed partial class MewVGMacOSGraphicsContext : GraphicsContextBase, ITransparentDirtyRectContext, IOpaqueDirtyRectContext, ITargetSnapshotContext, ITransparentShapeEraseContext, Retained.IRectangleBatch
#elif MEWUI_MEWVG_X11
internal sealed partial class MewVGX11GraphicsContext : GraphicsContextBase, ITransparentDirtyRectContext, IOpaqueDirtyRectContext, ISurfaceCopyContext, ITargetSnapshotContext, ITransparentShapeEraseContext, Retained.IRectangleBatch
#elif MEWUI_MEWVG_FRAMEBUFFER
internal sealed partial class MewVGFramebufferGraphicsContext : GraphicsContextBase, ITransparentDirtyRectContext, IOpaqueDirtyRectContext, ISurfaceCopyContext, ITargetSnapshotContext, ITransparentShapeEraseContext, Retained.IRectangleBatch
#else
internal sealed partial class MewVGWin32GraphicsContext : GraphicsContextBase, ITransparentDirtyRectContext, IOpaqueDirtyRectContext, ISurfaceCopyContext, ITargetSnapshotContext, ITransparentShapeEraseContext, Retained.IRectangleBatch
#endif
{
#if MEWUI_MEWVG_MACOS
    private MewVGMetal _vg;
#else
    private MewVGGL _vg;
#endif

    private readonly Stack<(Rect? clipBoundsWorld, float globalAlpha, Matrix3x2 transform, bool textPixelSnap)> _saveStack =
        CollectionPool<Stack<(Rect? clipBoundsWorld, float globalAlpha, Matrix3x2 transform, bool textPixelSnap)>>.Rent();

    // Tracks external raster leases acquired during the current frame. Each source is
    // acquired at most once per frame and the lease is disposed at frame end after the
    // platform-specific flush/swap.
    private readonly List<(IExternalRasterSource source, IExternalRasterLease lease)> _acquiredExternalsThisFrame = new();
    private float _globalAlpha = 1f;
    private bool _textPixelSnap = true;
    // Glyph quads moved to where one text is drawn; reused by every text draw.
    private MewVGImageQuad[] _glyphQuadScratch = [];
    private Matrix3x2 _transform = Matrix3x2.Identity;

    // Maps world DIPs to the target: identity, or a vertical flip for a target whose first row is its top line,
    // such as a scan-out buffer drawn through a framebuffer object, where GL otherwise puts y=0 on the first row.
    private Matrix3x2 _deviceTransform = Matrix3x2.Identity;
    private bool _targetTopDown;
    private Rect? _clipBoundsWorld;
    private double _viewportWidthDip;
    private double _viewportHeightDip;
    private int _viewportWidthPx;
    private int _viewportHeightPx;
    // Frozen PathGeometry → object-space tessellation cache (static: shared across
    // windows, survives per-frame context recreation; ConditionalWeakTable ephemeron
    // semantics auto-collect entries when PathGeometry key is GC'd)
    private static readonly ConditionalWeakTable<PathGeometry, FrozenFillCacheEntry> _fillCache = new();

    // Budget for the tessellation cache. Keys live as long as their PathGeometry, so a document
    // holding thousands of frozen paths (an icon list) would otherwise pin an unbounded amount of
    // tessellation data (measured: 3,445 icons kept ~150 MB live through a forced gen2).
    private const long FILL_CACHE_BUDGET_BYTES = 48L * 1024 * 1024;


    // Guards the byte accounting and eviction sweep; entries themselves stay CWT-managed.
    private static readonly object _fillCacheGate = new();
    private static long _fillCacheBytes;
    private static long _fillCacheStamp;

    private sealed class FrozenFillCacheEntry
    {
        public FrozenFillCache? NonZero;
        public FrozenFillCache? EvenOdd;
        public long AccountedBytes;
        public long LastUse;

        public long CurrentBytes => (NonZero?.EstimatedBytes ?? 0) + (EvenOdd?.EstimatedBytes ?? 0);

        ~FrozenFillCacheEntry()
        {
            var bytes = Interlocked.Exchange(ref AccountedBytes, 0);
            if (bytes == 0)
            {
                return;
            }

            lock (_fillCacheGate)
            {
                _fillCacheBytes -= bytes;
                RenderResourceMetrics.GeometryCacheBytesChanged(-bytes);
            }
        }
    }

    /// <summary>
    /// Re-accounts <paramref name="entry"/> after a (re)build and evicts least-recently-used cache
    /// entries until the total is back under budget. An evicted path re-tessellates on its next
    /// draw, so eviction trades reuse for a bounded live-heap footprint.
    /// </summary>
    private static void AccountFillCacheAndEvict(FrozenFillCacheEntry entry)
    {
        lock (_fillCacheGate)
        {
            _fillCacheBytes += entry.CurrentBytes - entry.AccountedBytes;
            RenderResourceMetrics.GeometryCacheBytesChanged(entry.CurrentBytes - entry.AccountedBytes);
            entry.AccountedBytes = entry.CurrentBytes;
            entry.LastUse = ++_fillCacheStamp;

            if (_fillCacheBytes <= FILL_CACHE_BUDGET_BYTES)
            {
                return;
            }

            // Collect and sort the live entries by last use; oldest evicted first. The sweep is
            // O(n log n) but runs only when the budget trips, which a steady scene never does.
            var candidates = new List<KeyValuePair<PathGeometry, FrozenFillCacheEntry>>();
            foreach (var pair in _fillCache)
            {
                if (!ReferenceEquals(pair.Value, entry))
                {
                    candidates.Add(pair);
                }
            }
            candidates.Sort(static (a, b) => a.Value.LastUse.CompareTo(b.Value.LastUse));

            foreach (var victim in candidates)
            {
                if (_fillCacheBytes <= FILL_CACHE_BUDGET_BYTES)
                {
                    break;
                }
                _fillCacheBytes -= victim.Value.AccountedBytes;
                RenderResourceMetrics.GeometryCacheBytesChanged(-victim.Value.AccountedBytes);
                victim.Value.AccountedBytes = 0;
                _fillCache.Remove(victim.Key);
            }
        }
    }

    private static void TouchFillCache(FrozenFillCacheEntry entry)
        => entry.LastUse = Interlocked.Increment(ref _fillCacheStamp);

    internal static void TrimSharedGeometryCache()
    {
        lock (_fillCacheGate)
        {
            foreach (var pair in _fillCache)
            {
                var entry = pair.Value;
                if (entry.AccountedBytes != 0)
                {
                    _fillCacheBytes -= entry.AccountedBytes;
                    RenderResourceMetrics.GeometryCacheBytesChanged(-entry.AccountedBytes);
                    entry.AccountedBytes = 0;
                }

                entry.NonZero = null;
                entry.EvenOdd = null;
            }

            _fillCache.Clear();
            _fillCacheBytes = 0;
        }
    }

#if MEWUI_MEWVG_WIN32 || MEWUI_MEWVG_X11
    private bool _hasErasedRegion;
#endif

    private double _dpiScale;
    public override double DpiScale => _dpiScale;

    public override ImageScaleQuality ImageScaleQuality { get; set; } = ImageScaleQuality.Default;

    protected override void OnBeginFrame(IRenderTarget target)
    {
        _dpiScale = target.DpiScale <= 0 ? 1.0 : target.DpiScale;
        _viewportWidthPx = Math.Max(1, FramePixelWidth);
        _viewportHeightPx = Math.Max(1, FramePixelHeight);
        _viewportWidthDip = _viewportWidthPx / DpiScale;
        _viewportHeightDip = _viewportHeightPx / DpiScale;

        _globalAlpha = 1f;
        _textPixelSnap = true;
        _transform = Matrix3x2.Identity;
        _deviceTransform = Matrix3x2.Identity;
        _targetTopDown = false;
        _clipBoundsWorld = null;
        _saveStack.Clear();
        _acquiredExternalsThisFrame.Clear();

        _nextPaletteRow = 0;
#if MEWUI_MEWVG_WIN32 || MEWUI_MEWVG_X11
        _hasErasedRegion = false;
#endif
        BeginFramePlatform();
    }

    protected override void OnEndFrame()
    {
        EndFramePlatform();
        _saveStack.Clear();
        if (_acquiredExternalsThisFrame.Count > 0)
        {
            foreach (var (_, lease) in _acquiredExternalsThisFrame)
            {
                lease.Dispose();
            }
            _acquiredExternalsThisFrame.Clear();
        }
    }

    /// <summary>
    /// Acquires <paramref name="source"/> if not already acquired in this frame. The
    /// platform's DrawImage path calls this before issuing the NVG draw that samples the
    /// external texture. Idempotent within a frame: a single lease covers any number of
    /// DrawImage calls referencing the same texture.
    /// </summary>
    private IExternalRasterLease EnsureExternalAcquired(IExternalRasterSource source)
    {
        for (int i = 0; i < _acquiredExternalsThisFrame.Count; i++)
        {
            if (ReferenceEquals(_acquiredExternalsThisFrame[i].source, source))
            {
                return _acquiredExternalsThisFrame[i].lease;
            }
        }
        var lease = source.Acquire();
        _acquiredExternalsThisFrame.Add((source, lease));
        return lease;
    }

    protected override void OnDispose()
    {
        CollectionPool.Return(_saveStack);
        DestroyPlatform();
    }

    /// <summary>
    /// Platform-specific per-frame initialization (MakeCurrent, GL.Viewport, vg.BeginFrame, etc.).
    /// </summary>
    partial void BeginFramePlatform();

    /// <summary>
    /// Platform-specific per-frame cleanup (vg.EndFrame, swap buffers, release context, etc.).
    /// </summary>
    partial void EndFramePlatform();

    /// <summary>
    /// Platform-specific permanent resource cleanup (delete GL context, etc.).
    /// </summary>
    partial void DestroyPlatform();

    #region State Management

    protected override void SaveCore()
    {
        _vg.Save();
        _saveStack.Push((_clipBoundsWorld, _globalAlpha, _transform, _textPixelSnap));
    }

    protected override void RestoreCore()
    {
        _vg.Restore();
        if (_saveStack.Count > 0)
        {
            var state = _saveStack.Pop();
            _clipBoundsWorld = state.clipBoundsWorld;
            _globalAlpha = state.globalAlpha;
            _textPixelSnap = state.textPixelSnap;
            _transform = state.transform;
            _vg.GlobalAlpha(_globalAlpha);
        }
    }

    protected override void SetClipCore(Rect rect)
    {
        var worldClip = TransformRectToWorldAABB(rect);
        _clipBoundsWorld = IntersectClipBounds(_clipBoundsWorld, worldClip);

        var clip = _clipBoundsWorld.Value;
        ApplyDeviceTransform();
        _vg.Scissor((float)clip.X, (float)clip.Y, (float)clip.Width, (float)clip.Height);
        ApplyWorldTransform();
    }

    protected override void SetClipRoundedRectCore(Rect rect, double radiusX, double radiusY)
    {
        if (radiusX <= 0 && radiusY <= 0)
        {
            SetClip(rect);
            return;
        }

        var worldClip = TransformRectToWorldAABB(rect);
        _clipBoundsWorld = IntersectClipBounds(_clipBoundsWorld, worldClip);

        var clip = _clipBoundsWorld.Value;
        ApplyDeviceTransform();
        _vg.Scissor((float)clip.X, (float)clip.Y, (float)clip.Width, (float)clip.Height);
        ApplyWorldTransform();

        float radius = (float)Math.Max(0, Math.Min(radiusX, radiusY));
        _vg.BeginPath();
        _vg.RoundedRect(
            (float)rect.X,
            (float)rect.Y,
            (float)rect.Width,
            (float)rect.Height,
            radius);
        _vg.Clip();
    }

    protected override void SetClipPathCore(PathGeometry path)
    {
        var bounds = path.GetBounds();
        var worldClip = TransformRectToWorldAABB(bounds);
        _clipBoundsWorld = IntersectClipBounds(_clipBoundsWorld, worldClip);

        var clip = _clipBoundsWorld.Value;
        ApplyDeviceTransform();
        _vg.Scissor((float)clip.X, (float)clip.Y, (float)clip.Width, (float)clip.Height);
        ApplyWorldTransform();

        ReplayNvgPathCommands(path, path.FillRule);
        _vg.Clip();
    }


    protected override void TranslateCore(double dx, double dy)
    {
        _transform = Matrix3x2.CreateTranslation((float)dx, (float)dy) * _transform;
        ApplyWorldTransform();
    }

    protected override void RotateCore(double angleRadians)
    {
        _transform = Matrix3x2.CreateRotation((float)angleRadians) * _transform;
        ApplyWorldTransform();
    }

    protected override void ScaleCore(double sx, double sy)
    {
        _transform = Matrix3x2.CreateScale((float)sx, (float)sy) * _transform;
        ApplyWorldTransform();
    }

    /// <summary>Tells MewVG whether the target's first row is its top line; called by the platform frame start.</summary>
    private void SetTargetOrientation(bool topDown)
    {
        _targetTopDown = topDown;
        _deviceTransform = topDown
            ? new Matrix3x2(1f, 0f, 0f, -1f, 0f, (float)_viewportHeightDip)
            : Matrix3x2.Identity;
        ApplyDeviceTransform();
    }

    private void ApplyWorldTransform() => _vg.SetTransformMatrix(_transform * _deviceTransform);

    private void ApplyDeviceTransform() => _vg.SetTransformMatrix(_deviceTransform);

    protected override void SetTransformCore(Matrix3x2 matrix)
    {
        _transform = matrix;
        ApplyWorldTransform();
    }

    protected override Matrix3x2 GetTransformCore() => _transform;

    protected override void ResetTransformCore()
    {
        _transform = Matrix3x2.Identity;
        ApplyWorldTransform();
    }

    public override float GlobalAlpha
    {
        get => _globalAlpha;
        set { _globalAlpha = value; _vg.GlobalAlpha(value); }
    }

    public override bool TextPixelSnap
    {
        get => _textPixelSnap;
        set => _textPixelSnap = value;
    }

    protected override void ResetClipCore()
    {
        _clipBoundsWorld = null;
        _vg.ResetScissor();
    }

    #endregion

    #region Drawing Primitives

    public override void Clear(Color color)
    {
#if !MEWUI_MEWVG_MACOS
        ClearTargetPixels(new Rect(0, 0, _viewportWidthDip, _viewportHeightDip), ToNvgColor(color));
#else
        var fill = ToNvgColor(color);
        if (_clipBoundsWorld == null)
        {
            // A target that keeps its frame still holds the last one here: blending a transparent color over it erases nothing.
            FillReplacing(new Rect(0, 0, _viewportWidthDip, _viewportHeightDip), fill);
            return;
        }

        // The paint is multiplied by the clip, so a fill that replaces pixels would write zero outside it. Taking the
        // clip's share of the old color out and adding the new one's leaves source * clip + destination * (1 - clip).
        FillTargetThroughClip(MewVGCompositeOperation.DestinationOut, new MewVGColor(0, 0, 0, 1));
        if (fill.A > 0)
        {
            FillTargetThroughClip(MewVGCompositeOperation.Lighter, fill);
        }
#endif
    }

#if MEWUI_MEWVG_MACOS
    private void FillTargetThroughClip(MewVGCompositeOperation operation, MewVGColor color)
    {
        _vg.Save();
        ApplyDeviceTransform();
        _vg.GlobalAlpha(1f);
        _vg.ShapeAntiAlias(false);
        _vg.GlobalCompositeOperation(operation);
        _vg.BeginPath();
        _vg.Rect(0, 0, (float)_viewportWidthDip, (float)_viewportHeightDip);
        _vg.FillColor(color);
        _vg.Fill();
        _vg.Restore();
    }
#endif

    bool ITransparentShapeEraseContext.TryEraseShape(Rect box, CornerRadius corners)
    {
        if (box.Width <= 0 || box.Height <= 0)
        {
            return false;
        }

        // Destination-out takes the shape's coverage, clip included, out of what is there, edges antialiased.
        _vg.Save();
        _vg.GlobalAlpha(1f);
        _vg.ShapeAntiAlias(true);
        _vg.GlobalCompositeOperation(MewVGCompositeOperation.DestinationOut);
        _vg.BeginPath();
        _vg.RoundedRectVarying(
            (float)box.X,
            (float)box.Y,
            (float)box.Width,
            (float)box.Height,
            (float)corners.TopLeft,
            (float)corners.TopRight,
            (float)corners.BottomRight,
            (float)corners.BottomLeft);
        _vg.FillColor(new MewVGColor(0, 0, 0, 1));
        _vg.Fill();
        _vg.Restore();
        return true;
    }

    void ITransparentDirtyRectContext.ClearRectangleToTransparent(Rect rect)
        => ClearRectangleCore(rect, new MewVGColor(0, 0, 0, 0));

    void IOpaqueDirtyRectContext.ClearRectangle(Rect rect, Color color)
        => ClearRectangleCore(rect, ToNvgColor(color));

    private void ClearRectangleCore(Rect rect, MewVGColor color)
    {
#if MEWUI_MEWVG_WIN32 || MEWUI_MEWVG_X11
        // A scissored glClear drains the batch. Keep later erases in order with the
        // preceding regions' draws. The first erase still uses the size policy below.
        if (_hasErasedRegion)
        {
            FillReplacing(rect, color);
            return;
        }

        _hasErasedRegion = true;
#endif
#if !MEWUI_MEWVG_MACOS
        ClearTargetPixels(rect, color);
#else
        FillReplacing(rect, color);
#endif
    }

    /// <summary>Queues a fill that replaces the pixels of <paramref name="rect"/> with <paramref name="color"/> instead of blending over them.</summary>
    private void FillReplacing(Rect rect, MewVGColor color)
    {
        _vg.Save();
        ApplyDeviceTransform();
        _vg.ResetScissor();
        _vg.ShapeAntiAlias(false);
        // Copy replaces the destination channels instead of blending over them, which is what makes
        // this an erase; source-over would leave the old alpha behind.
        _vg.GlobalCompositeOperation(MewVGCompositeOperation.Copy);
        _vg.BeginPath();
        _vg.Rect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
        _vg.FillColor(color);
        _vg.Fill();
        _vg.Restore();
    }

#if !MEWUI_MEWVG_MACOS
    // Up to this area a queued fill wins even when there are no earlier regions to flush.
    private const long QUEUED_ERASE_PIXEL_LIMIT = 128 * 128;

    /// <summary>Overwrites the pixels of <paramref name="rect"/> (target coordinates) with <paramref name="color"/>.</summary>
    private void ClearTargetPixels(Rect rect, MewVGColor color)
    {
        // A GL clear instead of a queued fill: the fill runs the full paint shader on every pixel, which on a
        // tile-based GPU costs several times a plain clear.
        if (!TryGetTargetPixels(rect, out int left, out int top, out int right, out int bottom))
        {
            return;
        }

        if (CoversTarget(left, top, right, bottom))
        {
            DiscardPendingFrameClear();
        }
        else if ((long)(right - left) * (bottom - top) <= QUEUED_ERASE_PIXEL_LIMIT)
        {
            // A clear has to send everything queued so far to the GPU first. For a small area that costs
            // more than shading its pixels, and a frame that repaints many small areas would pay it for each.
            FillReplacing(rect, color);
            return;
        }

        FlushQueuedDraws();
        Native.GL.Enable(Native.GL.GL_SCISSOR_TEST);
        Native.GL.Scissor(left, _targetTopDown ? top : _viewportHeightPx - bottom, right - left, bottom - top);
        Native.GL.ColorMask(true, true, true, true);
        // The target holds premultiplied colour, as the fill it replaces would have written.
        Native.GL.ClearColor(color.R * color.A, color.G * color.A, color.B * color.A, color.A);
        Native.GL.Clear(Native.GL.GL_COLOR_BUFFER_BIT);
        Native.GL.Disable(Native.GL.GL_SCISSOR_TEST);
    }

    bool ISurfaceCopyContext.TryCopySurface(IRenderSurface source, Rect area)
    {
        if (RenderSurfaceResource.ResolveBackendSurface(source) is not OpenGL.OpenGLPixelRenderSurface surface ||
            !surface.IsFboInitialized ||
            !Native.OpenGLExt.IsBlitFramebufferSupported)
        {
            return false;
        }

        bool copied = false;
        BeforeSurfaceCopy(source, area, ref copied);
        if (copied)
        {
            return true;
        }

        // A multisampled target rejects the blit: a browser canvas whose context the page made first
        // keeps the page's antialias setting.
        BindFrameTarget();
        if (Native.GL.GetInteger(Native.GL.GL_SAMPLES) > 0)
        {
            return false;
        }

        if (!TryGetTargetPixels(area, out int left, out int top, out int right, out int bottom))
        {
            return true;
        }

        int sourceHeight = surface.ContentHeightPx;
        if (right > surface.ContentWidthPx || bottom > sourceHeight)
        {
            return false;
        }

        if (CoversTarget(left, top, right, bottom))
        {
            DiscardPendingFrameClear();
        }

        FlushQueuedDraws();
        uint target = (uint)Native.GL.GetInteger(Native.OpenGLExt.GL_FRAMEBUFFER_BINDING);

        // Framebuffer objects belong to the context that made them, so a surface made under another
        // context is read through a framebuffer made here around its (shared) texture.
        uint readFramebuffer = surface.Fbo;
        uint temporaryFramebuffer = 0;
        if (surface.CreationContext == 0 || surface.CreationContext != GetCurrentGLContext())
        {
            unsafe
            {
                Native.OpenGLExt.GenFramebuffers(1, &temporaryFramebuffer);
            }

            Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_READ_FRAMEBUFFER, temporaryFramebuffer);
            Native.OpenGLExt.FramebufferTexture2D(Native.OpenGLExt.GL_READ_FRAMEBUFFER, Native.OpenGLExt.GL_COLOR_ATTACHMENT0,
                Native.GL.GL_TEXTURE_2D, surface.Texture, 0);
            readFramebuffer = temporaryFramebuffer;
        }

        Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_READ_FRAMEBUFFER, readFramebuffer);
        Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_DRAW_FRAMEBUFFER, target);
        Native.GL.Disable(Native.GL.GL_SCISSOR_TEST);
        // The source is drawn bottom-up, so its rows are measured from the bottom of its content; a top-down
        // target takes them in the opposite order, which the swapped destination rows ask the blit for.
        Native.OpenGLExt.BlitFramebuffer(
            left, sourceHeight - bottom, right, sourceHeight - top,
            left, _targetTopDown ? bottom : _viewportHeightPx - bottom, right, _targetTopDown ? top : _viewportHeightPx - top,
            Native.GL.GL_COLOR_BUFFER_BIT, Native.OpenGLExt.GL_NEAREST);
        Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_FRAMEBUFFER, target);

        if (temporaryFramebuffer != 0)
        {
            unsafe
            {
                Native.OpenGLExt.DeleteFramebuffers(1, &temporaryFramebuffer);
            }
        }

        return true;
    }

#if !MEWUI_MEWVG_MACOS
    bool ITargetSnapshotContext.TryGetSnapshotTarget(out int pixelWidth, out int pixelHeight, out bool hasAlpha)
    {
        pixelWidth = _viewportWidthPx;
        pixelHeight = _viewportHeightPx;
        var pixelSurface = FramePixelSurface;
        hasAlpha = pixelSurface == null || pixelSurface.HasAlpha;
        return CanReadTarget();
    }

    bool ITargetSnapshotContext.TryCopyTargetPixels(int left, int top, int width, int height, IRenderSurface destination, int destinationLeft, int destinationTop)
    {
        if (!CanReadTarget() ||
            RenderSurfaceResource.ResolveBackendSurface(destination) is not OpenGL.OpenGLPixelRenderSurface destinationSurface ||
            width <= 0 || height <= 0 || left < 0 || top < 0 || destinationLeft < 0 || destinationTop < 0 ||
            left + width > _viewportWidthPx || top + height > _viewportHeightPx ||
            destinationLeft + width > destinationSurface.PixelWidth || destinationTop + height > destinationSurface.PixelHeight)
        {
            return false;
        }

        destinationSurface.InitializeFbo();
        if (!destinationSurface.IsFboInitialized)
        {
            return false;
        }

        // A multisampled target only blits to the same rectangle, which a copy to another place is not.
        BindFrameTarget();
        if (Native.GL.GetInteger(Native.GL.GL_SAMPLES) > 0)
        {
            return false;
        }

        FlushQueuedDraws(keepClips: true);
        uint target = (uint)Native.GL.GetInteger(Native.OpenGLExt.GL_FRAMEBUFFER_BINDING);

        // Framebuffer objects belong to the context that made them, so a surface made under another
        // context is written through a framebuffer made here around its (shared) texture.
        uint drawFramebuffer = destinationSurface.Fbo;
        uint temporaryFramebuffer = 0;
        if (destinationSurface.CreationContext == 0 || destinationSurface.CreationContext != GetCurrentGLContext())
        {
            unsafe
            {
                Native.OpenGLExt.GenFramebuffers(1, &temporaryFramebuffer);
            }

            Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_DRAW_FRAMEBUFFER, temporaryFramebuffer);
            Native.OpenGLExt.FramebufferTexture2D(Native.OpenGLExt.GL_DRAW_FRAMEBUFFER, Native.OpenGLExt.GL_COLOR_ATTACHMENT0,
                Native.GL.GL_TEXTURE_2D, destinationSurface.Texture, 0);
            drawFramebuffer = temporaryFramebuffer;
        }

        // The destination is read as a whole surface from here on, not as the part written now.
        destinationSurface.SetContentSize(destinationSurface.PixelWidth, destinationSurface.PixelHeight);
        Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_READ_FRAMEBUFFER, target);
        Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_DRAW_FRAMEBUFFER, drawFramebuffer);
        Native.GL.Disable(Native.GL.GL_SCISSOR_TEST);
        Native.GL.ColorMask(true, true, true, true);

        // A surface keeps its rows bottom-up; a top-down target is read in the opposite order.
        int destinationBottom = destinationSurface.PixelHeight - (destinationTop + height);
        int sourceFirstRow = _targetTopDown ? top + height : _viewportHeightPx - (top + height);
        int sourceLastRow = _targetTopDown ? top : _viewportHeightPx - top;
        Native.OpenGLExt.BlitFramebuffer(
            left, sourceFirstRow, left + width, sourceLastRow,
            destinationLeft, destinationBottom, destinationLeft + width, destinationBottom + height,
            Native.GL.GL_COLOR_BUFFER_BIT, Native.OpenGLExt.GL_NEAREST);
        Native.OpenGLExt.BindFramebuffer(Native.OpenGLExt.GL_FRAMEBUFFER, target);

        if (temporaryFramebuffer != 0)
        {
            unsafe
            {
                Native.OpenGLExt.DeleteFramebuffers(1, &temporaryFramebuffer);
            }
        }

        destinationSurface.RequestDeferredReadback();
        return true;
    }

    private bool CanReadTarget() => Native.OpenGLExt.IsBlitFramebufferSupported;
#endif

    /// <summary>
    /// Sends the draws queued so far to the frame target, so direct target writes land after them.
    /// <paramref name="keepClips"/> keeps the path clips in effect for the drawing that follows.
    /// </summary>
    private void FlushQueuedDraws(bool keepClips = false)
    {
        BindFrameTarget();
        Native.GL.Viewport(0, 0, _viewportWidthPx, _viewportHeightPx);
        ApplyPendingFrameClear();
        FlushGlyphUploads();
        if (keepClips)
        {
            _vg.Flush();
        }
        else
        {
            _vg.EndFrame();
        }
    }

    /// <summary>
    /// Converts a rectangle in target coordinates to the pixels a non-antialiased fill of it covers
    /// (those whose centres lie inside), clipped to the viewport. False when none are.
    /// </summary>
    private bool TryGetTargetPixels(Rect rect, out int left, out int top, out int right, out int bottom)
    {
        double scale = DpiScale;
        left = Math.Max(0, (int)Math.Ceiling(rect.X * scale - 0.5));
        top = Math.Max(0, (int)Math.Ceiling(rect.Y * scale - 0.5));
        right = Math.Min(_viewportWidthPx, (int)Math.Ceiling(rect.Right * scale - 0.5));
        bottom = Math.Min(_viewportHeightPx, (int)Math.Ceiling(rect.Bottom * scale - 0.5));
        return right > left && bottom > top;
    }


    private bool CoversTarget(int left, int top, int right, int bottom)
        => left == 0 && top == 0 && right == _viewportWidthPx && bottom == _viewportHeightPx;

    /// <summary>Performs the clear a platform defers from the start of a frame to its first write, if one is pending.</summary>
    partial void ApplyPendingFrameClear();

    /// <summary>Uploads glyphs added to the glyph atlas since the last flush; runs before every flush of draws.</summary>
    partial void FlushGlyphUploads();

    /// <summary>
    /// Runs before a surface is copied onto the target, so a platform can first restore what its target lacks or copy
    /// the area itself; setting <paramref name="copied"/> skips the copy here.
    /// </summary>
    partial void BeforeSurfaceCopy(IRenderSurface source, Rect area, ref bool copied);

    /// <summary>Drops a deferred frame clear because the first write replaces the whole target anyway.</summary>
    partial void DiscardPendingFrameClear();

#endif

    protected override void DrawLineCore(Point start, Point end, Color color, double thickness = 1)
    {
        _vg.BeginPath();
        _vg.MoveTo((float)start.X, (float)start.Y);
        _vg.LineTo((float)end.X, (float)end.Y);
        _vg.StrokeColor(ToNvgColor(color));
        NvgStrokeWidth((float)thickness);
        _vg.Stroke();
    }

    protected override void DrawRectangleCore(Rect rect, Color color, double thickness, bool strokeInset)
    {
        if (strokeInset)
            rect = rect.Deflate(new Thickness(QuantizeHalfStroke(thickness, DpiScale)));
        bool crisp = BeginCrispRectangle();
        _vg.BeginPath();
        _vg.Rect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
        _vg.StrokeColor(ToNvgColor(color));
        NvgStrokeWidth((float)thickness);
        _vg.Stroke();
        EndCrispRectangle(crisp);
    }

    private sealed class RectanglePalette
    {
        internal const int WIDTH = 256;
        internal const int HEIGHT = 64;
        internal int Image;
        internal readonly byte[] Pixels = new byte[WIDTH * HEIGHT * 4];
        internal MewVGImageQuad[] Quads = [];
    }

    private static readonly ConditionalWeakTable<MewVGContext, RectanglePalette> _rectanglePalettes = new();
    private int _nextPaletteRow;

    bool Retained.IRectangleBatch.TryFillRectangles(ReadOnlySpan<Retained.RenderCommand> commands, ReadOnlySpan<Color> colors)
    {
        const int WIDTH = RectanglePalette.WIDTH;
        const int HEIGHT = RectanglePalette.HEIGHT;
        if (commands.Length < 64 || commands.Length > WIDTH * (HEIGHT - _nextPaletteRow) || HasOpacityLayer || GlobalAlpha != 1f)
        {
            return false;
        }

        var transform = _vg.GetTransformMatrix();
        if (transform.M12 != 0 || transform.M21 != 0 || transform.M11 != 1 || Math.Abs(transform.M22) != 1)
        {
            return false;
        }

        var palette = _rectanglePalettes.GetValue(_vg, static _ => new RectanglePalette());
        int rows = (commands.Length + WIDTH - 1) / WIDTH;
        var pixels = palette.Pixels.AsSpan(0, rows * WIDTH * 4);
        for (int index = 0; index < commands.Length; index++)
        {
            ref readonly var command = ref commands[index];
            var rect = command.Bounds;
            if (!(rect.Width >= 1 && rect.Height >= 1 && double.IsFinite(rect.Right) && double.IsFinite(rect.Bottom)))
            {
                return false;
            }

            var color = colors.IsEmpty ? command.Color : colors[index];
            int offset = index * 4;
            pixels[offset] = color.R;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.B;
            pixels[offset + 3] = 255;
        }

        if (palette.Image == 0)
        {
            palette.Image = _vg.CreateOwnedImageRGBA(WIDTH, HEIGHT,
                MewVGImageFlags.Nearest | MewVGImageFlags.Premultiplied, palette.Pixels);
            if (palette.Image == 0)
            {
                return false;
            }
        }
        else if (!_vg.UpdateImageRegion(palette.Image, 0, _nextPaletteRow, WIDTH, rows, pixels))
        {
            return false;
        }

        if (palette.Quads.Length < commands.Length)
        {
            palette.Quads = new MewVGImageQuad[rows * WIDTH];
        }

        int count = 0;
        for (int index = 0; index < commands.Length; index++)
        {
            var rect = commands[index].Bounds;
            if (CullFillRectangle(rect))
            {
                continue;
            }

            // All four vertices sample the same texel, preserving the command order even for overlapping fills.
            palette.Quads[count++] = new MewVGImageQuad((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height,
                index % WIDTH + 0.5f, _nextPaletteRow + index / WIDTH + 0.5f, 0, 0);
        }

        // Draws remain queued until flush, so later runs in this frame must use fresh rows.
        _nextPaletteRow += rows;
        _vg.ShapeAntiAlias(false);
        try
        {
            _vg.FillImageQuads(palette.Image, palette.Quads.AsSpan(0, count), MewVGColor.RGBA(255, 255, 255, 255));
        }
        finally
        {
            _vg.ShapeAntiAlias(true);
        }

        return true;
    }

    protected override void FillRectangleCore(Rect rect, Color color)
    {
        bool crisp = BeginCrispRectangle();
        _vg.BeginPath();
        _vg.Rect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
        _vg.FillColor(ToNvgColor(color));
        _vg.Fill();
        EndCrispRectangle(crisp);
    }

    /// <summary>
    /// Turns shape antialiasing off when the transform keeps a rectangle's edges along the pixel grid, and
    /// returns whether it did; <see cref="EndCrispRectangle"/> takes that value once the rectangle is drawn.
    /// </summary>
    private bool BeginCrispRectangle()
    {
        // Edges along the grid draw crisply without antialiasing; a turned rectangle's are slanted and would come out jagged.
        var transform = _vg.GetTransformMatrix();
        bool gridAligned = (transform.M12 == 0 && transform.M21 == 0) || (transform.M11 == 0 && transform.M22 == 0);
        if (gridAligned)
        {
            _vg.ShapeAntiAlias(false);
        }

        return gridAligned;
    }

    private void EndCrispRectangle(bool crisp)
    {
        if (crisp)
        {
            _vg.ShapeAntiAlias(true);
        }
    }

    protected override void DrawRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color, double thickness = 1)
    {
        float radius = (float)Math.Max(0, Math.Min(radiusX, radiusY));
        _vg.BeginPath();
        _vg.RoundedRect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, radius);
        _vg.StrokeColor(ToNvgColor(color));
        NvgStrokeWidth((float)thickness);
        _vg.Stroke();
    }

    protected override void FillRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color)
    {
        float radius = (float)Math.Max(0, Math.Min(radiusX, radiusY));
        _vg.BeginPath();
        _vg.RoundedRect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, radius);
        _vg.FillColor(ToNvgColor(color));
        _vg.Fill();
    }

    protected override void DrawEllipseCore(Rect bounds, Color color, double thickness = 1)
    {
        float cx = (float)(bounds.X + bounds.Width * 0.5);
        float cy = (float)(bounds.Y + bounds.Height * 0.5);
        float rx = (float)(bounds.Width * 0.5);
        float ry = (float)(bounds.Height * 0.5);

        _vg.BeginPath();
        _vg.Ellipse(cx, cy, rx, ry);
        _vg.StrokeColor(ToNvgColor(color));
        NvgStrokeWidth((float)thickness);
        _vg.Stroke();
    }

    protected override void FillEllipseCore(Rect bounds, Color color)
    {
        float cx = (float)(bounds.X + bounds.Width * 0.5);
        float cy = (float)(bounds.Y + bounds.Height * 0.5);
        float rx = (float)(bounds.Width * 0.5);
        float ry = (float)(bounds.Height * 0.5);

        _vg.BeginPath();
        _vg.Ellipse(cx, cy, rx, ry);
        _vg.FillColor(ToNvgColor(color));
        _vg.Fill();
    }

    public override void DrawPath(PathGeometry path, Color color, double thickness = 1)
    {
        RecordDrawPath();
        if (path == null || color.A == 0 || thickness <= 0)
        {
            return;
        }

        ReplayNvgPathCommands(path);
        _vg.StrokeColor(ToNvgColor(color));
        // Path strokes keep their exact width: vector artwork (SVG) relies on
        // fractional and sub-pixel stroke weights, which the core renders via
        // coverage-emulating alpha. Pixel snapping stays on the UI primitives
        // (lines, rectangles, ellipses) only.
        _vg.StrokeWidth((float)thickness);
        _vg.Stroke();
    }

    public override void FillPath(PathGeometry path, Color color)
        => FillPath(path, color, path?.FillRule ?? FillRule.NonZero);

    public override void FillPath(PathGeometry path, Color color, FillRule fillRule)
    {
        RecordFillPath();
        if (path == null || color.A == 0)
        {
            return;
        }

        if (TryGetFrozenFill(path, fillRule, out var cached, out var vgFillRule))
        {
            // Every frame: render from cache with current transform
            _vg.FillColor(ToNvgColor(color));
            _vg.FillFromCache(cached, vgFillRule);
            return;
        }

        ReplayNvgPathCommands(path, fillRule);
        _vg.FillColor(ToNvgColor(color));
        _vg.Fill();
    }

    /// <summary>Tessellation of frozen geometry, built once in object space and reused across
    /// draws. False when the geometry is not frozen and the caller has to replay it per draw.</summary>
    private bool TryGetFrozenFill(PathGeometry path, FillRule fillRule,
        out FrozenFillCache cached, out MewVGFillRule vgFillRule)
    {
        vgFillRule = fillRule == FillRule.EvenOdd ? MewVGFillRule.EvenOdd : MewVGFillRule.NonZero;
        cached = null!;
        if (!path.IsFrozen)
        {
            return false;
        }

        var entry = _fillCache.GetOrCreateValue(path);
        var existing = fillRule == FillRule.EvenOdd ? entry.EvenOdd : entry.NonZero;

        // Scale-aware staleness: the cached flattening is calibrated for the
        // scale it was built at, so drawing the same frozen geometry larger
        // (an icon size slider, zoom) must rebuild it or curves turn faceted.
        var xform = _vg.GetTransformMatrix();
        var scaleX = MathF.Sqrt(xform.M11 * xform.M11 + xform.M12 * xform.M12);
        var scaleY = MathF.Sqrt(xform.M21 * xform.M21 + xform.M22 * xform.M22);
        var currentScale = MathF.Max(scaleX, scaleY);

        if (existing == null || existing.IsStale(_vg.TessTol, vgFillRule, currentScale))
        {
            // First use or DPI changed: build object-space cache (identity transform)
            ReplayNvgPathCommands(path, fillRule, identityTransform: true);
            existing = _vg.BuildFillCache(vgFillRule);

            // Store back into entry
            if (fillRule == FillRule.EvenOdd)
                entry.EvenOdd = existing;
            else
                entry.NonZero = existing;

            _fillCache.AddOrUpdate(path, entry);
            AccountFillCacheAndEvict(entry);
        }
        else
        {
            TouchFillCache(entry);
        }

        cached = existing;
        return true;
    }

    public override void DrawLine(Point start, Point end, Pen pen)
    {
        if (pen.Thickness <= 0 || !TryApplyImageStrokePaint(pen)) return;
        var bounds = new Rect(
            Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
            Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));

        if (pen.StrokeStyle.IsDashed)
        {
            NvgStrokeHelper.DrawDashedLine(_vg, (float)start.X, (float)start.Y, (float)end.X, (float)end.Y, pen, bounds);
            return;
        }

        _vg.BeginPath();
        _vg.MoveTo((float)start.X, (float)start.Y);
        _vg.LineTo((float)end.X, (float)end.Y);
        NvgStrokeHelper.ApplyPenStyle(_vg, pen);
        NvgStrokeWidth((float)pen.Thickness);
        NvgStrokeHelper.ApplyStrokeBrush(_vg, pen, bounds);
        _vg.Stroke();
    }

    public override void DrawRectangle(Rect rect, Pen pen)
    {
        if (pen.Thickness <= 0 || !TryApplyImageStrokePaint(pen)) return;

        if (pen.StrokeStyle.IsDashed)
        {
            NvgStrokeHelper.DrawDashedRect(_vg, (float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, pen, rect);
            return;
        }

        bool crisp = BeginCrispRectangle();
        _vg.BeginPath();
        _vg.Rect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
        NvgStrokeHelper.ApplyPenStyle(_vg, pen);
        NvgStrokeWidth((float)pen.Thickness);
        NvgStrokeHelper.ApplyStrokeBrush(_vg, pen, rect);
        _vg.Stroke();
        EndCrispRectangle(crisp);
    }

    public override void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Pen pen)
    {
        if (pen.Thickness <= 0 || !TryApplyImageStrokePaint(pen)) return;
        float radius = (float)Math.Max(0, Math.Min(radiusX, radiusY));

        if (pen.StrokeStyle.IsDashed)
        {
            NvgStrokeHelper.DrawDashedRoundedRect(_vg, (float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, radius, pen, rect);
            return;
        }

        _vg.BeginPath();
        _vg.RoundedRect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, radius);
        NvgStrokeHelper.ApplyPenStyle(_vg, pen);
        NvgStrokeWidth((float)pen.Thickness);
        NvgStrokeHelper.ApplyStrokeBrush(_vg, pen, rect);
        _vg.Stroke();
    }

    public override void DrawEllipse(Rect bounds, Pen pen)
    {
        if (pen.Thickness <= 0 || !TryApplyImageStrokePaint(pen)) return;
        float cx = (float)(bounds.X + bounds.Width * 0.5);
        float cy = (float)(bounds.Y + bounds.Height * 0.5);
        float rx = (float)(bounds.Width * 0.5);
        float ry = (float)(bounds.Height * 0.5);

        if (pen.StrokeStyle.IsDashed)
        {
            NvgStrokeHelper.DrawDashedEllipse(_vg, cx, cy, rx, ry, pen, bounds);
            return;
        }

        _vg.BeginPath();
        _vg.Ellipse(cx, cy, rx, ry);
        NvgStrokeHelper.ApplyPenStyle(_vg, pen);
        NvgStrokeWidth((float)pen.Thickness);
        NvgStrokeHelper.ApplyStrokeBrush(_vg, pen, bounds);
        _vg.Stroke();
    }

    public override void DrawPath(PathGeometry path, Pen pen)
    {
        RecordDrawPath();
        if (path == null || pen.Thickness <= 0 || !TryApplyImageStrokePaint(pen)) return;

        if (pen.StrokeStyle.IsDashed)
        {
            NvgStrokeHelper.DrawDashedStroke(_vg, path, pen, NvgStrokeHelper.ComputePathBounds(path));
            return;
        }

        ReplayNvgPathCommands(path);
        NvgStrokeHelper.ApplyPenStyle(_vg, pen);
        _vg.StrokeWidth((float)pen.Thickness);
        NvgStrokeHelper.ApplyStrokeBrush(_vg, pen, NvgStrokeHelper.ComputePathBounds(path));
        _vg.Stroke();
    }

    public override void FillRectangle(Rect rect, Brush brush)
    {
        if (brush is SolidColorBrush solid) { FillRectangle(rect, solid.Color); return; }
        if (brush is ImageBrush imageBrush)
        {
            bool crispImage = BeginCrispRectangle();
            _vg.BeginPath();
            _vg.Rect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
            if (ApplyImageBrushPaint(imageBrush)) _vg.Fill();
            EndCrispRectangle(crispImage);
            return;
        }
        if (brush is not GradientBrush gradient) return;

        bool crisp = BeginCrispRectangle();
        _vg.BeginPath();
        _vg.Rect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
        NvgStrokeHelper.ApplyGradientPaint(_vg, gradient, rect);
        _vg.Fill();
        EndCrispRectangle(crisp);
    }

    public override void FillRoundedRectangle(Rect rect, double radiusX, double radiusY, Brush brush)
    {
        if (brush is SolidColorBrush solid) { FillRoundedRectangle(rect, radiusX, radiusY, solid.Color); return; }
        if (brush is ImageBrush imageBrush)
        {
            float radius = (float)Math.Max(0, Math.Min(radiusX, radiusY));
            _vg.BeginPath();
            _vg.RoundedRect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, radius);
            if (ApplyImageBrushPaint(imageBrush)) _vg.Fill();
            return;
        }
        if (brush is not GradientBrush gradient) return;

        float r = (float)Math.Max(0, Math.Min(radiusX, radiusY));
        _vg.BeginPath();
        _vg.RoundedRect((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, r);
        NvgStrokeHelper.ApplyGradientPaint(_vg, gradient, rect);
        _vg.Fill();
    }

    public override void FillEllipse(Rect bounds, Brush brush)
    {
        if (brush is SolidColorBrush solid) { FillEllipse(bounds, solid.Color); return; }
        if (brush is ImageBrush imageBrush)
        {
            float cx = (float)(bounds.X + bounds.Width * 0.5);
            float cy = (float)(bounds.Y + bounds.Height * 0.5);
            _vg.BeginPath();
            _vg.Ellipse(cx, cy, (float)(bounds.Width * 0.5), (float)(bounds.Height * 0.5));
            if (ApplyImageBrushPaint(imageBrush)) _vg.Fill();
            return;
        }
        if (brush is not GradientBrush gradient) return;

        float ecx = (float)(bounds.X + bounds.Width * 0.5);
        float ecy = (float)(bounds.Y + bounds.Height * 0.5);
        _vg.BeginPath();
        _vg.Ellipse(ecx, ecy, (float)(bounds.Width * 0.5), (float)(bounds.Height * 0.5));
        NvgStrokeHelper.ApplyGradientPaint(_vg, gradient, bounds);
        _vg.Fill();
    }

    public override void FillPath(PathGeometry path, Brush brush)
        => FillPath(path, brush, path?.FillRule ?? FillRule.NonZero);

    public override void FillPath(PathGeometry path, Brush brush, FillRule fillRule)
    {
        if (brush is not SolidColorBrush)
        {
            RecordFillPath();
        }
        if (path == null) return;
        if (brush is SolidColorBrush solid) { FillPath(path, solid.Color, fillRule); return; }
        // Frozen geometry takes the same tessellation cache as a solid fill: the cache holds
        // geometry only, and FillFromCache draws it with whatever paint the state carries.
        bool frozen = TryGetFrozenFill(path, fillRule, out var cached, out var vgFillRule);

        if (brush is ImageBrush imageBrush)
        {
            if (!frozen)
            {
                ReplayNvgPathCommands(path, fillRule);
            }
            if (!ApplyImageBrushPaint(imageBrush))
            {
                return;
            }
            if (frozen)
            {
                _vg.FillFromCache(cached, vgFillRule);
            }
            else
            {
                _vg.Fill();
            }
            return;
        }
        if (brush is not GradientBrush gradient) return;

        if (!frozen)
        {
            ReplayNvgPathCommands(path, fillRule);
        }
        NvgStrokeHelper.ApplyGradientPaint(_vg, gradient, NvgStrokeHelper.ComputePathBounds(path));
        if (frozen)
        {
            _vg.FillFromCache(cached, vgFillRule);
        }
        else
        {
            _vg.Fill();
        }
    }

    /// <summary>
    /// Applies an <see cref="ImageBrush"/> as the current NanoVG fill paint. Returns false
    /// when the brush cannot be rendered by this backend (e.g. image is not a <see cref="MewVGImage"/>).
    /// The tile is realized via <see cref="MewVGContext.ImagePattern"/>, which takes a pre-flag'd
    /// NVG texture (RepeatX/RepeatY set at texture creation) and a paint transform that
    /// positions one tile and sets its size; NanoVG then wraps UVs via GL_REPEAT.
    /// </summary>
    private bool ApplyImageBrushPaint(ImageBrush imageBrush)
    {
        if (!TryCreateImageBrushPaint(imageBrush, out var paint))
        {
            return false;
        }

        _vg.FillPaint(paint);
        return true;
    }

    /// <summary>
    /// Sets the stroke paint of a pen whose brush is an <see cref="ImageBrush"/>, which the stroke helper
    /// leaves as it is; false when this backend cannot draw that image, so the stroke is skipped.
    /// </summary>
    private bool TryApplyImageStrokePaint(Pen pen)
    {
        if (pen.Brush is not ImageBrush imageBrush)
        {
            return true;
        }

        if (!TryCreateImageBrushPaint(imageBrush, out var paint))
        {
            return false;
        }

        _vg.StrokePaint(paint);
        return true;
    }

    /// <summary>The NanoVG paint that tiles an <see cref="ImageBrush"/>; false when the image is not a <see cref="MewVGImage"/>.</summary>
    private bool TryCreateImageBrushPaint(ImageBrush imageBrush, out MewVGPaint paint)
    {
        paint = default;
        if (ImageResource.ResolveBackendImage(imageBrush.Image) is not MewVGImage mewImage)
        {
            return false;
        }

        var flags = GetImageFlags() | MewVGImageFlags.Premultiplied;
        if (imageBrush.TileMode is TileMode.Tile or TileMode.TileX)
        {
            flags |= MewVGImageFlags.RepeatX;
        }
        if (imageBrush.TileMode is TileMode.Tile or TileMode.TileY)
        {
            flags |= MewVGImageFlags.RepeatY;
        }

        int imageId = mewImage.GetOrCreateImageId(_vg, flags);
        if (imageId == 0)
        {
            return false;
        }

        var dst = imageBrush.DestinationRect;
        float patternX = (float)dst.X;
        float patternY = (float)dst.Y;
        float patternW = (float)dst.Width;
        float patternH = (float)dst.Height;
        float angle = 0f;

        if (imageBrush.Transform is { } t)
        {
            // Decompose into translate + rotation + per-axis scale (ignores shear).
            // NanoVG's ImagePattern supports all three natively: translate via (cx,cy),
            // rotate via angle, scale by folding into (w,h).
            float scaleX = MathF.Sqrt(t.M11 * t.M11 + t.M12 * t.M12);
            float scaleY = MathF.Sqrt(t.M21 * t.M21 + t.M22 * t.M22);
            angle = MathF.Atan2(t.M12, t.M11);
            patternW *= scaleX;
            patternH *= scaleY;
            patternX += t.M31;
            patternY += t.M32;
        }

        float opacity = (float)imageBrush.Opacity;
        paint = _vg.ImagePattern(patternX, patternY, patternW, patternH, angle, imageId, opacity);
        return true;
    }

    public override void DrawBoxShadow(Rect bounds, double cornerRadius, double blurRadius,
        Color shadowColor, double offsetX = 0, double offsetY = 0)
    {
        if (blurRadius <= 0 || shadowColor.A == 0) return;

        float x = (float)(bounds.X + offsetX);
        float y = (float)(bounds.Y + offsetY);
        float w = (float)bounds.Width;
        float h = (float)bounds.Height;
        float cr = (float)Math.Min(Math.Max(cornerRadius, 0), Math.Min(w, h) * 0.5);
        float br = (float)blurRadius;

        var inner = ToNvgColor(shadowColor);
        var outer = ToNvgColor(Color.FromArgb(0, shadowColor.R, shadowColor.G, shadowColor.B));

        var paint = _vg.BoxGradient(x, y, w, h, cr, br, inner, outer);

        _vg.ShapeAntiAlias(false);
        _vg.BeginPath();
        _vg.Rect(x - br, y - br, w + br * 2, h + br * 2);
        _vg.FillPaint(paint);
        _vg.Fill();
        _vg.ShapeAntiAlias(true);
    }

    private void ReplayNvgPathCommands(PathGeometry path, FillRule fillRule = FillRule.NonZero,
        bool identityTransform = false)
    {
        if (identityTransform)
        {
            _vg.Save();
            ApplyDeviceTransform();
        }

        _vg.BeginPath();
        _vg.FillRule(fillRule == FillRule.EvenOdd ? MewVGFillRule.EvenOdd : MewVGFillRule.NonZero);

        foreach (var cmd in path.Commands)
        {
            switch (cmd.Type)
            {
                case PathCommandType.MoveTo:
                    _vg.MoveTo((float)cmd.X0, (float)cmd.Y0);
                    break;
                case PathCommandType.LineTo:
                    _vg.LineTo((float)cmd.X0, (float)cmd.Y0);
                    break;
                case PathCommandType.BezierTo:
                    _vg.BezierTo((float)cmd.X0, (float)cmd.Y0,
                                 (float)cmd.X1, (float)cmd.Y1,
                                 (float)cmd.X2, (float)cmd.Y2);
                    break;
                case PathCommandType.Close:
                    _vg.ClosePath();
                    break;
            }
        }

        if (identityTransform)
        {
            _vg.Restore();
        }
    }
    #endregion

    #region Image Helpers

    private void DrawImagePattern(int imageId, Rect destRect, float alpha, Rect? sourceRect, int imageWidthPx, int imageHeightPx)
    {
        if (destRect.Width <= 0 || destRect.Height <= 0)
        {
            return;
        }

        MewVGPaint paint;
        var fillRect = destRect;

        if (sourceRect is null)
        {
            // Within a pixel of native size: snap the quad so GL sampling is identity, or the
            // fractional-DPI resample softens the bitmap's pixel-snapped text.
            if (_transform.M12 == 0f && _transform.M21 == 0f && _transform.M11 == 1f && _transform.M22 == 1f)
            {
                double tx = _transform.M31;
                double ty = _transform.M32;
                var world = new Rect(destRect.X + tx, destRect.Y + ty, destRect.Width, destRect.Height);
                var snapped = LayoutRounding.SnapRectEdgesToPixels(world, DpiScale);
                if (Math.Abs(snapped.Width * DpiScale - imageWidthPx) <= 1.0 &&
                    Math.Abs(snapped.Height * DpiScale - imageHeightPx) <= 1.0)
                {
                    snapped = new Rect(snapped.X, snapped.Y, imageWidthPx / DpiScale, imageHeightPx / DpiScale);
                }
                fillRect = new Rect(snapped.X - tx, snapped.Y - ty, snapped.Width, snapped.Height);
            }

            paint = _vg.ImagePattern((float)fillRect.X, (float)fillRect.Y, (float)fillRect.Width, (float)fillRect.Height, 0f, imageId, alpha);
        }
        else
        {
            var src = sourceRect.Value;
            if (src.Width <= 0 || src.Height <= 0)
            {
                return;
            }

            double srcWidthDip = src.Width / DpiScale;
            double srcHeightDip = src.Height / DpiScale;
            if (srcWidthDip <= 0 || srcHeightDip <= 0)
            {
                return;
            }

            float scaleX = (float)(destRect.Width / srcWidthDip);
            float scaleY = (float)(destRect.Height / srcHeightDip);
            float imageWidthDip = (float)(imageWidthPx / DpiScale);
            float imageHeightDip = (float)(imageHeightPx / DpiScale);
            float patternW = imageWidthDip * scaleX;
            float patternH = imageHeightDip * scaleY;
            float patternX = (float)destRect.X - (float)(src.X / DpiScale * scaleX);
            float patternY = (float)destRect.Y - (float)(src.Y / DpiScale * scaleY);
            paint = _vg.ImagePattern(patternX, patternY, patternW, patternH, 0f, imageId, alpha);
        }

        // Outline AA only matters when the rect is rasterised non-axis-aligned
        // (rotation/skew). Axis-aligned image fills land on integer pixel boundaries -
        // the texture's own sampling handles edges and shape AA would add a needless
        // half-pixel feather. D2D applies the same coverage AA implicitly on its
        // bitmap draw; this matches that behaviour.
        bool isAxisAligned = _transform.M12 == 0f && _transform.M21 == 0f;
        if (isAxisAligned) _vg.ShapeAntiAlias(false);
        _vg.BeginPath();
        _vg.Rect((float)fillRect.X, (float)fillRect.Y, (float)fillRect.Width, (float)fillRect.Height);
        _vg.FillPaint(paint);
        _vg.Fill();
        if (isAxisAligned) _vg.ShapeAntiAlias(true);
    }

    /// <summary>
    /// Draws glyph quads laid out in raster pixels enlarged by <paramref name="rasterScale"/>, with the raster's top-left
    /// at (<paramref name="originX"/>, <paramref name="originY"/>), one draw per run of quads that sample the same atlas image.
    /// </summary>
    private void DrawGlyphQuads(ReadOnlySpan<MewVGImageQuad> quads, ReadOnlySpan<MewVGGlyphRunSegment> segments,
        double originX, double originY, Color color, TextRasterScale rasterScale, Rect? clip = null)
    {
        if (quads.IsEmpty)
        {
            return;
        }

        if (_glyphQuadScratch.Length < quads.Length)
        {
            _glyphQuadScratch = new MewVGImageQuad[Math.Max(quads.Length, _glyphQuadScratch.Length * 2)];
        }

        float left = (float)originX;
        float top = (float)originY;
        float inverseScaleX = (float)(1.0 / (DpiScale * rasterScale.X));
        float inverseScaleY = (float)(1.0 / (DpiScale * rasterScale.Y));
        for (int index = 0; index < quads.Length; index++)
        {
            var quad = quads[index];
            _glyphQuadScratch[index] = quad with
            {
                X = left + (quad.X * inverseScaleX),
                Y = top + (quad.Y * inverseScaleY),
                Width = quad.Width * inverseScaleX,
                Height = quad.Height * inverseScaleY,
            };
        }

        if (clip.HasValue)
        {
            ClipGlyphQuads(_glyphQuadScratch.AsSpan(0, quads.Length), clip.Value);
        }

        // Coverage takes the text colour; a colour glyph keeps its own colours and takes only the text's opacity.
        var tint = ToNvgColor(color);
        var colorGlyphTint = MewVGColor.RGBA(255, 255, 255, color.A);

        // As for an image fill: an axis-aligned quad covers whole pixels and needs no edge antialiasing.
        bool isAxisAligned = _transform.M12 == 0f && _transform.M21 == 0f;
        if (isAxisAligned) _vg.ShapeAntiAlias(false);
        foreach (var segment in segments)
        {
            _vg.FillImageQuads(segment.ImageId, _glyphQuadScratch.AsSpan(segment.Start, segment.Count),
                segment.IsColor ? colorGlyphTint : tint);
        }
        if (isAxisAligned) _vg.ShapeAntiAlias(true);
    }

    /// <summary>
    /// Whether text must be sampled smoothly: its texels land one-to-one on device pixels only unscaled and on an axis
    /// or quarter turn.
    /// </summary>
    private bool NeedsLinearTextFilter(TextRasterScale rasterScale)
    {
        const float EPSILON = 1e-3f;
        bool axisAligned = MathF.Abs(_transform.M12) < EPSILON && MathF.Abs(_transform.M21) < EPSILON;
        bool quarterTurn = MathF.Abs(_transform.M11) < EPSILON && MathF.Abs(_transform.M22) < EPSILON;
        return !rasterScale.IsIdentity || (!axisAligned && !quarterTurn);
    }

    /// <summary>Cuts each quad to <paramref name="clip"/>, moving its source edges by the same share; a quad wholly outside keeps no area.</summary>
    private static void ClipGlyphQuads(Span<MewVGImageQuad> quads, Rect clip)
    {
        float clipLeft = (float)clip.X;
        float clipTop = (float)clip.Y;
        float clipRight = (float)clip.Right;
        float clipBottom = (float)clip.Bottom;
        foreach (ref var quad in quads)
        {
            float quadLeft = Math.Max(quad.X, clipLeft);
            float quadTop = Math.Max(quad.Y, clipTop);
            float quadRight = Math.Min(quad.X + quad.Width, clipRight);
            float quadBottom = Math.Min(quad.Y + quad.Height, clipBottom);
            if (quadRight <= quadLeft || quadBottom <= quadTop)
            {
                quad = quad with { Width = 0, Height = 0, SourceWidth = 0, SourceHeight = 0 };
                continue;
            }

            float scaleX = quad.SourceWidth / quad.Width;
            float scaleY = quad.SourceHeight / quad.Height;
            quad = new MewVGImageQuad(
                quadLeft,
                quadTop,
                quadRight - quadLeft,
                quadBottom - quadTop,
                quad.SourceX + ((quadLeft - quad.X) * scaleX),
                quad.SourceY + ((quadTop - quad.Y) * scaleY),
                (quadRight - quadLeft) * scaleX,
                (quadBottom - quadTop) * scaleY);
        }
    }

    private MewVGImageFlags GetImageFlags()
    {
        return ImageScaleQuality switch
        {
            ImageScaleQuality.Fast => MewVGImageFlags.Nearest,
            ImageScaleQuality.HighQuality => MewVGImageFlags.GenerateMipmaps,
            _ => MewVGImageFlags.None,
        };
    }

    #endregion

    #region Utilities

    private Rect TransformRectToWorldAABB(Rect rect)
    {
        // Fast path: translation-only transform.
        if (_transform.M11 == 1f && _transform.M12 == 0f &&
            _transform.M21 == 0f && _transform.M22 == 1f)
        {
            return new Rect(rect.X + _transform.M31, rect.Y + _transform.M32,
                rect.Width, rect.Height);
        }

        // General case: transform all 4 corners and compute AABB.
        var tl = Vector2.Transform(new Vector2((float)rect.X, (float)rect.Y), _transform);
        var tr = Vector2.Transform(new Vector2((float)rect.Right, (float)rect.Y), _transform);
        var bl = Vector2.Transform(new Vector2((float)rect.X, (float)rect.Bottom), _transform);
        var br = Vector2.Transform(new Vector2((float)rect.Right, (float)rect.Bottom), _transform);

        float minX = MathF.Min(MathF.Min(tl.X, tr.X), MathF.Min(bl.X, br.X));
        float minY = MathF.Min(MathF.Min(tl.Y, tr.Y), MathF.Min(bl.Y, br.Y));
        float maxX = MathF.Max(MathF.Max(tl.X, tr.X), MathF.Max(bl.X, br.X));
        float maxY = MathF.Max(MathF.Max(tl.Y, tr.Y), MathF.Max(bl.Y, br.Y));

        return new Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
    }

    private static Rect IntersectClipBounds(Rect? current, Rect next)
    {
        if (!current.HasValue)
        {
            return next;
        }

        double left = Math.Max(current.Value.X, next.X);
        double top = Math.Max(current.Value.Y, next.Y);
        double right = Math.Min(current.Value.Right, next.Right);
        double bottom = Math.Min(current.Value.Bottom, next.Bottom);
        return right > left && bottom > top
            ? new Rect(left, top, right - left, bottom - top)
            : new Rect(left, top, 0, 0);
    }

    private static MewVGColor ToNvgColor(Color color) => MewVGColor.RGBA(color.R, color.G, color.B, color.A);


    /// <summary>
    /// Sets NanoVG stroke width with device-pixel snapping. The thickness is in DIP
    /// (input units); NanoVG applies the current transform (user × dpi) on its side,
    /// so we round to whole device pixels at total scale and convert back to DIP for
    /// NVG to multiply through. Result: stroke scales with transform like Skia/WPF/SVG
    /// while remaining crisp on fractional DPI.
    /// </summary>
    private void NvgStrokeWidth(float thickness)
    {
        if (thickness <= 0) { _vg.StrokeWidth(0); return; }
        float sx = MathF.Sqrt(_transform.M11 * _transform.M11 + _transform.M12 * _transform.M12);
        float sy = MathF.Sqrt(_transform.M21 * _transform.M21 + _transform.M22 * _transform.M22);
        float avgScale = (sx + sy) * 0.5f;
        float totalScale = avgScale * (float)DpiScale;
        if (totalScale < 0.001f) { _vg.StrokeWidth(thickness); return; }
        float snappedPx = MathF.Max(1, MathF.Round(thickness * totalScale));
        _vg.StrokeWidth(snappedPx / totalScale);
    }

    #endregion
}

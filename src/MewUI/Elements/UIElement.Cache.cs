using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

public abstract partial class UIElement
{
    /// <summary>
    /// The render-cache policy; a <see cref="BitmapCache"/> captures the element's output into an offscreen
    /// bitmap reused until its content, size or DPI changes, and null (the default) renders live.
    /// </summary>
    /// <remarks>
    /// The visual tree stays live under a cache: layout, hit testing and focus are unaffected.
    /// </remarks>
    public static readonly MewProperty<CacheMode?> CacheModeProperty =
        MewProperty<CacheMode?>.Register<UIElement>(nameof(CacheMode), null,
            MewPropertyOptions.AffectsRender,
            static (self, oldValue, newValue) =>
            {
                self._hasBitmapCache = newValue is BitmapCache;
                // The previous cache (if any) was built for the old policy; drop it so the next
                // render rebuilds under the new one.
                self.DisposeCacheEntry();
            });

    /// <summary>Gets or sets how this element's rendering is cached, or null for no cache.</summary>
    public CacheMode? CacheMode
    {
        get => GetValue(CacheModeProperty);
        set => SetValue(CacheModeProperty, value);
    }

    // Mirror of (CacheMode is BitmapCache) so the hot InvalidateVisual / Render paths avoid a
    // property-store lookup on every call.
    private bool _hasBitmapCache;

    /// <summary>True while a <see cref="BitmapCache"/> serves this element's pixels.</summary>
    internal bool HasBitmapCache => _hasBitmapCache;

    // Monotonic content version, bumped whenever this element invalidates its visual (directly or
    // via a descendant bubbling up through here). The cache stores the version it captured; a
    // mismatch triggers a re-snapshot. Using a version instead of a bool avoids losing an
    // invalidation that arrives while the snapshot itself is rendering.
    private long _contentVersion;

    private CacheEntry? _cache;
    private static long s_nextBitmapCacheOwnerId;
    private readonly string _bitmapCacheScope =
        $"BitmapCache:{Interlocked.Increment(ref s_nextBitmapCacheOwnerId)}";

    // What the last render pass observed: true while this element sat outside the cull viewport, and
    // false again once it is actually drawn. A repaint asked for from here reaches no pixels, so it
    // does not need to wake the window.
    private bool _culledSinceLastRender;

    // While > 0 on the current thread, the viewport-bounds cull in Render is bypassed: a cache
    // snapshot renders the whole subtree into an offscreen surface, so culling against the window
    // client rect would wrongly drop parts that fall outside the visible viewport.
    [ThreadStatic]
    private static int _cacheSnapshotDepth;

    // The surface of the cache snapshot being taken, in its own coordinates; null outside one.
    [ThreadStatic]
    private static Rect? _cacheSnapshotReach;

    internal static bool IsRenderingToCache => _cacheSnapshotDepth > 0;

    private void MarkSubtreeCulled()
    {
        if (_culledSinceLastRender)
        {
            return;
        }

        VisualTree.Visit(this, static element =>
        {
            if (element is UIElement uiElement)
            {
                uiElement.DisposeCacheEntry();
                uiElement._culledSinceLastRender = true;
            }
        });
    }

    /// <summary>Told by the scene whether any part of this visual or of what is under it reaches the surface.</summary>
    internal void NoteReachesSurface(bool reaches) => _culledSinceLastRender = !reaches;

    private void MarkRendered()
    {
        _culledSinceLastRender = false;
    }

    /// <summary>
    /// Marks this element as not reaching the screen while it is still drawn into an ancestor's cache.
    /// Its own cache is left alone: the snapshot in progress is writing through it.
    /// </summary>
    private void MarkCulledWhileCaching()
    {
        _culledSinceLastRender = true;
    }

    /// <summary>
    /// Ages the cached bitmaps above this element without waking the window. A repaint that is dropped
    /// still happened: an ancestor holding a snapshot of it must re-take that snapshot before showing it
    /// again, which the version mismatch makes it do the next time it renders.
    /// </summary>
    private void StaleCachedAncestors()
    {
        for (Element? element = Parent; element != null; element = element.Parent)
        {
            if (element is UIElement uiElement && uiElement._hasBitmapCache)
            {
                uiElement._contentVersion++;
            }
        }
    }

    /// <summary>
    /// Renders this element (and its subtree) when it is not part of any window's visual tree, e.g. a
    /// detached drag-preview element drawn into another surface. Bypasses the viewport cull, which would
    /// otherwise drop the whole subtree because it has no Window root.
    /// </summary>
    internal void RenderDetached(IGraphicsContext context)
    {
        var outerFrameContext = RenderFrameContext;
        RenderFrameContext = context;
        _cacheSnapshotDepth++;
        try
        {
            Render(context);
        }
        finally
        {
            _cacheSnapshotDepth--;
            RenderFrameContext = outerFrameContext;
        }
    }

    public override void InvalidateVisual()
    {
        // The version is bumped even when the walk stops at a culled visual, so a cache rebuilt after
        // this element comes back into view carries the content this repaint asked for.
        if (_hasBitmapCache)
        {
            _contentVersion++;
        }

        RaiseRenderDirty(Rendering.Retained.RenderDirtyKind.Content);
    }

    /// <summary>A cached bitmap holds its descendants' pixels, so a change under it makes it stale.</summary>
    private void NoteDescendantChangedUnderCache()
    {
        if (_hasBitmapCache)
        {
            _contentVersion++;
        }
    }

    /// <summary>
    /// Whether an invalidation stops here because the last render pass culled this visual. The cached
    /// ancestors are still told, since a cache rebuilt later must not serve the pixels from before.
    /// </summary>
    private bool StopsAtCulledVisual()
    {
        // SkipViewportCull is read live: an element that set it after being marked is drawn again and
        // has to be able to ask for it.
        if (!_culledSinceLastRender || SkipViewportCull || IsRenderingToCache)
        {
            return false;
        }

        StaleCachedAncestors();
        return true;
    }

    /// <summary>
    /// Renders this element by serving its cached bitmap, (re)building the cache first if missing
    /// or stale. Falls back to live rendering when the cache cannot be produced (e.g. zero size).
    /// </summary>
    // Two content changes closer than this are a stream (a scroll, an animation inside the cache),
    // not an isolated repaint.
    private const double RAPID_CONTENT_CHANGE_MS = 100;

    private long _lastRenderedCacheVersion;
    private long _lastCacheContentChangeTicks;

    private void RenderCached(IGraphicsContext context)
    {
        var window = FindVisualRoot() as Window;
        var factory = window?.GraphicsFactory ?? Application.DefaultGraphicsFactory;
        int deviceGeneration = window?.DeviceGeneration ?? 0;
        var bitmapCache = (BitmapCache)CacheMode!;

        // Content changing on consecutive frames makes a capture per frame, which costs more than
        // not caching at all: the subtree renders in full either way and the capture adds a target
        // switch, a second flush and the blit. A stream of changes therefore renders live, and the
        // first frame whose content held still captures once and goes back to serving the bitmap.
        long version = _contentVersion;
        bool liveStream = false;
        if (version != _lastRenderedCacheVersion)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double sinceMs = (now - _lastCacheContentChangeTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            liveStream = sinceMs <= RAPID_CONTENT_CHANGE_MS && bitmapCache.RenderAtScale == 1.0;
            _lastCacheContentChangeTicks = now;
            _lastRenderedCacheVersion = version;
        }

        if (liveStream)
        {
            RenderContentAndChildren(context);
            return;
        }

        // A snapshot that would have to be painted this frame waits for the window's capture budget;
        // until it is granted the subtree renders live and a frame is requested to try again. The
        // request goes to the window, not InvalidateVisual, which would read as a content change.
        bool wouldCapture = _cache == null || _cache.Version != version;
        if (wouldCapture && window != null && !window.TryTakeCaptureBudget())
        {
            RenderContentAndChildren(context);
            window.RequestRender();
            return;
        }

        bool cacheRebuilt = EnsureCache(factory, context.DpiScale, deviceGeneration, bitmapCache);

        if (_cache is { } entry)
        {
            if (cacheRebuilt && window != null)
            {
                entry.InvalidationOverlayColor = window.NextBitmapCacheInvalidationOverlayColor();
            }
            // Pixel-snapped 1:1 blit: the destination starts on the same snapped origin the capture
            // used and spans exactly the painted pixels, so nothing is resampled at a fractional
            // offset or squeezed by the ceil-sized snapshot.
            double blitScale = entry.DpiScale;
            var blitDest = new Rect(
                Math.Floor(LayoutRounding.ToDevicePixels(Bounds.Left, blitScale)) / blitScale,
                Math.Floor(LayoutRounding.ToDevicePixels(Bounds.Top, blitScale)) / blitScale,
                entry.PixelWidth / blitScale,
                entry.PixelHeight / blitScale);
            context.DrawImage(entry.Image, blitDest, new Rect(0, 0, entry.PixelWidth, entry.PixelHeight));
            if (!IsRenderingToCache &&
                window?.DevToolsBitmapCacheInvalidationOverlayEnabled == true)
            {
                context.FillRectangle(Bounds, entry.InvalidationOverlayColor);
            }
        }
        else
        {
            RenderContentAndChildren(context);
        }
    }

    /// <summary>
    /// The colour an opaque cache can be filled with, or <see langword="null"/> to cache with alpha.
    /// </summary>
    private Color? ResolveOpaqueCacheFill()
    {
        // Backends can only keep subpixel text antialiasing on a surface with no per-pixel alpha,
        // because subpixel coverage cannot be resolved against unknown backdrop pixels. The nearest
        // opaque background in the ancestry is what the cache would have been composited onto, so
        // priming it with that colour leaves the same pixels and keeps the text subpixel-rendered.
        var bounds = Bounds;

        for (Element? element = this; element != null; element = element.Parent)
        {
            if (element is Controls.Control control && control.Background.A == 255)
            {
                // This element's own background only covers the whole box when it is not rounded; a
                // rounded one leaves its corners to whatever is behind, which an ancestor colour supplies.
                if (!ReferenceEquals(element, this) || control.CornerRadius <= 0)
                {
                    return control.Background;
                }
            }

            // A sibling overlapping this element paints between it and any ancestor background, so that
            // background is not what the cache composites onto: filling with it would hide the sibling.
            if (element.Parent is IVisualTreeHost host && HasOverlappingSibling(host, element, bounds))
            {
                return null;
            }
        }

        return null;
    }

    // Scratch for the sibling-overlap visitor; the visual tree is walked only on the UI thread.
    private static Element? _overlapChild;
    private static Rect _overlapBounds;
    private static bool _overlapFound;

    // Single static delegate - no per-call closure allocation on the render path.
    private static readonly Func<Element, bool> _overlapVisitor = static sibling =>
    {
        if (ReferenceEquals(sibling, _overlapChild)
            || sibling is not UIElement uiElement
            || !uiElement.Bounds.IntersectsWith(_overlapBounds))
        {
            return true;
        }

        _overlapFound = true;
        return false;
    };

    private static bool HasOverlappingSibling(IVisualTreeHost parent, Element child, Rect bounds)
    {
        _overlapChild = child;
        _overlapBounds = bounds;
        _overlapFound = false;

        parent.VisitChildren(_overlapVisitor);

        _overlapChild = null;
        return _overlapFound;
    }

    private static int QuantizePixelPhase(Rect bounds, double scale)
    {
        double left = LayoutRounding.ToDevicePixels(bounds.Left, scale);
        double top = LayoutRounding.ToDevicePixels(bounds.Top, scale);
        double xPhase = left - Math.Floor(left);
        double yPhase = top - Math.Floor(top);
        return ((int)Math.Round(xPhase * 64) & 63) | (((int)Math.Round(yPhase * 64) & 63) << 6);
    }

    private bool EnsureCache(IGraphicsFactory factory, double dpiScale, int deviceGeneration, BitmapCache bitmapCache)
    {
        var bounds = Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            DisposeCacheEntry();
            return false;
        }

        double effectiveDpiScale = dpiScale * Math.Max(0.01, bitmapCache.RenderAtScale);

        // The capture runs from the element origin snapped down to the pixel grid, keeping the
        // fractional remainder inside the snapshot. Glyphs then rasterize at the same subpixel
        // phase the live subtree uses, so swapping between the blit and direct rendering does not
        // shift them; a capture anchored at the raw origin bakes a phase of zero instead.
        double leftPixel = Math.Floor(LayoutRounding.ToDevicePixels(bounds.Left, effectiveDpiScale));
        double topPixel = Math.Floor(LayoutRounding.ToDevicePixels(bounds.Top, effectiveDpiScale));
        double snappedLeft = leftPixel / effectiveDpiScale;
        double snappedTop = topPixel / effectiveDpiScale;
        int phaseQuantized = QuantizePixelPhase(bounds, effectiveDpiScale);
        int pixelWidth = Math.Max(1, (int)(Math.Ceiling(LayoutRounding.ToDevicePixels(bounds.Right, effectiveDpiScale)) - leftPixel));
        int pixelHeight = Math.Max(1, (int)(Math.Ceiling(LayoutRounding.ToDevicePixels(bounds.Bottom, effectiveDpiScale)) - topPixel));
        long version = _contentVersion;
        Color? opaqueFill = ResolveOpaqueCacheFill();

        var cacheKey = new RenderCacheKey(
            RenderCacheEntryKind.ViewportSnapshot,
            pixelWidth,
            pixelHeight,
            effectiveDpiScale,
            opaqueFill is null ? RenderPixelFormat.Bgra8888Premultiplied : RenderPixelFormat.Bgra8888,
            // The phase is baked into the pixels, so it keys the snapshot alongside the content.
            unchecked((ulong)version ^ ((ulong)(uint)phaseQuantized << 52)),
            DeviceId: 0,
            Scope: _bitmapCacheScope).ForDevice(factory);

        var entry = _cache;
        bool canReuse = entry != null
            && entry.PixelWidth == pixelWidth
            && entry.PixelHeight == pixelHeight
            && entry.DpiScale == effectiveDpiScale
            && entry.DeviceGeneration == deviceGeneration
            && entry.OpaqueFill == opaqueFill
            && entry.PixelPhase == phaseQuantized;

        if (canReuse && entry!.Version == version)
        {
            return false;
        }

        // Same surface, same image, same texture: only the content is stale, so it is repainted in
        // place and the persistent registration moves to the key naming the new content. Retiring
        // and re-acquiring here instead made every content change rebuild the lease, the image
        // wrapper and the renderer image id, which during a scroll inside a cache is every frame.
        if (canReuse && entry!.PersistentLease != null)
        {
            canReuse = factory.ResourceCache is RenderResourceCache resourceCache
                && resourceCache.TryRekey(entry.PersistentKey, cacheKey);
            if (canReuse)
            {
                entry.PersistentKey = cacheKey;
            }
        }


        if (!canReuse)
        {
            DisposeCacheEntry();
            if (factory.ResourceCache?.TryGet(cacheKey, out var cached) == true)
            {
                entry = new CacheEntry
                {
                    Surface = cached.Surface,
                    Image = cached.Image,
                    PersistentLease = cached,
                    PersistentKey = cacheKey,
                    PixelWidth = pixelWidth,
                    PixelHeight = pixelHeight,
                    DpiScale = effectiveDpiScale,
                    DeviceGeneration = deviceGeneration,
                    OpaqueFill = opaqueFill,
                    PixelPhase = phaseQuantized,
                    AccountedBytes = RenderResourceMetrics.ScratchBytes(cached.Surface.PixelWidth, cached.Surface.PixelHeight),
                    Version = version,
                };
                _cache = entry;
                RenderResourceMetrics.BitmapCacheEntryAdded(entry.AccountedBytes);
                return false;
            }

            // Pool-sized (approx-fitted) surface; PixelWidth/Height keep the painted content size
            // and the blit reads just that region.
            IRenderSurface surface = factory.AcquireScratchSurface(
                pixelWidth, pixelHeight, effectiveDpiScale, hasAlpha: opaqueFill is null, debugName: "BitmapCache");
            try
            {
                entry = new CacheEntry
                {
                    Surface = surface,
                    Image = factory.CreateImageView(surface),
                    PersistentKey = cacheKey,
                    PixelWidth = pixelWidth,
                    PixelHeight = pixelHeight,
                    DpiScale = effectiveDpiScale,
                    DeviceGeneration = deviceGeneration,
                    OpaqueFill = opaqueFill,
                    PixelPhase = phaseQuantized,
                    AccountedBytes = RenderResourceMetrics.ScratchBytes(surface.PixelWidth, surface.PixelHeight),
                };
                if (factory.ResourceCache is { } resourceCache)
                {
                    entry.PersistentLease = resourceCache.Add(cacheKey, entry.Surface, entry.Image);
                    entry.Surface = entry.PersistentLease.Surface;
                    entry.Image = entry.PersistentLease.Image;
                }
                _cache = entry;
                RenderResourceMetrics.BitmapCacheEntryAdded(entry.AccountedBytes);
            }
            catch
            {
                factory.ReleaseScratchSurface(surface);
                throw;
            }
        }

        using (IGraphicsContext cacheContext = factory.CreateContext(entry!.Surface))
        {
            cacheContext.BeginFrame(entry.Surface);
            cacheContext.Clear(opaqueFill ?? Color.Transparent);
            cacheContext.Translate(-snappedLeft, -snappedTop);

            var outerSnapshotReach = _cacheSnapshotReach;
            _cacheSnapshotReach = new Rect(0, 0, pixelWidth / effectiveDpiScale, pixelHeight / effectiveDpiScale);
            var outerFrameContext = RenderFrameContext;
            RenderFrameContext = cacheContext;
            _cacheSnapshotDepth++;
            try
            {
                // The cache blit replaces the element's own drawing and its children, so both are captured.
                RenderContentAndChildren(cacheContext);
            }
            finally
            {
                _cacheSnapshotDepth--;
                RenderFrameContext = outerFrameContext;
                _cacheSnapshotReach = outerSnapshotReach;
            }

            cacheContext.EndFrame();
        }

        entry.Version = version;

        return true;
    }

    private void DisposeCacheEntry()
    {
        if (_cache is not { } entry)
        {
            return;
        }
        _cache = null;
        RenderResourceMetrics.BitmapCacheEntryRemoved(entry.AccountedBytes);

        if (entry.PersistentLease != null)
        {
            entry.PersistentLease.Dispose();
            if (entry.Version != _contentVersion)
            {
                // The key embeds the version, so a stale snapshot can never be looked up again;
                // retiring it now hands its surface back to the scratch pool instead of parking it
                // until idle eviction, which would starve the reacquisition that follows.
                var cacheDevice = Application.IsRunning ? Application.Current.GraphicsFactory : Application.DefaultGraphicsFactory;
                cacheDevice?.ResourceCache?.Release(entry.PersistentKey);
            }
            return;
        }

        entry.Image.Dispose();
        // The surface itself goes back to the device scratch pool so the next cache (any element,
        // any window) can repaint into it instead of allocating.
        var device = Application.IsRunning ? Application.Current.GraphicsFactory : Application.DefaultGraphicsFactory;
        if (device != null)
        {
            device.ReleaseScratchSurface(entry.Surface);
        }
        else
        {
            entry.Surface.Dispose();
        }
    }


    private sealed class CacheEntry
    {
        public required IRenderSurface Surface { get; set; }
        public required IImage Image { get; set; }
        public IRenderCacheEntry? PersistentLease { get; set; }
        public required RenderCacheKey PersistentKey { get; set; }
        public required int PixelWidth { get; init; }
        public required int PixelHeight { get; init; }
        public required double DpiScale { get; init; }
        public required int DeviceGeneration { get; init; }
        public required Color? OpaqueFill { get; init; }
        public required int PixelPhase { get; init; }
        public required long AccountedBytes { get; init; }
        public long Version { get; set; }
        public Color InvalidationOverlayColor { get; set; }
    }
}

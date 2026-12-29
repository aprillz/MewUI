using System.Numerics;
using Aprillz.MewUI.Diagnostics;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering;

/// <summary>
/// Abstract base class for <see cref="IGraphicsContext"/> implementations.
/// Provides viewport-based early culling, pixel-snap and geometric-transform logic
/// so that all backends share the same canonical behaviour.
/// </summary>
internal abstract partial class GraphicsContextBase : IGraphicsContext, ITextBackendRenderContext
{
    /// <summary>Frame-bound text drawing surface; one shared implementation, not a backend specialization point.</summary>
    public ITextRenderContext Text => _textRenderContext ??= TextServices.GetRenderContext(this);

    // Looking the text context up takes a table lookup and a lock, and a frame asks once per text it draws.
    private ITextRenderContext? _textRenderContext;

    private static readonly EnvDebugLogger _stateLogger = new("MEWUI_GRAPHICS_DEBUG", "[GraphicsContextBase]");
    
    #region Viewport Culling

    private static readonly Rect InfiniteCullRect = new(-1_000_000, -1_000_000, 2_000_000, 2_000_000);

    private Rect _cullRect = InfiniteCullRect;
    private readonly Stack<Rect> _cullStack = CollectionPool<Stack<Rect>>.Rent();

    // The framework's alpha around the drawing code (an ancestor's fade, an open opacity scope); the backend's GlobalAlpha holds it times _drawingAlpha.
    private float _compositionAlpha = 1f;
    private float _drawingAlpha = 1f;
    private readonly Stack<(float Composition, float Drawing)> _alphaStack = CollectionPool<Stack<(float Composition, float Drawing)>>.Rent();

    private int _drawCalls;
    private int _cullCount;
    private int _saveCount;
    private int _restoreCount;
    private int _clipCount;
    private int _drawLineCount;
    private int _drawRectangleCount;
    private int _fillRectangleCount;
    private int _drawRoundedRectangleCount;
    private int _fillRoundedRectangleCount;
    private int _drawEllipseCount;
    private int _fillEllipseCount;
    private int _drawPathCount;
    private int _fillPathCount;
    private int _drawTextCount;
    private int _drawImageCount;

    /// <summary>Whether a frame is currently active (between BeginFrame and EndFrame).</summary>
    protected bool IsActive { get; private set; }

    /// <summary>Logical frame extent retained when the backend receives a larger pooled target.</summary>
    protected int FramePixelWidth { get; private set; }
    protected int FramePixelHeight { get; private set; }

    /// <summary>The frame's surface, in its own DIP coordinates.</summary>
    internal Rect FrameRect
    {
        get
        {
            double scale = DpiScale > 0 ? DpiScale : 1.0;
            return new Rect(0, 0, FramePixelWidth / scale, FramePixelHeight / scale);
        }
    }

    /// <summary>The context whose group this one draws, while it does; its drawing ends up on that context's surface.</summary>
    internal IGraphicsContext? GroupOwner { get; set; }

    /// <summary>Whether this context has been permanently disposed.</summary>
    private bool _disposed;

    /// <summary>Whether <see cref="Dispose"/> has run.</summary>
    internal bool IsDisposed => _disposed;

    /// <summary>Total draw/fill calls attempted this frame.</summary>
    public int DrawCallCount => _drawCalls;

    /// <summary>Draw/fill calls skipped by viewport culling this frame.</summary>
    public int CullCount => _cullCount;

    public RenderPrimitiveStats PrimitiveStats => new(
        _saveCount,
        _restoreCount,
        _clipCount,
        _drawLineCount,
        _drawRectangleCount,
        _fillRectangleCount,
        _drawRoundedRectangleCount,
        _fillRoundedRectangleCount,
        _drawEllipseCount,
        _fillEllipseCount,
        _drawPathCount,
        _fillPathCount,
        _drawTextCount,
        _drawImageCount);

    /// <summary>
    /// Starts a new frame for the given render target. Resets base cull state
    /// and calls <see cref="OnBeginFrame"/>. If a frame is already active,
    /// <see cref="EndFrame"/> is called first.
    /// </summary>
    public void BeginFrame(IRenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (IsActive) EndFrame();
        FramePixelWidth = target.PixelWidth;
        FramePixelHeight = target.PixelHeight;
        _hasRootTransform = false;
        _rootTransform = Matrix3x2.Identity;
        _cullRect = InfiniteCullRect;
        _cullStack.Clear();
        _compositionAlpha = 1f;
        _drawingAlpha = 1f;
        _alphaStack.Clear();
        _drawCalls = 0;
        _cullCount = 0;
        _saveCount = 0;
        _restoreCount = 0;
        _clipCount = 0;
        _drawLineCount = 0;
        _drawRectangleCount = 0;
        _fillRectangleCount = 0;
        _drawRoundedRectangleCount = 0;
        _fillRoundedRectangleCount = 0;
        _drawEllipseCount = 0;
        _fillEllipseCount = 0;
        _drawPathCount = 0;
        _fillPathCount = 0;
        _drawTextCount = 0;
        _drawImageCount = 0;
        IsActive = true;
        OnBeginFrame(target is IRenderSurface surface
            ? RenderSurfaceResource.ResolveBackendSurface(surface)
            : target);
    }

    /// <summary>
    /// Called after base state is reset for a new frame.
    /// Override to perform per-frame initialization (GPU context setup, etc.).
    /// </summary>
    protected virtual void OnBeginFrame(IRenderTarget target) { }

    internal bool OutsideCullRect(Rect bounds) => !bounds.IntersectsWith(_cullRect);

    internal void CountRoundedBatch(int calls, int fills, int outlines, int culled)
    {
        _drawCalls += calls;
        _fillRoundedRectangleCount += fills;
        _drawRoundedRectangleCount += outlines;
        _cullCount += culled;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="bounds"/> is entirely outside the visible area.
    /// </summary>
    protected bool IsCulled(Rect bounds)
    {
        _drawCalls++;
        if (OutsideCullRect(bounds))
        {
            _cullCount++;
            return true;
        }
        return false;
    }

    /// <summary>Whether a stroke along <paramref name="shape"/> is outside the visible area at the width it is drawn with.</summary>
    private bool IsStrokeCulled(Rect shape, double thickness) => IsCulled(StrokeCullBounds(shape, thickness));

    internal Rect StrokeCullBounds(Rect shape, double thickness)
    {
        double overhang = Retained.StrokeInk.DrawnWidth(thickness, Retained.StrokeInk.ScaleOf(GetTransform(), DpiScale)) * 0.5;
        return shape.Inflate(overhang, overhang);
    }

    #endregion

    /// <summary>
    /// Declares that the scope starts by filling its box opaquely; the default ignores it.
    /// </summary>
    public virtual void BeginOpaqueBackdrop() { }

    /// <summary>
    /// Ends the innermost <see cref="BeginOpaqueBackdrop"/> scope; the default ignores it.
    /// </summary>
    public virtual void EndOpaqueBackdrop() { }

    #region State Management (template methods - cull rect tracking)

    public void Save()
    {
        _saveCount++;
        _cullStack.Push(_cullRect);
        _alphaStack.Push((_compositionAlpha, _drawingAlpha));
        SaveCore();
    }

    public void Restore()
    {
        _restoreCount++;

        // _cullStack depth mirrors the backend's native save depth (one push per Save()).
        // An unmatched extra Restore would underflow the backend's state stack, so treat it
        // as a no-op instead of forwarding to RestoreCore().
        if (_cullStack.Count > 0)
        {
            _cullRect = _cullStack.Pop();
            (_compositionAlpha, _drawingAlpha) = _alphaStack.Pop();
            RestoreCore();
        }
        else
        {
            // Non-fatal: log and skip rather than crash, so a stray extra Restore() doesn't take down the app.
#if DEBUG
            _stateLogger.Write($"Restore() called without a matching Save(). {Environment.StackTrace}");
#else
            _stateLogger.Write("Restore() called without a matching Save().");
#endif
        }
    }

    public void SetClip(Rect rect)
    {
        _clipCount++;
        _cullRect = _cullRect.Intersect(rect);
        SetClipCore(rect);
    }

    public void SetClipRoundedRect(Rect rect, double radiusX, double radiusY)
    {
        _clipCount++;
        _cullRect = _cullRect.Intersect(rect);
        SetClipRoundedRectCore(rect, radiusX, radiusY);
    }

    public void SetClipPath(PathGeometry path)
    {
        _clipCount++;
        _cullRect = _cullRect.Intersect(path.GetBounds());
        SetClipPathCore(path);
    }

    public void Translate(double dx, double dy)
    {
        _cullRect = new Rect(_cullRect.X - dx, _cullRect.Y - dy, _cullRect.Width, _cullRect.Height);
        TranslateCore(dx, dy);
    }

    public void Rotate(double angleRadians)
    {
        if (angleRadians != 0)
            _cullRect = InfiniteCullRect;
        RotateCore(angleRadians);
    }

    public void Scale(double sx, double sy)
    {
        if (sx > 0 && sy > 0)
        {
            _cullRect = new Rect(
                _cullRect.X / sx, _cullRect.Y / sy,
                _cullRect.Width / sx, _cullRect.Height / sy);
        }
        else
        {
            _cullRect = InfiniteCullRect;
        }

        ScaleCore(sx, sy);
    }

    public void SetTransform(Matrix3x2 matrix)
    {
        // Carry the cull rect into the new coordinate space instead of dropping it. Callers that
        // replace the whole transform (an SVG viewBox, an element's own matrix) would otherwise
        // erase the viewport for everything drawn afterwards, and consumers that size work to the
        // visible area - filter source layers most of all - fall back to the full element extent.
        var previous = GetTransformCore();
        matrix = _hasRootTransform ? matrix * _rootTransform : matrix;
        SetTransformCore(matrix);
        if (_cullRect.Equals(InfiniteCullRect))
        {
            return;
        }

        // The rect is in the old local space; map it to world through the old transform, then
        // back through the new one. A non-invertible new transform leaves nothing to cull against.
        if (!Matrix3x2.Invert(matrix, out var inverse))
        {
            _cullRect = InfiniteCullRect;
            return;
        }

        _cullRect = TransformRect(TransformRect(_cullRect, previous), inverse);
    }

    /// <summary>Axis-aligned bounds of <paramref name="rect"/> after <paramref name="matrix"/>.</summary>
    private static Rect TransformRect(Rect rect, Matrix3x2 matrix)
    {
        var topLeft = Vector2.Transform(new Vector2((float)rect.X, (float)rect.Y), matrix);
        var topRight = Vector2.Transform(new Vector2((float)rect.Right, (float)rect.Y), matrix);
        var bottomLeft = Vector2.Transform(new Vector2((float)rect.X, (float)rect.Bottom), matrix);
        var bottomRight = Vector2.Transform(new Vector2((float)rect.Right, (float)rect.Bottom), matrix);

        double left = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X));
        double top = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y));
        double right = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X));
        double bottom = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y));
        return new Rect(left, top, right - left, bottom - top);
    }

    public Matrix3x2 GetTransform()
        => _hasRootTransform ? GetTransformCore() * _rootTransformInverse : GetTransformCore();

    public void ResetTransform()
    {
        _cullRect = InfiniteCullRect;
        if (_hasRootTransform)
        {
            SetTransformCore(_rootTransform);
        }
        else
        {
            ResetTransformCore();
        }
    }

    // Where this target stands inside the surface its drawing is meant for. A target that holds only
    // part of a frame takes transforms in that frame's coordinates and moves them onto itself.
    private Matrix3x2 _rootTransform = Matrix3x2.Identity;
    private Matrix3x2 _rootTransformInverse = Matrix3x2.Identity;
    private bool _hasRootTransform;

    /// <summary>Where this target stands inside the surface its drawing is meant for; identity for a target that is that surface.</summary>
    internal Matrix3x2 RootTransform => _rootTransform;

    /// <summary>Places this target inside a larger surface; every transform given afterwards is in that surface's coordinates.</summary>
    internal void SetRootTransform(Matrix3x2 rootTransform)
    {
        _hasRootTransform = !rootTransform.IsIdentity && Matrix3x2.Invert(rootTransform, out _rootTransformInverse);
        _rootTransform = _hasRootTransform ? rootTransform : Matrix3x2.Identity;
        _cullRect = InfiniteCullRect;
        SetTransformCore(_rootTransform);
    }

    public void ResetClip()
    {
        _clipCount++;
        _cullRect = InfiniteCullRect;
        ResetClipCore();
    }

    public void IntersectClip(Rect rect)
    {
        _clipCount++;
        _cullRect = _cullRect.Intersect(rect);
        IntersectClipCore(rect);
    }

    /// <summary>
    /// Returns the current cull rect in local (pre-transform) coords as a clip-bound query
    /// when finite, or <see langword="null"/> when no constraining clip is in effect (e.g.
    /// after <see cref="SetTransform"/> / <see cref="Rotate"/> / <see cref="ResetClip"/>
    /// which all reset the cull tracker to the infinite sentinel).
    /// </summary>
    public virtual Rect? GetClipBoundsLocal() =>
        _cullRect.Equals(InfiniteCullRect) ? null : _cullRect;

    protected abstract void SaveCore();

    protected abstract void RestoreCore();

    protected abstract void SetClipCore(Rect rect);

    protected abstract void SetClipRoundedRectCore(Rect rect, double radiusX, double radiusY);

    protected abstract void SetClipPathCore(PathGeometry path);

    protected abstract void TranslateCore(double dx, double dy);

    protected virtual void RotateCore(double angleRadians) { }

    protected virtual void ScaleCore(double sx, double sy) { }

    protected virtual void SetTransformCore(Matrix3x2 matrix) { }

    protected virtual Matrix3x2 GetTransformCore() => Matrix3x2.Identity;

    protected virtual void ResetTransformCore() { }

    protected virtual void ResetClipCore() { }

    protected virtual void IntersectClipCore(Rect rect) => SetClipCore(rect);

    #endregion

    #region Drawing Primitives (template methods - cull check)

    public void DrawLine(Point start, Point end, Color color, double thickness = 1)
    {
        _drawLineCount++;
        var lineBounds = new Rect(
            Math.Min(start.X, end.X),
            Math.Min(start.Y, end.Y),
            Math.Abs(end.X - start.X),
            Math.Abs(end.Y - start.Y));
        if (IsStrokeCulled(lineBounds, thickness)) return;
        DrawLineCore(start, end, color, thickness);
    }

    public void DrawRectangle(Rect rect, Color color, double thickness = 1)
    {
        _drawRectangleCount++;
        if (IsStrokeCulled(rect, thickness)) return;
        DrawRectangleCore(rect, color, thickness, false);
    }

    public void FillRectangle(Rect rect, Color color)
    {
        if (CullFillRectangle(rect)) return;
        FillRectangleCore(rect, color);
    }

    internal bool CullFillRectangle(Rect rect)
    {
        _fillRectangleCount++;
        return IsCulled(rect);
    }

    public void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color, double thickness = 1)
    {
        _drawRoundedRectangleCount++;
        if (IsStrokeCulled(rect, thickness)) return;
        DrawRoundedRectangleCore(rect, radiusX, radiusY, color, thickness);
    }

    public void FillRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color)
    {
        _fillRoundedRectangleCount++;
        if (IsCulled(rect)) return;
        FillRoundedRectangleCore(rect, radiusX, radiusY, color);
    }

    public void DrawEllipse(Rect bounds, Color color, double thickness = 1)
    {
        _drawEllipseCount++;
        if (IsStrokeCulled(bounds, thickness)) return;
        DrawEllipseCore(bounds, color, thickness);
    }

    public void FillEllipse(Rect bounds, Color color)
    {
        _fillEllipseCount++;
        if (IsCulled(bounds)) return;
        FillEllipseCore(bounds, color);
    }

    protected abstract void DrawLineCore(Point start, Point end, Color color, double thickness = 1);

    protected abstract void DrawRectangleCore(Rect rect, Color color, double thickness, bool strokeInset);

    protected abstract void FillRectangleCore(Rect rect, Color color);

    protected abstract void DrawRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color, double thickness = 1);

    protected abstract void FillRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color);

    protected abstract void DrawEllipseCore(Rect bounds, Color color, double thickness = 1);

    protected abstract void FillEllipseCore(Rect bounds, Color color);

    protected void RecordDrawPath() => _drawPathCount++;

    protected void RecordFillPath() => _fillPathCount++;

    #endregion

    #region Abstract - non-culled (pass-through)

    public abstract double DpiScale { get; }

    public virtual bool EnableAlphaTextHint { get; set; }

    public abstract void Clear(Color color);

    public abstract void DrawPath(PathGeometry path, Color color, double thickness = 1);

    public abstract void FillPath(PathGeometry path, Color color);

    // --- Core text API: layout + draw separation ---

    public BackendTextResourceTracker? TextTracker { get; set; }

    public abstract BackendTextLayout? CreateBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, in BackendTextLayoutConstraints constraints);

    public abstract void DrawBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, BackendTextLayout layout, Color color);

    /// <summary>
    /// Owner-aware overload. <paramref name="owner"/> is an opaque identity (typically the
    /// calling control instance, or a per-region marker for multi-region controls) used by
    /// backends with owner-keyed text caches to reuse the same rasterization buffer and GPU
    /// texture across renders even when the text content mutates. Backends that don't
    /// benefit from owner-keying inherit this default which discards <paramref name="owner"/>
    /// and forwards to the parameterless overload.
    /// </summary>
    public virtual void DrawBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, BackendTextLayout layout, Color color, object? owner)
        => DrawBackendTextLayout(text, format, layout, color);

    ITextBackendRun? ITextBackendRenderContext.CreateRun(
        ReadOnlySpan<char> text,
        IFont font,
        double width,
        double height,
        double letterSpacing)
    {
        // A run is drawn by the context that made it, the open layer's while there is one.
        if (_layerTarget is ITextBackendRenderContext layer)
        {
            return layer.CreateRun(text, font, width, height, letterSpacing);
        }

        var format = new BackendTextFormat
        {
            Font = font,
            HorizontalAlignment = TextAlignment.Left,
            VerticalAlignment = TextAlignment.Top,
            Wrapping = TextWrapping.NoWrap,
            Trimming = TextTrimming.None,
            LetterSpacing = letterSpacing
        };
        var constraints = new BackendTextLayoutConstraints(
            new Rect(0, 0, Math.Max(1, width), Math.Max(1, height)));
        var layout = CreateBackendTextLayout(text, format, in constraints);
        if (layout is null)
        {
            return null;
        }

        layout.InkOverhang = MeasureRunInkOverhang(text, format, layout);
        return new GraphicsBackendTextRun(text.ToString(), format, layout, width, height);
    }

    /// <summary>
    /// Ink of a text-engine run that falls outside its run box. The base reports none, so a backend
    /// that cannot measure glyph extents draws the box as before; one that can overrides this and
    /// draws that ink instead of clipping it.
    /// </summary>
    protected virtual TextInkOverhang MeasureRunInkOverhang(ReadOnlySpan<char> text, BackendTextFormat format, BackendTextLayout layout)
        => TextInkOverhang.None;

    void ITextBackendRenderContext.DrawRun(ITextBackendRun run, Point origin, Color color, object? owner)
    {
        if (_layerTarget is ITextBackendRenderContext layer)
        {
            layer.DrawRun(run, origin, color, owner);
            return;
        }

        if (run is not GraphicsBackendTextRun realized)
        {
            throw new ArgumentException("The text run was created by a different graphics backend.", nameof(run));
        }

        _drawTextCount++;
        realized.Layout.EffectiveBounds = new Rect(origin.X, origin.Y, realized.Width, realized.Height);
        DrawBackendTextLayout(realized.Text, realized.Format, realized.Layout, color, owner);
    }

    public abstract Size MeasureText(ReadOnlySpan<char> text, IFont font);

    public abstract Size MeasureText(ReadOnlySpan<char> text, IFont font, double maxWidth);

    private sealed class GraphicsBackendTextRun(
        string text,
        BackendTextFormat format,
        BackendTextLayout layout,
        double width,
        double height) : ITextBackendRun
    {
        public string Text { get; } = text;
        public BackendTextFormat Format { get; } = format;
        public BackendTextLayout Layout { get; } = layout;
        public double Width { get; } = Math.Max(1, width);
        public double Height { get; } = Math.Max(1, height);
        public nint NativeHandle => Layout.BackendHandle;
        public TextInkOverhang Ink => Layout.InkOverhang ?? TextInkOverhang.None;

        public void Dispose() => Layout.ReleaseBackendHandle();
    }

    public abstract ImageScaleQuality ImageScaleQuality { get; set; }

    public abstract void DrawImage(IImage image, Point location);

    public void DrawImage(IImage image, Rect destRect)
    {
        _drawImageCount++;
        if (IsCulled(destRect)) return;
        // Take the source extent from the logical image, which hides how large the pooled
        // allocation behind it actually is. Letting the backend default to the resolved image's
        // size samples the unused band of an oversized surface and squashes the content.
        DrawImageCore(
            ImageResource.ResolveBackendImage(image),
            destRect,
            new Rect(0, 0, image.PixelWidth, image.PixelHeight));
    }

    public void DrawImage(IImage image, Rect destRect, Rect sourceRect)
    {
        _drawImageCount++;
        if (IsCulled(destRect)) return;
        DrawImageCore(ImageResource.ResolveBackendImage(image), destRect, sourceRect);
    }

    protected abstract void DrawImageCore(IImage image, Rect destRect);

    protected abstract void DrawImageCore(IImage image, Rect destRect, Rect sourceRect);

    /// <summary>
    /// Ends the current frame. Calls <see cref="OnEndFrame"/> then resets base state.
    /// The context can be reused via <see cref="BeginFrame"/>.
    /// </summary>
    public void EndFrame()
    {
        if (!IsActive) return;
        try
        {
            CloseOpacityScopes();
            OnEndFrame();
        }
        finally
        {
            IsActive = false;
            _cullStack.Clear();
            _alphaStack.Clear();
            ReleaseFrameResources();
            TextServices.FrameEnded(this);
        }
    }

    // A backend may hold its drawing until the frame ends, so what a frame drew with stays alive until then.
    private List<Action>? _frameResourceReleases;

    /// <summary>Keeps a resource this frame drew with until the frame has ended.</summary>
    internal void ReleaseWhenFrameEnds(Action release)
    {
        if (IsActive)
        {
            (_frameResourceReleases ??= []).Add(release);
        }
        else
        {
            release();
        }
    }

    private void ReleaseFrameResources()
    {
        if (_frameResourceReleases == null)
        {
            return;
        }

        for (int index = 0; index < _frameResourceReleases.Count; index++)
        {
            _frameResourceReleases[index]();
        }

        _frameResourceReleases.Clear();
    }

    /// <summary>
    /// Called before base state is cleared at end of frame.
    /// Override to perform per-frame cleanup (EndDraw, swap buffers, etc.).
    /// </summary>
    protected virtual void OnEndFrame() { }

    /// <summary>
    /// Permanently releases all resources. Calls <see cref="EndFrame"/> if active,
    /// then <see cref="OnDispose"/>, then returns pooled collections.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (IsActive) EndFrame();
        _textRenderContext = null;
        TextServices.ReleaseRenderContext(this);
        OnDispose();
        _boxShadowStopsCache.Clear();
        CollectionPool.Return(_cullStack);
        CollectionPool.Return(_alphaStack);
    }

    /// <summary>
    /// Called during permanent destruction before pooled collections are returned.
    /// Override to release native resources, return subclass pools, etc.
    /// </summary>
    protected virtual void OnDispose() { }

    #endregion

    #region Optional capabilities

    public virtual float GlobalAlpha { get => 1f; set { } }

    /// <summary>
    /// Multiplies an alpha the framework applies around the drawing that follows, which that drawing's own
    /// <see cref="IGraphicsContext.GlobalAlpha"/> multiplies onto and cannot replace. The enclosing
    /// <see cref="Restore"/> undoes it.
    /// </summary>
    internal void MultiplyCompositionAlpha(float alpha)
    {
        if (_layerTarget != null)
        {
            CompositionAlpha.Multiply(_layerTarget, alpha);
        }
        else
        {
            _compositionAlpha *= alpha;
            GlobalAlpha = _compositionAlpha * _drawingAlpha;
        }
    }

    /// <summary>
    /// Saves the state and starts the drawing alpha over at one, with the alpha drawn so far and
    /// <paramref name="opacity"/> moved into the composition alpha, as a layer of its own would start.
    /// </summary>
    internal void BeginAlphaScope(double opacity)
    {
        Save();
        _compositionAlpha *= _drawingAlpha * (float)Math.Clamp(opacity, 0.0, 1.0);
        _drawingAlpha = 1f;
        GlobalAlpha = _compositionAlpha;
    }

    public virtual bool TextPixelSnap { get => true; set { } }

    #endregion

    #region FillPath with FillRule

    public virtual void FillPath(PathGeometry path, Color color, FillRule fillRule)
    {
        FillPath(path, color);
    }

    #endregion

    #region Pen / Brush overloads

    public virtual void DrawLine(Point start, Point end, Pen pen)
    {
        _drawLineCount++;
        if (pen.Brush is SolidColorBrush solidBrush) DrawLineCore(start, end, solidBrush.Color, pen.Thickness);
        else if (pen.Brush is GradientBrush gradientBrush) DrawLineCore(start, end, gradientBrush.GetRepresentativeColor(), pen.Thickness);
    }

    public virtual void DrawRectangle(Rect rect, Pen pen)
    {
        _drawRectangleCount++;
        if (IsStrokeCulled(rect, pen.Thickness)) return;
        if (pen.Brush is SolidColorBrush solidBrush) DrawRectangleCore(rect, solidBrush.Color, pen.Thickness, false);
        else if (pen.Brush is GradientBrush gradientBrush) DrawRectangleCore(rect, gradientBrush.GetRepresentativeColor(), pen.Thickness, false);
    }

    public virtual void FillRectangle(Rect rect, Brush brush)
    {
        _fillRectangleCount++;
        if (IsCulled(rect)) return;
        if (brush is SolidColorBrush s) FillRectangleCore(rect, s.Color);
        else if (brush is GradientBrush g) FillRectangleCore(rect, g.GetRepresentativeColor());
    }

    public virtual void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Pen pen)
    {
        _drawRoundedRectangleCount++;
        if (IsStrokeCulled(rect, pen.Thickness)) return;
        if (pen.Brush is SolidColorBrush solidBrush) DrawRoundedRectangleCore(rect, radiusX, radiusY, solidBrush.Color, pen.Thickness);
        else if (pen.Brush is GradientBrush gradientBrush) DrawRoundedRectangleCore(rect, radiusX, radiusY, gradientBrush.GetRepresentativeColor(), pen.Thickness);
    }

    public virtual void FillRoundedRectangle(Rect rect, double radiusX, double radiusY, Brush brush)
    {
        _fillRoundedRectangleCount++;
        if (IsCulled(rect)) return;
        if (brush is SolidColorBrush s) FillRoundedRectangleCore(rect, radiusX, radiusY, s.Color);
        else if (brush is GradientBrush g) FillRoundedRectangleCore(rect, radiusX, radiusY, g.GetRepresentativeColor());
    }

    public virtual void DrawEllipse(Rect bounds, Pen pen)
    {
        _drawEllipseCount++;
        if (IsStrokeCulled(bounds, pen.Thickness)) return;
        if (pen.Brush is SolidColorBrush solidBrush) DrawEllipseCore(bounds, solidBrush.Color, pen.Thickness);
        else if (pen.Brush is GradientBrush gradientBrush) DrawEllipseCore(bounds, gradientBrush.GetRepresentativeColor(), pen.Thickness);
    }

    public virtual void FillEllipse(Rect bounds, Brush brush)
    {
        _fillEllipseCount++;
        if (IsCulled(bounds)) return;
        if (brush is SolidColorBrush s) FillEllipseCore(bounds, s.Color);
        else if (brush is GradientBrush g) FillEllipseCore(bounds, g.GetRepresentativeColor());
    }

    public virtual void DrawPath(PathGeometry path, Pen pen)
    {
        if (pen.Brush is SolidColorBrush solidBrush) DrawPath(path, solidBrush.Color, pen.Thickness);
        else if (pen.Brush is GradientBrush gradientBrush) DrawPath(path, gradientBrush.GetRepresentativeColor(), pen.Thickness);
    }

    public virtual void FillPath(PathGeometry path, Brush brush)
    {
        if (brush is SolidColorBrush s) FillPath(path, s.Color, path.FillRule);
        else if (brush is GradientBrush g) FillPath(path, g.GetRepresentativeColor(), path.FillRule);
    }

    public virtual void FillPath(PathGeometry path, Brush brush, FillRule fillRule)
    {
        if (brush is SolidColorBrush s) FillPath(path, s.Color, fillRule);
        else if (brush is GradientBrush g) FillPath(path, g.GetRepresentativeColor(), fillRule);
    }

    #endregion

    #region DrawBoxShadow

    // Cache of the GradientStop arrays used to fade a box shadow's edges/corners, keyed by the
    // inputs that fully determine their contents (shadow color, the clamped corner radius actually
    // used, and blur radius). Bounds/offset are deliberately excluded: they only affect the gradient
    // brushes' endpoints (see below), not stop content, so including them would defeat the cache.
    // Capped and cleared wholesale on overflow rather than LRU-evicted since entries are cheap
    // (small managed arrays, no native resources) and box-shadow styling has low cardinality in
    // practice.
    private const int MaxBoxShadowStopsCacheEntries = 32;
    private readonly Dictionary<BoxShadowStopsKey, BoxShadowStopArrays> _boxShadowStopsCache = new();

    private readonly record struct BoxShadowStopsKey(Color ShadowColor, double CornerRadius, double BlurRadius)
    {
        public override string ToString() => nameof(BoxShadowStopsKey);
    }

    private readonly record struct BoxShadowStopArrays(GradientStop[] Fade, GradientStop[] CornerStops)
    {
        public override string ToString() => nameof(BoxShadowStopArrays);
    }

    public virtual void DrawBoxShadow(Rect bounds, double cornerRadius, double blurRadius,
        Color shadowColor, double offsetX = 0, double offsetY = 0)
    {
        if (blurRadius <= 0 || shadowColor.A == 0) return;

        // Early cull on the full shadow extent
        double br = blurRadius * 0.5;
        var shadowExtent = new Rect(
            bounds.X + offsetX - br,
            bounds.Y + offsetY - br,
            bounds.Width + br * 2,
            bounds.Height + br * 2);
        if (IsCulled(shadowExtent)) return;

        double sx = bounds.X + offsetX;
        double sy = bounds.Y + offsetY;
        double sw = bounds.Width;
        double sh = bounds.Height;
        // NanoVG's box gradient (the MewVG backend): full color br inside the edge, none br outside, linear between.
        // A radius below br is raised to br so the inner ramp of each side stays within one piece.
        double cr = Math.Min(Math.Max(Math.Max(cornerRadius, 0), br), Math.Min(sw, sh) * 0.5);

        var transparent = Color.FromArgb(0, shadowColor.R, shadowColor.G, shadowColor.B);

        double cornerSize = cr + br;

        // The stop arrays only depend on (shadowColor, cr, blurRadius), so they are reused across
        // calls that share those inputs (e.g. the same shadow style redrawn every frame at a
        // different scroll position). The gradient brushes below are NOT cached: their Point
        // geometry (edge/corner centers, endpoints) is baked in at construction and depends on
        // bounds/offset, which vary per call.
        var stopsKey = new BoxShadowStopsKey(shadowColor, cr, blurRadius);
        if (!_boxShadowStopsCache.TryGetValue(stopsKey, out var stopArrays))
        {
            GradientStop[] newFade = [new(0, shadowColor), new(1, transparent)];
            double solidStop = cr > br ? (cr - br) / cornerSize : 0;
            GradientStop[] newCornerStops = solidStop > 0
                ? [new(0, shadowColor), new(solidStop, shadowColor), new(1, transparent)]
                : [new(0, shadowColor), new(1, transparent)];

            stopArrays = new BoxShadowStopArrays(newFade, newCornerStops);

            if (_boxShadowStopsCache.Count >= MaxBoxShadowStopsCacheEntries)
            {
                _boxShadowStopsCache.Clear();
            }
            _boxShadowStopsCache[stopsKey] = stopArrays;
        }

        GradientStop[] fade = stopArrays.Fade;
        GradientStop[] cornerStops = stopArrays.CornerStops;

        double edgeW = sw - 2 * cr;
        double edgeH = sh - 2 * cr;

        // Nine non-overlapping pieces, so semi-transparent colors never blend twice: the core, four sides that ramp
        // from br inside the edge to br outside it, and four corners that ramp radially around the corner center.
        if (edgeW > 0 && edgeH > 0)
            FillRectangle(new Rect(sx + cr, sy + cr, edgeW, edgeH), shadowColor);

        if (edgeW > 0)
        {
            // Top
            FillRectangle(new Rect(sx + cr, sy - br, edgeW, cornerSize),
                new LinearGradientBrush(new Point(0, sy + br), new Point(0, sy - br),
                    fade, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));
            // Bottom
            FillRectangle(new Rect(sx + cr, sy + sh - cr, edgeW, cornerSize),
                new LinearGradientBrush(new Point(0, sy + sh - br), new Point(0, sy + sh + br),
                    fade, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));
        }

        if (edgeH > 0)
        {
            // Left
            FillRectangle(new Rect(sx - br, sy + cr, cornerSize, edgeH),
                new LinearGradientBrush(new Point(sx + br, 0), new Point(sx - br, 0),
                    fade, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));
            // Right
            FillRectangle(new Rect(sx + sw - cr, sy + cr, cornerSize, edgeH),
                new LinearGradientBrush(new Point(sx + sw - br, 0), new Point(sx + sw + br, 0),
                    fade, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));
        }
        double radius = cornerSize;

        // Top-left
        var tlCenter = new Point(sx + cr, sy + cr);
        FillRectangle(new Rect(sx - br, sy - br, cornerSize, cornerSize),
            new RadialGradientBrush(tlCenter, tlCenter, radius, radius,
                cornerStops, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));

        // Top-right
        var trCenter = new Point(sx + sw - cr, sy + cr);
        FillRectangle(new Rect(sx + sw - cr, sy - br, cornerSize, cornerSize),
            new RadialGradientBrush(trCenter, trCenter, radius, radius,
                cornerStops, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));

        // Bottom-left
        var blCenter = new Point(sx + cr, sy + sh - cr);
        FillRectangle(new Rect(sx - br, sy + sh - cr, cornerSize, cornerSize),
            new RadialGradientBrush(blCenter, blCenter, radius, radius,
                cornerStops, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));

        // Bottom-right
        var brCenter = new Point(sx + sw - cr, sy + sh - cr);
        FillRectangle(new Rect(sx + sw - cr, sy + sh - cr, cornerSize, cornerSize),
            new RadialGradientBrush(brCenter, brCenter, radius, radius,
                cornerStops, SpreadMethod.Pad, GradientUnits.UserSpaceOnUse, null));
    }

    #endregion

    #region Stroke Inset

    /// <summary>
    /// Draws a rounded rectangle with the stroke inset within <paramref name="rect"/>.
    /// When <paramref name="strokeInset"/> is <c>true</c>, the rect is deflated by half the
    /// quantized thickness so that the stroke outer edge aligns with <paramref name="rect"/>.
    /// </summary>
    public void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color, double thickness, bool strokeInset)
    {
        if (!strokeInset)
        {
            DrawRoundedRectangle(rect, radiusX, radiusY, color, thickness);
            return;
        }

        if (IsStrokeCulled(rect, thickness)) return;

        _drawRoundedRectangleCount++;
        var half = QuantizeHalfStroke(thickness, DpiScale);

        DrawRoundedRectangleCore(
            rect.Deflate(new Thickness(half)),
            Math.Max(0, radiusX - half),
            Math.Max(0, radiusY - half),
            color, thickness);
    }

    /// <summary>
    /// Draws a rectangle with the stroke inset within <paramref name="rect"/>.
    /// </summary>
    public void DrawRectangle(Rect rect, Color color, double thickness, bool strokeInset)
    {
        if (!strokeInset)
        {
            DrawRectangle(rect, color, thickness);
            return;
        }

        if (IsStrokeCulled(rect, thickness)) return;
        _drawRectangleCount++;
        DrawRectangleCore(rect, color, thickness, true);
    }

    /// <summary>
    /// Draws an ellipse with the stroke inset within <paramref name="bounds"/>.
    /// </summary>
    public void DrawEllipse(Rect bounds, Color color, double thickness, bool strokeInset)
    {
        if (!strokeInset)
        {
            DrawEllipse(bounds, color, thickness);
            return;
        }

        if (IsStrokeCulled(bounds, thickness)) return;
        _drawEllipseCount++;
        var half = QuantizeHalfStroke(thickness, DpiScale);
        var full = half * 2;
        DrawEllipseCore(
            new Rect(bounds.X + half, bounds.Y + half,
                     Math.Max(0, bounds.Width - full),
                     Math.Max(0, bounds.Height - full)),
            color, thickness);
    }

    #endregion

    #region Clip Inset

    /// <summary>
    /// Sets a rounded-rectangle clipping region adjusted for a border's inner contour.
    /// The radius is reduced by the quantized full stroke width so that the clip matches
    /// the inner edge of a stroke rendered with <paramref name="borderThickness"/>.
    /// </summary>
    public void SetClipRoundedRect(Rect rect, double radiusX, double radiusY, double borderThickness)
    {
        if (borderThickness <= 0)
        {
            SetClipRoundedRect(rect, radiusX, radiusY);
            return;
        }
        var half = QuantizeHalfStroke(borderThickness, DpiScale);
        var full = half * 2;
        SetClipRoundedRect(rect, Math.Max(0, radiusX - full), Math.Max(0, radiusY - full));
    }

    #endregion

    #region Line Pixel Snap

    /// <summary>
    /// Draws a pixel-snapped line. For axis-aligned lines with odd device-pixel widths,
    /// the position is offset by half a device pixel so stroke edges land on pixel boundaries.
    /// </summary>
    public virtual void DrawLine(Point start, Point end, Color color, double thickness, bool pixelSnap)
    {
        if (pixelSnap && thickness > 0)
        {
            SnapLinePosition(DpiScale, thickness, ref start, ref end);
        }

        DrawLine(start, end, color, thickness);
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Quantizes stroke thickness to integer device pixels and returns half.
    /// Ensures the inset deflation matches the actual rendered stroke width.
    /// </summary>
    protected static double QuantizeHalfStroke(double thickness, double dpiScale)
        => Retained.StrokeInk.HalfInset(thickness, dpiScale);

    /// <summary>
    /// Snaps an axis-aligned line position to device pixel boundaries.
    /// First rounds the position to the nearest integer pixel, then adds
    /// a half-pixel offset for odd-width strokes.
    /// </summary>
    protected static void SnapLinePosition(double scale, double thickness, ref Point start, ref Point end)
    {
        if (scale <= 0)
        {
            return;
        }

        double snappedDevPx = Math.Max(1, Math.Round(thickness * scale));
        double halfSnap = ((int)snappedDevPx & 1) != 0 ? 0.5 / scale : 0;

        if (Math.Abs(start.Y - end.Y) < 0.001) // horizontal
        {
            double y = Math.Round(start.Y * scale) / scale + halfSnap;
            start = new Point(start.X, y);
            end = new Point(end.X, y);
        }
        else if (Math.Abs(start.X - end.X) < 0.001) // vertical
        {
            double x = Math.Round(start.X * scale) / scale + halfSnap;
            start = new Point(x, start.Y);
            end = new Point(x, end.Y);
        }
    }

    #endregion
}

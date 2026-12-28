using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Diagnostics;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI;

/// <summary>
/// Event arguments for the <see cref="Window.Closing"/> event.
/// </summary>
public sealed class ClosingEventArgs
{
    private Action? _decisionResolved;
    private int _deferralsPending;

    /// <summary>Gets or sets whether the close is cancelled.</summary>
    public bool Cancel { get; set; }

    /// <summary>
    /// Defers the close decision until the returned deferral completes, letting an asynchronous
    /// handler decide <see cref="Cancel"/> after an await. Take it before the first await.
    /// </summary>
    public ClosingDeferral GetDeferral()
    {
        _deferralsPending++;
        return new ClosingDeferral(this);
    }

    internal bool IsDecisionPending => _deferralsPending > 0;

    internal void AttachDecisionResolved(Action callback) => _decisionResolved = callback;

    internal void CompleteDeferral()
    {
        _deferralsPending--;
        if (_deferralsPending == 0)
        {
            _decisionResolved?.Invoke();
        }
    }
}

/// <summary>
/// Keeps a <see cref="Window.Closing"/> decision pending until <see cref="Complete"/> (or dispose) is called.
/// </summary>
public sealed class ClosingDeferral : IDisposable
{
    private ClosingEventArgs? _owner;

    internal ClosingDeferral(ClosingEventArgs owner) => _owner = owner;

    /// <summary>Completes this deferral; the close decision resolves once every deferral has completed.</summary>
    public void Complete()
    {
        var owner = _owner;
        if (owner == null)
        {
            return;
        }

        _owner = null;
        owner.CompleteDeferral();
    }

    public void Dispose() => Complete();
}

/// <summary>
/// Represents a top-level window.
/// </summary>
public partial class Window : ContentControl, ILayoutRoundingHost
{
    static Window() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<Window>(DefaultStyles.CreateWindowStyle);

    private readonly DispatcherMergeKey _updatePassMergeKey = new(DispatcherPriority.Layout);
    private readonly DispatcherMergeKey _renderMergeKey = new(DispatcherPriority.Render);
    private readonly DispatcherMergeKey _hoverMergeKey = new(DispatcherPriority.Layout);
    private Action? _cachedHoverPass;

    private enum WindowLifetimeState
    {
        New,
        Shown,
        Hidden,
        Closed,
    }

    // Monotonic teardown phase owned by the close coordinator. Backends drive the native destroy
    // between transitions; the core enforces that each teardown step runs once and in order.
    private enum WindowClosePhase
    {
        Live,
        Closed,
        GraphicsReleased,
        VisualsDisposed,
    }

    private const double DefaultWidth = 800;
    private const double DefaultHeight = 600;

    private IWindowBackend? _backend;
    private WindowRenderTarget? _cachedRenderTarget;
    private IGraphicsContext? _renderContext;
    // True while RenderFrame is inside RenderFrameCore; guards against reentrant paints.
    private bool _renderFrameActive;
    private Action? _cachedInvalidateBackend;
    private Action? _cachedUpdatePass;
    private LayoutPerformanceStats _lastLayoutPerformanceStats;

    // Update-pass scheduler: the generation counts every RequestUpdatePass arrival, a pass converges
    // when one measure/arrange round completes without the generation moving. Element dirty flags
    // say where work is; they are never used as a convergence criterion (overlay chrome and hidden
    // elements stay legitimately dirty forever).
    private ulong _updateGeneration;
    private ulong _layoutCompletedGeneration = ulong.MaxValue;
    private int _updatePassDepth;

    // Elements that asked to be arranged while the content arranged; those still waiting get another round.
    private readonly List<Element> _arrangeRequests = new();
    private readonly HashSet<Element> _arrangeRequestsRetried = new();

    // A settled pass recorded its generation; an unsettled pass leaves it behind and posts
    // exactly one continuation.
    internal bool IsUpdatePassSettled => _updateGeneration == _layoutCompletedGeneration;

    /// <summary>Gets whether an update pass is running.</summary>
    internal bool IsInUpdatePass => _updatePassDepth > 0;

    /// <summary>Gets whether the update pass is arranging the content.</summary>
    internal bool IsArrangingContent { get; private set; }

    /// <summary>Records an element that asked to be arranged while the content arranged.</summary>
    internal void NoteArrangeRequest(Element element) => _arrangeRequests.Add(element);

    /// <summary>Marks the noted elements still waiting to be arranged so the next round reaches them, and reports whether any did.</summary>
    private bool SettleArrangeRequests()
    {
        bool waiting = false;
        for (int index = 0; index < _arrangeRequests.Count; index++)
        {
            var element = _arrangeRequests[index];

            // An element its host never arranges is retried once per layout, not every round.
            if (element.IsArrangeDirty && ReferenceEquals(element.FindVisualRoot(), this) && _arrangeRequestsRetried.Add(element))
            {
                element.MarkArrangeDirtyThroughAncestors();
                waiting = true;
            }
        }

        _arrangeRequests.Clear();
        return waiting;
    }

    // Sizing transaction (spec -> desired -> requested -> applied): the fit branch submits a
    // target once per change and accepts whatever client size the platform applies.
    private Size _requestedClientSize;
    private bool _hasRequestedClientSize;
    // DPI the last client-size request was converted with; a request is stale once the window moves
    // to a monitor with a different scale, even when the content's DIP size is unchanged.
    private uint _requestedClientSizeDpi;

    private Size _lastLayoutClientSizeDip = Size.Empty;
    private Thickness _lastLayoutPadding = Thickness.Zero;
    private Element? _lastLayoutContent;

    private Element? _hostedPortalRoot;

    // Layout, render, hit test, and propagation must all follow the same visual root:
    // the hosted portal root when this window is a surface for an externally-owned subtree
    // (native popup), else the template root when a template is applied, otherwise the content.
    // Internal: platform backends (caption hit testing, input guards) must use this
    // instead of Content, which is the logical user content only.
    internal Element? EffectiveVisualRoot => _hostedPortalRoot ?? TemplateVisualRoot ?? Content;

    /// <summary>
    /// Sets an externally-owned subtree for this window to lay out, render, and hit-test as its visual root
    /// without adopting it (its <c>Parent</c> stays with the true owner window). Used by the native popup host
    /// so a popup window is only a surface: resolution, DPI, and visual root of the content stay with the owner.
    /// </summary>
    internal void SetHostedPortalRoot(Element? root) => _hostedPortalRoot = root;

    private Point _hostedPortalOrigin;
    private Point _lastLayoutPortalOrigin;
    private double _hostedPortalScale = 1.0;

    internal double HostedPortalScale
    {
        get => _hostedPortalScale;
        set
        {
            if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (_hostedPortalScale == value) return;
            _hostedPortalScale = value;
            InvalidateMeasure();
        }
    }

    // Sample a long segment to avoid integer screen-coordinate rounding at fractional DPI.
    // macOS uses one virtual-desktop reference scale, independently of surface backing DPI.
    internal double ScreenUnitsPerDip
    {
        get
        {
            if (Handle == 0) return DpiScale;
            var a = ClientToScreen(Point.Zero);
            var b = ClientToScreen(new Point(1024, 0));
            return Math.Max(0.0001, Math.Abs(b.X - a.X) / 1024);
        }
    }

    internal Point VisualTreePointToSurface(Point point)
        => _hostedPortalRoot == null ? point : new Point(
            (point.X - _hostedPortalOrigin.X) * _hostedPortalScale,
            (point.Y - _hostedPortalOrigin.Y) * _hostedPortalScale);

    internal virtual void OnSurfaceCreated() { }

    /// <summary>
    /// Position (in the owner window's coordinate space) where the hosted portal subtree is arranged.
    /// The subtree keeps the owner's coordinate space so owner-relative logic (placement from element
    /// bounds, screen conversion through the owner) stays correct in both hosting modes; this surface
    /// translates by the origin at its render and input edges instead.
    /// </summary>
    internal Point HostedPortalOrigin
    {
        get => _hostedPortalOrigin;
        set
        {
            if (_hostedPortalOrigin != value)
            {
                _hostedPortalOrigin = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>
    /// Maps a surface-local point into the coordinate space the visual tree is arranged in.
    /// Identity unless this window hosts a portal subtree arranged at <see cref="HostedPortalOrigin"/>.
    /// </summary>
    internal Point SurfacePointToVisualTree(Point surfacePoint)
    {
        if (_hostedPortalRoot == null)
        {
            return surfacePoint;
        }

        return new Point(surfacePoint.X / _hostedPortalScale + _hostedPortalOrigin.X, surfacePoint.Y / _hostedPortalScale + _hostedPortalOrigin.Y);
    }

    private readonly List<AdornerEntry> _adorners = new();
    private RadioGroupManager? _radioGroups;
    private readonly List<Window> _ownedChildren = new();
    private readonly List<Window> _modalChildren = new();
    private readonly List<UIElement> _mouseOverOldPath = new(capacity: 16);
    private readonly List<UIElement> _mouseOverNewPath = new(capacity: 16);
    private readonly List<UIElement> _visualStateDirtyList = new();
    private Dictionary<UIElement, int>? _visualStateRequeues;
    private List<UIElement>? _visualStateLastLooks;
    private UIElement? _mouseOverElement;
    private UIElement? _capturedElement;
    private Point _lastMousePositionDip;
    private Point _lastMouseScreenPositionPx;
    private bool _loadedRaised;
    private bool _firstFrameRenderedRaised;
    private bool _firstFrameRenderedPending;
    private bool _frameEventsDue;
    private bool _subscribedToDispatcherChanged;
    private bool _buildHookRan;
    private WindowLifetimeState _lifetimeState;
    private WindowClosePhase _closePhase;
    private int _modalDisableCount;
    private bool _isDialogWindow;
    private IGpuInteropInvalidationSource? _gpuInvalidationSource;

    /// <summary>
    /// Gets the window backend (internal use only, e.g. for IME mode switching from controls).
    /// </summary>
    internal IWindowBackend? Backend => _backend;

    internal Action<Window>? BuildCallback { get; private set; }

    // Set by the hot reload registry when an OnBuild override was registered; lets the reload
    // and preview paths pick the virtual hook as the rebuild owner without reflection.
    internal bool HasBuildHookRegistered { get; set; }

    internal Point LastMousePositionDip => _lastMousePositionDip;

    internal Point LastMouseScreenPositionPx => _lastMouseScreenPositionPx;

    internal UIElement? MouseOverElement => _mouseOverElement;

    // A bitmap-cache capture costs a render-target switch and a flush, which on a phone GPU is a
    // dropped frame. While a scroll gesture runs no capture is taken (the subtree renders live), and
    // for a short settle after it captures are rationed per frame so they do not all land at once.
    private const int CAPTURES_PER_FRAME_WHILE_SETTLING = 1;
    private const double SCROLL_SETTLE_MS = 500;
    private bool _scrollGestureActive;
    private long _scrollGestureEndedTicks = long.MinValue;
    private int _captureBudgetRemaining = int.MaxValue;

    /// <summary>Tells the window whether a finger-driven scroll (pan or its coast) is in progress.</summary>
    internal void SetScrollGestureActive(bool active)
    {
        if (_scrollGestureActive == active)
        {
            return;
        }

        _scrollGestureActive = active;
        if (!active)
        {
            _scrollGestureEndedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        }
    }

    private void ResetCaptureBudgetForFrame()
    {
        if (_scrollGestureActive)
        {
            _captureBudgetRemaining = 0;
        }
        else if (System.Diagnostics.Stopwatch.GetElapsedTime(_scrollGestureEndedTicks).TotalMilliseconds < SCROLL_SETTLE_MS)
        {
            _captureBudgetRemaining = CAPTURES_PER_FRAME_WHILE_SETTLING;
        }
        else
        {
            _captureBudgetRemaining = int.MaxValue;
        }
    }

    /// <summary>Claims one bitmap-cache capture for this frame; false means the element must render live and try again next frame.</summary>
    internal bool TryTakeCaptureBudget()
    {
        if (_captureBudgetRemaining <= 0)
        {
            return false;
        }

        if (_captureBudgetRemaining != int.MaxValue)
        {
            _captureBudgetRemaining--;
        }

        return true;
    }

    internal UIElement? CapturedElement => _capturedElement;

    internal bool HasMouseCapture => _capturedElement != null;

    internal void ClearMouseCaptureState()
    {
        _pressCaptureButton = null;
        if (_capturedElement != null)
        {
            _capturedElement.SetMouseCaptured(false);
            _capturedElement = null;

            // Hover and the cursor followed the captured element; they follow the pointer again.
            UpdateCursorForElement(_mouseOverElement);
            ReevaluateMouseOver();
        }

        NotifyCaptureLost();
    }

    private void NotifyCaptureLost()
    {
        var onCaptureLost = _captureLostCallback;
        _captureLostCallback = null;
        onCaptureLost?.Invoke();
    }

    internal void ClearMouseOverState()
    {
        if (_mouseOverElement != null)
        {
            UpdateMouseOverChain(_mouseOverElement, null);
            _mouseOverElement = null;
        }
    }

    public void ClearMouseOver()
    {
        ClearMouseOverState();
    }

    internal void SetMouseOverElement(UIElement? element) => _mouseOverElement = element;

    /// <summary>
    /// Resolves the effective cursor for the given element by walking up the visual tree
    /// until an element with a non-null cursor is found, then applies it via the backend.
    /// </summary>
    internal void UpdateCursorForElement(UIElement? element)
    {
        // A captured element keeps the cursor for the whole gesture: the pointer leaves its bounds all the
        // time while dragging, and picking the cursor up from whatever lies under it there would flicker
        // between the drag cursor and the arrow.
        CursorType? cursor = null;
        for (var current = _capturedElement ?? element; current != null; current = current.Parent as UIElement)
        {
            var c = current.Cursor;
            if (c.HasValue)
            {
                cursor = c;
                break;
            }
        }

        // The element chain can be empty (no hit-test target under the pointer, e.g. a kiosk background)
        // or never override the cursor, so fall back to the window's own cursor (which may be
        // CursorType.None to hide it), then to the platform arrow default. A resolved
        // CursorType.None means "hide the cursor".
        cursor ??= Cursor;
        _backend?.SetCursor(cursor ?? CursorType.Arrow);
    }

    internal void UpdateLastMousePosition(Point positionDip, Point screenPositionPx)
    {
        _lastMousePositionDip = positionDip;
        _lastMouseScreenPositionPx = screenPositionPx;
        if (DevToolsGate.IsSupported)
        {
            InvalidateInspectorOverlayIfHoverChanged();
        }
    }

    /// <summary>True once the window has closed; input, hover and popups no longer apply to it.</summary>
    internal bool IsClosed => _lifetimeState == WindowLifetimeState.Closed;

    /// <summary>True while the window is hidden; it can be shown again, but nothing in it is hovered meanwhile.</summary>
    internal bool IsHidden => _lifetimeState == WindowLifetimeState.Hidden;

    internal void ReevaluateMouseOver()
    {
        var dispatcher = ApplicationDispatcher;
        if (dispatcher == null)
            return;

        // A burst of offset changes needs one hit test against the final layout and pointer position.
        _cachedHoverPass ??= ReevaluateMouseOverAfterLayout;
        if (dispatcher is IDispatcherCore core)
            core.PostMerged(_hoverMergeKey, _cachedHoverPass, DispatcherPriority.Layout);
        else
            dispatcher.BeginInvoke(DispatcherPriority.Layout, _cachedHoverPass);
    }

    private void ReevaluateMouseOverAfterLayout()
    {
        if (_lastPointerType == PointerType.Touch || _lifetimeState == WindowLifetimeState.Closed)
            return;

        var leaf = HitTest(_lastMousePositionDip);
        WindowInputRouter.UpdateMouseOver(this, WindowInputRouter.MouseOverTarget(this, leaf));
    }

    // The device behind the most recent pointer event, so scroll-driven hover re-evaluation can
    // tell a finger from a mouse.
    private PointerType _lastPointerType;

    internal PointerType LastPointerType => _lastPointerType;

    internal void NoteLastPointerType(PointerType pointerType) => _lastPointerType = pointerType;

    // Created on the first touch or pen contact, so a window that never sees one carries no recognizer.
    private PointerGestureRecognizer? _pointerGestures;

    internal PointerGestureRecognizer PointerGestures => _pointerGestures ??= new PointerGestureRecognizer(this);

    /// <summary>True while a released touch scroll is still moving the content.</summary>
    internal bool IsScrollCoasting => _pointerGestures?.IsCoasting == true;

    // Whether the left or right button was held at the most recent pointer event; a press in
    // progress keeps tooltips away (see PopupManager.ShowToolTip).
    internal bool IsLeftOrRightButtonDown => IsLeftButtonDown || IsRightButtonDown;

    internal bool IsLeftButtonDown { get; private set; }

    internal bool IsRightButtonDown { get; private set; }

    internal bool IsMiddleButtonDown { get; private set; }

    internal ModifierKeys LastPointerModifiers { get; private set; }

    internal void NotePointerState(bool leftDown, bool rightDown, bool middleDown, ModifierKeys modifiers)
    {
        IsLeftButtonDown = leftDown;
        IsRightButtonDown = rightDown;
        IsMiddleButtonDown = middleDown;
        LastPointerModifiers = modifiers;
    }

    internal void UpdateMouseOverChain(UIElement? oldLeaf, UIElement? newLeaf)
    {
        if (ReferenceEquals(oldLeaf, newLeaf))
        {
            return;
        }

        _mouseOverOldPath.Clear();
        for (var current = oldLeaf; current != null; current = current.Parent as UIElement)
        {
            _mouseOverOldPath.Add(current);
        }

        _mouseOverNewPath.Clear();
        for (var current = newLeaf; current != null; current = current.Parent as UIElement)
        {
            _mouseOverNewPath.Add(current);
        }

        int commonFromRoot = 0;
        while (commonFromRoot < _mouseOverOldPath.Count && commonFromRoot < _mouseOverNewPath.Count)
        {
            var oldAt = _mouseOverOldPath[_mouseOverOldPath.Count - 1 - commonFromRoot];
            var newAt = _mouseOverNewPath[_mouseOverNewPath.Count - 1 - commonFromRoot];
            if (!ReferenceEquals(oldAt, newAt))
            {
                break;
            }

            commonFromRoot++;
        }

        int oldUniqueCount = _mouseOverOldPath.Count - commonFromRoot;
        for (int i = 0; i < oldUniqueCount; i++)
        {
            _mouseOverOldPath[i].SetMouseOver(false);
        }

        int newUniqueCount = _mouseOverNewPath.Count - commonFromRoot;
        for (int i = newUniqueCount - 1; i >= 0; i--)
        {
            _mouseOverNewPath[i].SetMouseOver(true);
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Window"/> class.
    /// </summary>
    public Window()
    {
        AdornerLayer = new AdornerLayer(this);
        OverlayLayer = new OverlayLayer(this);
        _popupManager = new PopupManager(this);
        // The overlay shortcuts are developer tools; without them a trimmed app drops the overlay code.
        if (DevToolsGate.IsSupported)
        {
            InitializeBitmapCacheDiagnostics();
            RegisterRetainedDiagnostics();
        }

        // The tree window targets another window; giving it its own DevTools would nest them.
        if (DevToolsGate.IsSupported && this is not DebugVisualTreeWindow)
        {
            _devTools = new WindowDevTools(this);
        }
    }

    /// <summary>Gets the adorner layer of this window.</summary>
    public AdornerLayer AdornerLayer { get; }

    /// <summary>
    /// Gets the window-level overlay layer for elements positioned relative to the whole window,
    /// rendered above adorners and in-surface popups.
    /// </summary>
    /// <remarks>
    /// Native popups use separate OS surfaces. Examples: toast, progress ring, dim background.
    /// </remarks>
    public OverlayLayer OverlayLayer { get; }

    private readonly PopupManager _popupManager;

    private sealed class AdornerEntry
    {
        public required UIElement Adorned { get; init; }

        public required UIElement Element { get; init; }
    }

    private sealed class RadioGroupManager
    {
        private readonly Dictionary<string, WeakReference<RadioButton>> _namedSelected = new(StringComparer.Ordinal);
        private readonly ConditionalWeakTable<Element, WeakReference<RadioButton>> _unnamedSelected = new();

        public void Checked(RadioButton source, string? groupName, Element? parentScope)
        {
            if (groupName != null)
            {
                _namedSelected.TryGetValue(groupName, out var existingRef);
                var existing = TryGet(existingRef);

                _namedSelected[groupName] = new WeakReference<RadioButton>(source);

                if (existing != null && existing != source && existing.IsChecked)
                {
                    existing.CommitIsChecked(false);
                }

                return;
            }

            if (parentScope == null)
            {
                return;
            }

            _unnamedSelected.TryGetValue(parentScope, out var existingScopeRef);
            var existingScope = TryGet(existingScopeRef);

            _unnamedSelected.Remove(parentScope);
            _unnamedSelected.Add(parentScope, new WeakReference<RadioButton>(source));

            if (existingScope != null && existingScope != source && existingScope.IsChecked)
            {
                existingScope.CommitIsChecked(false);
            }
        }

        public void Unchecked(RadioButton source, string? groupName, Element? parentScope)
        {
            if (groupName != null)
            {
                if (_namedSelected.TryGetValue(groupName, out var existingRef) &&
                    TryGet(existingRef) == source)
                {
                    _namedSelected.Remove(groupName);
                }

                return;
            }

            if (parentScope == null)
            {
                return;
            }

            if (_unnamedSelected.TryGetValue(parentScope, out var scopeRef) &&
                TryGet(scopeRef) == source)
            {
                _unnamedSelected.Remove(parentScope);
            }
        }

        private static RadioButton? TryGet(WeakReference<RadioButton>? weak)
        {
            if (weak == null)
            {
                return null;
            }

            return weak.TryGetTarget(out var value) ? value : null;
        }
    }

    internal void RadioGroupChecked(RadioButton source, string? groupName, Element? parentScope)
        => (_radioGroups ??= new RadioGroupManager()).Checked(source, groupName, parentScope);

    internal void RadioGroupUnchecked(RadioButton source, string? groupName, Element? parentScope)
        => _radioGroups?.Unchecked(source, groupName, parentScope);

    /// <summary>
    /// Gets the platform window handle.
    /// </summary>
    public nint Handle => _backend?.Handle ?? 0;

    /// <summary>
    /// Converts a client-relative point in DIPs to screen coordinates in device pixels.
    /// </summary>
    /// <param name="clientPointDip">The client point in DIPs.</param>
    /// <returns>The screen point in device pixels.</returns>
    public Point ClientToScreen(Point clientPointDip)
    {
        if (_backend == null || Handle == 0)
        {
            throw new InvalidOperationException("Window is not initialized.");
        }

        return _backend.ClientToScreen(clientPointDip);
    }

    /// <summary>
    /// Converts a screen point in device pixels to client-relative coordinates in DIPs.
    /// </summary>
    /// <param name="screenPointPx">The screen point in device pixels.</param>
    /// <returns>The client point in DIPs.</returns>
    public Point ScreenToClient(Point screenPointPx)
    {
        if (_backend == null || Handle == 0)
        {
            throw new InvalidOperationException("Window is not initialized.");
        }

        return _backend.ScreenToClient(screenPointPx);
    }

    /// <summary>
    /// Gets or sets the window size configuration.
    /// </summary>
    [FluentExcluded("Computed; use MoveTo and the size helpers")]
    public WindowSize WindowSize
    {
        get;
        set
        {
            var previous = field;
            field = value;

            if (previous.IsResizable != field.IsResizable)
            {
                _backend?.SetResizable(field.IsResizable);
                CoerceValue(CanMaximizeProperty);
            }

            if (_backend != null && (!double.IsNaN(field.Width) || !double.IsNaN(field.Height)))
            {
                // Push the spec'd axes; a fit axis (NaN) keeps its current value until the fit
                // branch submits its content-derived target.
                _backend.SetClientSize(
                    double.IsNaN(field.Width) ? ClientSize.Width : field.Width,
                    double.IsNaN(field.Height) ? ClientSize.Height : field.Height);
            }

            // A new spec starts a new sizing transaction: the fit branch must re-submit.
            _hasRequestedClientSize = false;
            RequestUpdatePass();
        }
    } = WindowSize.Resizable(DefaultWidth, DefaultHeight);

    public static readonly MewProperty<string> TitleProperty =
        MewProperty<string>.Register<Window>(nameof(Title), "Window", MewPropertyOptions.None,
            static (self, _, _) => self.OnTitleChanged());

    public static readonly MewProperty<IconSource?> IconProperty =
        MewProperty<IconSource?>.Register<Window>(nameof(Icon), null, MewPropertyOptions.None,
            static (self, _, _) => self.OnIconChanged());

    public static readonly MewProperty<WindowStartupLocation> StartupLocationProperty =
        MewProperty<WindowStartupLocation>.Register<Window>(nameof(StartupLocation), WindowStartupLocation.CenterScreen, MewPropertyOptions.None);

    public new static readonly MewProperty<double> OpacityProperty =
        MewProperty<double>.Register<Window>(nameof(Opacity), 1.0, MewPropertyOptions.None,
            static (self, _, _) => self.OnOpacityChanged(),
            static (_, value) => Math.Clamp(value, 0.0, 1.0));

    public static readonly MewProperty<bool> AllowsTransparencyProperty =
        MewProperty<bool>.Register<Window>(nameof(AllowsTransparency), false, MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.OnAllowsTransparencyChanged());

    public static readonly MewProperty<double> ExtendClientAreaTitleBarHeightProperty =
        MewProperty<double>.Register<Window>(nameof(ExtendClientAreaTitleBarHeight), 0.0, MewPropertyOptions.None,
            static (self, _, _) => self.OnExtendClientAreaChanged());

    public static readonly MewProperty<bool> BorderlessProperty =
        MewProperty<bool>.Register<Window>(nameof(Borderless), false, MewPropertyOptions.None,
            static (self, _, _) => self.OnBorderlessChanged());

    public static readonly MewProperty<PlatformWindowOptions?> PlatformOptionsProperty =
        MewProperty<PlatformWindowOptions?>.Register<Window>(nameof(PlatformOptions), null, MewPropertyOptions.None,
            static (self, _, _) => self._backend?.SetPlatformOptions(self.PlatformOptions));

    public static readonly MewProperty<bool> UseLayoutRoundingProperty =
        MewProperty<bool>.Register<Window>(nameof(UseLayoutRounding), true, MewPropertyOptions.None);

    private static readonly MewPropertyKey<bool> IsActivePropertyKey =
        MewProperty<bool>.RegisterReadOnly<Window>(nameof(IsActive), false, MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<bool> IsActiveProperty = IsActivePropertyKey.Property;

    private static readonly MewPropertyKey<Size> ClientSizePropertyKey =
        MewProperty<Size>.RegisterReadOnly<Window>(nameof(ClientSize), new Size(DefaultWidth, DefaultHeight));

    /// <summary>The client size in DIPs.</summary>
    public static readonly MewProperty<Size> ClientSizeProperty = ClientSizePropertyKey.Property;

    private static readonly MewPropertyKey<double> DpiScalePropertyKey =
        MewProperty<double>.RegisterReadOnly<Window>(nameof(DpiScale), 1.0);

    /// <summary>The DPI scale factor relative to 96 DPI.</summary>
    public static readonly MewProperty<double> DpiScaleProperty = DpiScalePropertyKey.Property;

    private static readonly MewPropertyKey<Thickness> NativeChromeButtonInsetPropertyKey =
        MewProperty<Thickness>.RegisterReadOnly<Window>(nameof(NativeChromeButtonInset), default);

    /// <summary>The reserved area (in DIPs) for native chrome buttons.</summary>
    public static readonly MewProperty<Thickness> NativeChromeButtonInsetProperty = NativeChromeButtonInsetPropertyKey.Property;

    public static readonly MewProperty<WindowState> WindowStateProperty =
        MewProperty<WindowState>.Register<Window>(nameof(WindowState), WindowState.Normal, MewPropertyOptions.None,
            static (self, _, newValue) => self.OnWindowStateChanged(newValue));

    public static readonly MewProperty<bool> CanMinimizeProperty =
        MewProperty<bool>.Register<Window>(nameof(CanMinimize), true, MewPropertyOptions.None,
            static (self, _, _) => self._backend?.SetCanMinimize(self.CanMinimize));

    public static readonly MewProperty<bool> CanMaximizeProperty =
        MewProperty<bool>.Register<Window>(nameof(CanMaximize), true, MewPropertyOptions.None,
            static (self, _, _) => self._backend?.SetCanMaximize(self.CanMaximize),
            static (self, value) => value && self.WindowSize.IsResizable);

    public static readonly MewProperty<bool> CanCloseProperty =
        MewProperty<bool>.Register<Window>(nameof(CanClose), true, MewPropertyOptions.None,
            static (self, _, _) => self._backend?.SetCanClose(self.CanClose));

    public static readonly MewProperty<bool> TopmostProperty =
        MewProperty<bool>.Register<Window>(nameof(Topmost), false, MewPropertyOptions.None,
            static (self, _, _) => self._backend?.SetTopmost(self.Topmost));

    public static readonly MewProperty<bool> ShowInTaskbarProperty =
        MewProperty<bool>.Register<Window>(nameof(ShowInTaskbar), true, MewPropertyOptions.None,
            static (self, _, _) => self._backend?.SetShowInTaskbar(self.ShowInTaskbar));

    public static readonly MewProperty<bool> ShowActivatedProperty =
        MewProperty<bool>.Register<Window>(nameof(ShowActivated), true);

    /// <summary>
    /// Gets or sets the window title.
    /// </summary>
    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the window icon.
    /// </summary>
    public IconSource? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>
    /// Gets the owner window. Set via <see cref="Show(Window?)"/> or <see cref="ShowDialogAsync(Window?)"/>.
    /// Used for <see cref="WindowStartupLocation.CenterOwner"/> positioning and modal dialog ownership.
    /// </summary>
    public Window? Owner { get; private set; }

    internal bool IsDialogWindow => _isDialogWindow;

    /// <summary>
    /// Hint for platform backends to use their alert-panel animation, where they have one.
    /// </summary>
    internal bool IsAlertWindow { get; set; }

    /// <summary>
    /// Gets or sets whether this is a floating tool window: a thin native title bar with move and
    /// close only, excluded from the taskbar, floating above its <see cref="Owner"/>.
    /// </summary>
    /// <remarks>
    /// Must be set before <see cref="Show(Window?)"/>, since the native window is built from it;
    /// setting it after the window is shown throws. Ignored when <see cref="AllowsTransparency"/>
    /// is true, which removes the chrome entirely.
    /// </remarks>
    public bool IsToolWindow
    {
        get => _kind == WindowKind.Tool;
        set
        {
            if (_backend is not null)
            {
                throw new InvalidOperationException("IsToolWindow must be set before the window is shown.");
            }
            if (value)
            {
                _kind = WindowKind.Tool;
            }
            else if (_kind == WindowKind.Tool)
            {
                _kind = WindowKind.Normal;
            }
        }
    }

    private WindowKind _kind;

    /// <summary>
    /// The mutually exclusive surface role of this window: framework surfaces (popup, overlay) set it
    /// at construction, tool windows via <see cref="IsToolWindow"/>. Backends branch on this for
    /// creation class, style mask, and show path; cumulative traits (dialog, alert) stay separate flags.
    /// </summary>
    internal WindowKind Kind
    {
        get => _kind;
        init => _kind = value;
    }

    /// <summary>
    /// Whether this window is a non-activating surface (popup or overlay): it must never take native
    /// activation away from its owner. Backends consult it wherever a window could be activated.
    /// </summary>
    internal bool IsNonActivatingSurface => _kind is WindowKind.Popup or WindowKind.Overlay;

    /// <summary>Whether showing this window must leave the current activation where it is.</summary>
    internal bool ShowsWithoutActivation => IsNonActivatingSurface || !ShowActivated;

    /// <summary>Whether this surface lets the mouse through to whatever is underneath.</summary>
    internal bool IsInputTransparentSurface { get; set; }

    /// <summary>
    /// Whether this window is a chrome-less surface: no native title bar, border, shadow, or close
    /// affordance - the framework draws everything. Backends consult this where OS chrome machinery
    /// would otherwise engage (style mask selection, close path that requires a close affordance).
    /// </summary>
    internal bool UsesBorderlessSurfaceChrome => _kind is WindowKind.Popup or WindowKind.Overlay or WindowKind.MenuHost;

    /// <summary>
    /// Whether the framework owns this window for its own use (a menu host, or a popup it owns): such a window is
    /// not one of the application's windows and never counts toward ending the run.
    /// </summary>
    internal bool IsFrameworkInternal => _kind == WindowKind.MenuHost || Owner?.IsFrameworkInternal == true;

    /// <summary>
    /// The opaque color a non-transparent window clears to: the user-set <see cref="Control.Background"/> when it
    /// is opaque, otherwise the themed window background. Backends use this to seed the native window background so
    /// the surface is filled on map instead of showing through until the first paint.
    /// </summary>
    internal Color EffectiveOpaqueBackground => Background.A > 0 ? Background : Theme.Palette.WindowBackground;

    /// <summary>
    /// Gets or sets the initial window placement behavior, which must be set before
    /// <see cref="Show"/> is called.
    /// </summary>
    public WindowStartupLocation StartupLocation
    {
        get => GetValue(StartupLocationProperty);
        set
        {
            ThrowIfShown();
            SetValue(StartupLocationProperty, value);
        }
    }

    // Backends resolve placement through this rather than the raw property.
    internal WindowStartupLocation EffectiveStartupLocation =>
        ResolveEffectiveStartupLocation(StartupLocation, Owner != null && Owner.Handle != 0);

    // Pure decision so the placement fallback is unit-testable in isolation. A CenterOwner window whose
    // owner is absent or not yet realized has nothing to center against, so it centers on the screen
    // instead of falling through to a backend default position.
    internal static WindowStartupLocation ResolveEffectiveStartupLocation(WindowStartupLocation requested, bool hasRealizedOwner)
        => requested == WindowStartupLocation.CenterOwner && !hasRealizedOwner
            ? WindowStartupLocation.CenterScreen
            : requested;

    /// <summary>
    /// Gets the resolved startup position in DIPs for <see cref="WindowStartupLocation.CenterOwner"/>
    /// and <see cref="WindowStartupLocation.Manual"/> modes. <see langword="null"/> for <see cref="WindowStartupLocation.CenterScreen"/>.
    /// </summary>
    internal Point? ResolvedStartupPosition => StartupPosition;

    internal Point? StartupPosition
    {
        get;
        set
        {
            ThrowIfShown();
            field = value;
        }
    }

    /// <summary>Startup position in screen device pixels; takes precedence over <see cref="StartupPosition"/>.</summary>
    internal (int X, int Y)? StartupPositionPx
    {
        get;
        set
        {
            ThrowIfShown();
            field = value;
        }
    }

    /// <summary>
    /// Gets or sets the window opacity (0..1).
    /// </summary>
    public new double Opacity
    {
        get => GetValue(OpacityProperty);
        set => SetValue(OpacityProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the window supports per-pixel transparency (platform dependent).
    /// </summary>
    public bool AllowsTransparency
    {
        get => GetValue(AllowsTransparencyProperty);
        set => SetValue(AllowsTransparencyProperty, value);
    }

    /// <summary>
    /// Gets or sets the height in DIPs of the custom title bar area; a value above 0 extends the
    /// client area into the title bar, and 0 restores the default title bar. Whether the native frame
    /// and chrome buttons remain is reported by <see cref="ChromeCapabilities"/>.
    /// </summary>
    public double ExtendClientAreaTitleBarHeight
    {
        get => GetValue(ExtendClientAreaTitleBarHeightProperty);
        set => SetValue(ExtendClientAreaTitleBarHeightProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the entire native non-client area (title bar and border) is removed.
    /// </summary>
    /// <remarks>
    /// Independent of <see cref="WindowState"/> and preserved across fullscreen transitions. A
    /// borderless window has no native resize/move grips; use <see cref="DragMove"/> /
    /// <see cref="DragResize"/>.
    /// </remarks>
    public bool Borderless
    {
        get => GetValue(BorderlessProperty);
        set => SetValue(BorderlessProperty, value);
    }

    /// <summary>
    /// Gets or sets the platform-specific window options; options for a mismatched platform throw
    /// <see cref="InvalidOperationException"/> at backend attach time.
    /// </summary>
    public PlatformWindowOptions? PlatformOptions
    {
        get => GetValue(PlatformOptionsProperty);
        set => SetValue(PlatformOptionsProperty, value);
    }

    /// <summary>
    /// Gets the native window chrome capabilities supported by the current platform.
    /// </summary>
    public WindowChromeCapabilities ChromeCapabilities => _backend?.ChromeCapabilities ?? WindowChromeCapabilities.None;

    /// <summary>
    /// Gets whether the platform provides native chrome buttons (close, minimize, maximize)
    /// when <see cref="ExtendClientAreaTitleBarHeight"/> is active.
    /// </summary>
    public bool HasNativeChromeButtons => ChromeCapabilities.HasFlag(WindowChromeCapabilities.NativeChromeButtons);

    /// <summary>
    /// Gets the reserved area (in DIPs) for native chrome buttons.
    /// Use as margin/padding on the title bar to avoid overlapping native buttons.
    /// </summary>
    public Thickness NativeChromeButtonInset => GetValue(NativeChromeButtonInsetProperty);

    /// <summary>
    /// Reads the native chrome button area again. The platform calls it after a change this window does not make
    /// itself, such as the end of a full-screen transition.
    /// </summary>
    internal void RefreshNativeChromeButtonInset()
        => SetValue(NativeChromeButtonInsetPropertyKey, _backend?.NativeChromeButtonInset ?? default);

    /// <summary>
    /// Sets the native window border color where the platform supports it (see
    /// <see cref="WindowChromeCapabilities.NativeBorderColor"/>); null restores the default.
    /// </summary>
    public void SetWindowBorderColor(Color? color) => _backend?.SetWindowBorderColor(color);

    private void OnTitleChanged() => _backend?.SetTitle(Title);

    private void OnIconChanged() => _backend?.SetIcon(Icon);

    private void OnOpacityChanged() => _backend?.SetOpacity(Opacity);

    private void OnAllowsTransparencyChanged()
    {
        _backend?.SetAllowsTransparency(AllowsTransparency);
        if (AsksForSystemBackdrop)
        {
            PushSystemBackdrop();
        }
    }

    private void OnExtendClientAreaChanged()
    {
        _backend?.SetExtendClientAreaToTitleBar(ExtendClientAreaTitleBarHeight);
        RefreshNativeChromeButtonInset();
    }

    /// <summary>
    /// Whether a client point (in DIPs) lies on blank space of the extended title bar, where a press moves the
    /// window, rather than on content that takes the press.
    /// </summary>
    internal bool IsExtendedTitleBarCaption(Point position)
    {
        if (position.Y < 0 || position.Y >= ExtendClientAreaTitleBarHeight)
        {
            return false;
        }

        // The visual root is arranged inside the window's padding already, so the point is tested where it is, as
        // input is.
        var visualRoot = EffectiveVisualRoot as UIElement;
        var hit = visualRoot?.HitTest(position);
        return hit == null || hit == visualRoot || (!hit.Focusable && hit is Panel);
    }

    private void OnBorderlessChanged() => _backend?.SetBorderless(Borderless);

    /// <summary>
    /// Gets the actual window client width in DIPs.
    /// To change the window size, use <see cref="WindowSize"/>.
    /// </summary>
    public new double Width => ClientSize.Width;

    /// <summary>
    /// Gets the actual window client height in DIPs.
    /// To change the window size, use <see cref="WindowSize"/>.
    /// </summary>
    public new double Height => ClientSize.Height;

    /// <summary>
    /// Gets the minimum width from <see cref="WindowSize"/>. Use <see cref="WindowSize"/> to configure constraints.
    /// </summary>
    public new double MinWidth => WindowSize.MinWidth;

    /// <summary>
    /// Gets the minimum height from <see cref="WindowSize"/>. Use <see cref="WindowSize"/> to configure constraints.
    /// </summary>
    public new double MinHeight => WindowSize.MinHeight;

    /// <summary>
    /// Gets the maximum width from <see cref="WindowSize"/>. Use <see cref="WindowSize"/> to configure constraints.
    /// </summary>
    public new double MaxWidth => WindowSize.MaxWidth;

    /// <summary>
    /// Gets the maximum height from <see cref="WindowSize"/>. Use <see cref="WindowSize"/> to configure constraints.
    /// </summary>
    public new double MaxHeight => WindowSize.MaxHeight;

    /// <summary>
    /// Gets whether the window is currently active.
    /// </summary>
    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        private set => SetValue(IsActivePropertyKey, value);
    }

    /// <summary>
    /// Gets or sets the window display state.
    /// </summary>
    public WindowState WindowState
    {
        get => GetValue(WindowStateProperty);
        set => SetValue(WindowStateProperty, value);
    }

    /// <summary>Gets or sets whether the minimize button is enabled; the default is true.</summary>
    public bool CanMinimize
    {
        get => GetValue(CanMinimizeProperty);
        set => SetValue(CanMinimizeProperty, value);
    }

    /// <summary>Gets or sets whether the maximize button is enabled; the default is true.</summary>
    public bool CanMaximize
    {
        get => GetValue(CanMaximizeProperty);
        set => SetValue(CanMaximizeProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the native close button is enabled; the default is true. Keyboard shortcuts and
    /// <see cref="Close"/> still close the window; cancel <see cref="Closing"/> to keep it open.
    /// </summary>
    public bool CanClose
    {
        get => GetValue(CanCloseProperty);
        set => SetValue(CanCloseProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the window stays on top of other windows.
    /// </summary>
    public bool Topmost
    {
        get => GetValue(TopmostProperty);
        set => SetValue(TopmostProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the window appears in the taskbar.
    /// </summary>
    public bool ShowInTaskbar
    {
        get => GetValue(ShowInTaskbarProperty);
        set => SetValue(ShowInTaskbarProperty, value);
    }

    /// <summary>
    /// Gets or sets whether showing the window activates it; where a platform cannot maximize without
    /// activating, a window shown maximized is activated regardless.
    /// </summary>
    public bool ShowActivated
    {
        get => GetValue(ShowActivatedProperty);
        set => SetValue(ShowActivatedProperty, value);
    }

    /// <summary>
    /// Gets the window bounds before it was minimized or maximized.
    /// </summary>
    public Rect RestoreBounds { get; private set; }

    /// <summary>Minimizes the window.</summary>
    public void Minimize() => WindowState = WindowState.Minimized;

    /// <summary>Maximizes the window.</summary>
    public void Maximize() => WindowState = WindowState.Maximized;

    /// <summary>Restores the window to its normal state.</summary>
    public void Restore() => WindowState = WindowState.Normal;

    /// <summary>
    /// Initiates a window drag move using the platform's native mechanism. An element capture ends first,
    /// since the platform move takes the pointer.
    /// Call this from a mouse down handler on a custom title bar element.
    /// </summary>
    public void DragMove()
    {
        EndElementCapture();
        _backend?.BeginDragMove();
    }

    /// <summary>
    /// Initiates a window resize from the specified edge using the platform's native mechanism. An element
    /// capture ends first, since the platform resize takes the pointer.
    /// </summary>
    public void DragResize(ResizeEdge edge)
    {
        EndElementCapture();
        _backend?.BeginDragResize(edge);
    }

    private bool _windowStateFromBackend;

    private void OnWindowStateChanged(WindowState newState)
    {
        if (newState != WindowState.Normal && !_windowStateFromBackend)
        {
            RestoreBounds = new Rect(Position.X, Position.Y, ClientSize.Width, ClientSize.Height);
        }

        if (!_windowStateFromBackend)
            _backend?.SetWindowState(newState);

        // Force the platform to recompute the non-client area when the client area is extended,
        // so the maximized frame compensation is applied/removed.
        if (ExtendClientAreaTitleBarHeight > 0)
            _backend?.SetExtendClientAreaToTitleBar(ExtendClientAreaTitleBarHeight);

        RefreshNativeChromeButtonInset();
        WindowStateChanged?.Invoke(newState);
        RequerySuggested();
    }

    /// <summary>
    /// Called by backend when the window state changes externally (e.g. user drags from maximized, taskbar minimize).
    /// </summary>
    internal void SetWindowStateFromBackend(WindowState state)
    {
        if (state == WindowState) return;

        if (state != WindowState.Normal && WindowState == WindowState.Normal)
        {
            RestoreBounds = new Rect(Position.X, Position.Y, ClientSize.Width, ClientSize.Height);
        }

        _windowStateFromBackend = true;
        try
        {
            SetValue(WindowStateProperty, state);
        }
        finally
        {
            _windowStateFromBackend = false;
        }
    }

    /// <summary>
    /// Gets the current DPI value.
    /// </summary>
    public uint Dpi { get; private set; } = 96;

    /// <summary>
    /// Gets the DPI scale factor relative to 96 DPI.
    /// </summary>
    public double DpiScale => GetValue(DpiScaleProperty);

    /// <summary>
    /// Gets the client size in DIPs.
    /// </summary>
    public Size ClientSize => GetValue(ClientSizeProperty);

    /// <summary>
    /// Gets or sets the window position in screen coordinates (DIPs).
    /// </summary>
    [FluentExcluded("Computed; use MoveTo and the size helpers")]
    public Point Position
    {
        get
        {
            if (_backend == null || Handle == 0)
            {
                return default;
            }

            return _backend.GetPosition();
        }
        set
        {
            if (_backend == null || Handle == 0)
            {
                return;
            }

            _backend.SetPosition(value.X, value.Y);
        }
    }

    /// <summary>
    /// Centers this window on its owner window. No-op if there is no owner.
    /// </summary>
    public void CenterOnOwner()
    {
        if (_backend == null || Handle == 0 || Owner == null)
            return;

        _backend.CenterOnOwner();
    }

    /// <summary>
    /// Moves the window to the specified screen position (DIPs).
    /// </summary>
    public void MoveTo(double leftDip, double topDip)
    {
        if (_backend == null || Handle == 0)
        {
            return;
        }

        _backend.SetPosition(leftDip, topDip);
    }

    /// <summary>
    /// Moves the window so its top-left corner is at the given screen position, in device pixels (origin top-left, Y down).
    /// No-op before the window is shown or where the platform cannot move windows.
    /// </summary>
    public void MoveToScreenPixels(int leftPx, int topPx)
    {
        if (_backend == null || Handle == 0)
        {
            return;
        }

        // DIPs would pick up whichever monitor's scale each side assumed.
        _backend.SetPositionPx(leftPx, topPx);
    }

    /// <summary>
    /// Gets or sets whether layout rounding is enabled.
    /// </summary>
    public bool UseLayoutRounding
    {
        get => GetValue(UseLayoutRoundingProperty);
        set => SetValue(UseLayoutRoundingProperty, value);
    }

    /// <summary>
    /// Gets the focus manager for this window.
    /// </summary>
    public FocusManager FocusManager => field ??= new FocusManager(this);

    internal static readonly MewProperty<bool> ShowAccessKeysProperty =
        MewProperty<bool>.Register<Window>("ShowAccessKeys", false,
            MewPropertyOptions.Inherits | MewPropertyOptions.AffectsRender);

    internal AccessKeyManager AccessKeyManager => field ??= new AccessKeyManager(this);

    internal bool ShowAccessKeys
    {
        get => GetValue(ShowAccessKeysProperty);
        set => SetValue(ShowAccessKeysProperty, value);
    }

    internal void ProcessAccessKeyDown(KeyEventArgs e) => AccessKeyManager.OnKeyDown(e);

    internal void ProcessAccessKeyUp(KeyEventArgs e) => AccessKeyManager.OnKeyUp(e);

    /// <summary>
    /// Gets the graphics factory for rendering.
    /// </summary>
    public IGraphicsFactory GraphicsFactory => Application.IsRunning ? Application.Current.GraphicsFactory : Application.DefaultGraphicsFactory;

    internal IDispatcher? ApplicationDispatcher => Application.IsRunning ? Application.Current.Dispatcher : null;

    #region Events

    /// <summary>
    /// Occurs when the window is loaded and ready.
    /// </summary>
    public event Action? Loaded;

    /// <summary>
    /// Occurs when the window is about to close; set <see cref="ClosingEventArgs.Cancel"/> to true
    /// to prevent it.
    /// </summary>
    public event Action<ClosingEventArgs>? Closing;

    /// <summary>
    /// Occurs when the window is closed.
    /// </summary>
    public event Action? Closed;

    /// <summary>
    /// Occurs when the window is activated.
    /// </summary>
    public event Action? Activated;

    /// <summary>
    /// Occurs when the window is deactivated.
    /// </summary>
    public event Action? Deactivated;

    /// <summary>
    /// Occurs when the client size changes.
    /// </summary>
    public event Action<Size>? ClientSizeChanged;

    /// <summary>
    /// Raised when <see cref="WindowState"/> changes.
    /// </summary>
    public event Action<WindowState>? WindowStateChanged;

    /// <summary>
    /// Occurs when the DPI changes.
    /// </summary>
    public event Action<uint, uint>? DpiChanged;

    /// <summary>
    /// Occurs when the theme changes.
    /// </summary>
    public event Action<Theme, Theme>? ThemeChanged;

    /// <summary>
    /// Occurs when the first frame is rendered.
    /// </summary>
    public event Action? FirstFrameRendered;

    /// <summary>
    /// Occurs after each frame is rendered and handed to the screen.
    /// </summary>
    public event Action? FrameRendered;

    /// <summary>
    /// Gets the rendering statistics from the most recent frame.
    /// </summary>
    public RenderStats LastFrameStats { get; private set; }

    /// <summary>
    /// Occurs before the focused element receives a key press; a handled event is not delivered to
    /// it and the text input the keystroke would produce is dropped.
    /// </summary>
    public event Action<KeyEventArgs>? PreviewKeyDown;

    /// <summary>
    /// Occurs before the focused element receives a key release; a handled event is not delivered
    /// to it.
    /// </summary>
    public event Action<KeyEventArgs>? PreviewKeyUp;

    /// <summary>
    /// Occurs before the element under the pointer, or the one holding the capture, receives a mouse
    /// button press; a handled event is not delivered to it and moves no focus.
    /// </summary>
    /// <remarks>
    /// Popups the press dismisses are already closed, and a press spent on closing one arrives handled.
    /// <see cref="MouseEventArgs.OriginalSource"/> is the element the press is for.
    /// </remarks>
    public event Action<MouseEventArgs>? PreviewMouseDown;

    /// <summary>
    /// Occurs before the element under the pointer, or the one holding the capture, receives a mouse
    /// button release; a handled event is not delivered to it.
    /// </summary>
    public event Action<MouseEventArgs>? PreviewMouseUp;

    /// <summary>
    /// Occurs before the focused element receives text input; a handled event is not delivered to
    /// it.
    /// </summary>
    public event Action<TextInputEventArgs>? PreviewTextInput;

    /// <summary>
    /// Occurs before the focused element receives the start of an IME composition; a handled event
    /// is not delivered to it.
    /// </summary>
    public event Action<TextCompositionEventArgs>? PreviewTextCompositionStart;

    /// <summary>
    /// Occurs before the focused element receives an IME composition update; a handled event is not
    /// delivered to it.
    /// </summary>
    public event Action<TextCompositionEventArgs>? PreviewTextCompositionUpdate;

    /// <summary>
    /// Occurs before the focused element receives the end of an IME composition; a handled event is
    /// not delivered to it.
    /// </summary>
    public event Action<TextCompositionEventArgs>? PreviewTextCompositionEnd;

    /// <summary>
    /// Raised before the framework processes a native platform message; set
    /// <see cref="NativeMessageEventArgs.Handled"/> to suppress default processing.
    /// </summary>
    /// <remarks>
    /// Cast the argument to the platform-specific subclass to access raw message data.
    /// </remarks>
    [FluentExcluded("Low-level platform interop event")]
    public event Action<NativeMessageEventArgs>? NativeMessage;

    #endregion

    internal bool HasNativeMessageHandler => NativeMessage is not null;

    internal bool RaiseNativeMessage(NativeMessageEventArgs args)
    {
        NativeMessage?.Invoke(args);
        return args.Handled;
    }

    internal void RaisePreviewKeyDown(KeyEventArgs e)
    {
        e.OriginalSource ??= WindowInputRouter.ResolveKeyRoutingStart(this);
        PreviewKeyDown?.Invoke(e);
    }

    internal void RaisePreviewKeyUp(KeyEventArgs e)
    {
        e.OriginalSource ??= WindowInputRouter.ResolveKeyRoutingStart(this);
        PreviewKeyUp?.Invoke(e);
    }

    internal void RaisePreviewMouseDown(MouseEventArgs e) => PreviewMouseDown?.Invoke(e);

    internal void RaisePreviewMouseUp(MouseEventArgs e) => PreviewMouseUp?.Invoke(e);

    internal void RaisePreviewTextInput(TextInputEventArgs e) => PreviewTextInput?.Invoke(e);

    internal void RaisePreviewTextCompositionStart(TextCompositionEventArgs e) => PreviewTextCompositionStart?.Invoke(e);

    internal void RaisePreviewTextCompositionUpdate(TextCompositionEventArgs e) => PreviewTextCompositionUpdate?.Invoke(e);

    internal void RaisePreviewTextCompositionEnd(TextCompositionEventArgs e) => PreviewTextCompositionEnd?.Invoke(e);

    internal void RaiseActivated() => Activated?.Invoke();

    internal void RaiseDeactivated()
    {
        // Close non-stays-open popups (ContextMenu, ComboBox dropdown, ToolTip, etc.)
        _popupManager.RequestClosePopups(PopupCloseRequest.Explicit());

        Deactivated?.Invoke();
    }

    /// <summary>
    /// Called by the backend when this window is a popup surface and its platform dismiss watch
    /// (mouse capture / pointer grab / event monitor) saw a press outside the popup.
    /// </summary>
    internal virtual void OnPopupSurfaceOutsidePress() { }

    /// <summary>
    /// Called by the backend when this popup surface lost its dismiss watch to another window.
    /// Returns true when the new holder is a related popup surface (submenu chain) and the loss
    /// must not dismiss.
    /// </summary>
    internal virtual bool OnPopupSurfaceWatchTransfer(nint newHolderHandle) => false;

    /// <summary>
    /// Whether pointer input intercepted by this popup surface's dismiss watch (a press or a move) may
    /// be handed to the window with the given native handle to act there normally: the owner window or a
    /// sibling popup surface of the same owner. This is the popup input domain membership test, so the
    /// owner and the active popup chain behave as one input surface. Presses over unrelated windows
    /// light-dismiss instead; moves over them are ignored.
    /// </summary>
    internal virtual bool IsPopupInputForwardTarget(nint windowHandle) => false;

    /// <summary>
    /// Arms the platform dismiss watch (the platform mouse capture) for a popup surface without routing input
    /// to a captured element, and keeps it armed across later captures until the surface is dismissed.
    /// No-op when the backend is absent.
    /// </summary>
    internal void RecapturePopupSurface()
    {
        if (_backend == null)
        {
            return;
        }

        var watches = _armedWatches ??= new List<Window>();
        watches.Remove(this);
        watches.Add(this);
        AcquireOsCapture();
    }

    /// <summary>
    /// Shows the window.
    /// </summary>
    /// <param name="owner">Optional owner window for <see cref="WindowStartupLocation.CenterOwner"/> positioning.</param>
    public void Show(Window? owner = null)
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            throw new InvalidOperationException("Cannot show a closed window.");
        }

        if (owner != null)
        {
            Owner = owner;
            owner.RegisterOwnedChild(this);
        }

        // Before the backend exists, so OnBuild-set specs (WindowSize, transparency) apply to
        // surface creation.
        RunBuildHookBeforeShow();

        EnsureBackend();
        Application.Current.RegisterWindow(this);

        // Elements built before Run resolved a provisional startup theme; the running application's theme is the decided one.
        ReconcileTreeTheme(Application.Current.Theme);

        if (_lifetimeState == WindowLifetimeState.Shown)
        {
            return;
        }

        ResolveStartupPosition();
        _backend!.EnsureTheme(Theme.IsDark);

        // Unified display sequence, identical on every backend:
        //   1) CreateSurface   create hidden, Handle/DPI valid
        //   2) PerformLayout   confirm size (unconditional, so step 4 always sees a laid-out tree even
        //                      when step 3 defers Loaded)
        //   3) RaiseLoaded     lay out -> Loaded handlers -> lay out again (flush deferred changes)
        //   4) PresentSurface  paint the hidden window, then reveal it (no flash; Loaded changes are in
        //                      the first on-screen frame)
        _backend!.CreateSurface();
        OnSurfaceCreated();
        PerformLayout();
        RaiseLoadedIfReady();
        _backend!.PresentSurface();

        // Re-apply after reveal for platforms (macOS) where window chrome appearance
        // may reset when the window is first ordered on screen.
        _backend!.EnsureTheme(Theme.IsDark);
        _lifetimeState = WindowLifetimeState.Shown;
    }

    // Raises Loaded once, and only after the application's dispatcher is ready. A window shown before
    // the dispatcher exists subscribes and raises later; its first paint then precedes Loaded (fallback).
    private void RaiseLoadedIfReady()
    {
        if (_loadedRaised || !Application.IsRunning)
        {
            return;
        }

        if (Application.Current.Dispatcher != null)
        {
            RaiseLoaded();
        }
        else
        {
            SubscribeToDispatcherChanged();
        }
    }

    /// <summary>
    /// Hides the window.
    /// </summary>
    public void Hide()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            return;
        }

        if (_backend == null)
        {
            return;
        }

        if (_lifetimeState == WindowLifetimeState.Hidden)
        {
            return;
        }

        _backend.Hide();
        _lifetimeState = WindowLifetimeState.Hidden;

        // The platform does not take these down when the window is hidden while inactive; a hidden window has
        // no pointer over it and nothing to anchor a popup to.
        CloseAllPopups();
        ReleaseMouseCapture();
        ClearMouseOverState();
    }

    // Async close state: result observed by CloseAsync, plus the deferral round flags.
    private TaskCompletionSource<bool>? _pendingCloseResult;
    private bool _closeApproved;
    private bool _closeDecisionPending;

    /// <summary>Whether a <see cref="Closing"/> handler deferred the close and has not decided yet.</summary>
    internal bool IsCloseDecisionPending => _closeDecisionPending;

    /// <summary>
    /// Closes the window.
    /// </summary>
    public void Close()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
            return;

        if (_backend == null)
        {
            if (!RequestClose())
                return;
            RaiseClosed();
            return;
        }

        _backend.Close();
    }

    /// <summary>
    /// Requests a close and completes with <see langword="true"/> when the window closed,
    /// or <see langword="false"/> when a <see cref="Closing"/> handler cancelled it.
    /// </summary>
    public Task<bool> CloseAsync()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
            return Task.FromResult(true);

        _pendingCloseResult ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = _pendingCloseResult.Task;
        Close();
        return task;
    }

    /// <summary>
    /// Raises the <see cref="Closing"/> event and returns true if close is allowed, false if cancelled
    /// or still pending on a deferral. Does not call <see cref="RaiseClosed"/> - the caller is
    /// responsible for proceeding with close.
    /// </summary>
    internal bool RequestClose()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
            return true;

        if (_closeApproved)
        {
            // A deferred Closing round already allowed this close; don't raise Closing again.
            _closeApproved = false;
            return ReleaseWorkerBeforeClose();
        }

        if (_closeDecisionPending)
        {
            // A deferred Closing decision is in flight; this request joins it.
            return false;
        }

        if (Closing == null)
            return ReleaseWorkerBeforeClose();

        var args = new ClosingEventArgs();
        Closing.Invoke(args);

        if (args.IsDecisionPending)
        {
            _closeDecisionPending = true;
            args.AttachDecisionResolved(() => ResolveCloseDecision(args));
            return false;
        }

        if (args.Cancel)
        {
            CompletePendingCloseResult(false);
            return false;
        }

        return ReleaseWorkerBeforeClose();
    }

    private void ResolveCloseDecision(ClosingEventArgs args)
    {
        _closeDecisionPending = false;

        // The window can be destroyed externally while the decision was pending.
        if (_lifetimeState == WindowLifetimeState.Closed)
            return;

        if (args.Cancel)
        {
            CompletePendingCloseResult(false);
        }
        else
        {
            _closeApproved = true;
            Close();
        }
    }

    private void CompletePendingCloseResult(bool closed)
    {
        var pending = _pendingCloseResult;
        _pendingCloseResult = null;
        pending?.TrySetResult(closed);
    }

    /// <summary>
    /// Attempts to activate the window (bring to front / focus), platform dependent.
    /// </summary>
    public void Activate()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            return;
        }

        if (_backend == null || Handle == 0)
        {
            return;
        }

        _backend.Activate();
    }

    /// <summary>
    /// Shows the window as a modal dialog and completes when the dialog is closed.
    /// </summary>
    /// <param name="owner">Optional owner window to disable while the dialog is open.</param>
    public Task ShowDialogAsync(Window? owner = null)
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            throw new InvalidOperationException("Cannot show a closed window.");
        }

        owner ??= ResolveDefaultOwner();

        if (owner != null && ReferenceEquals(owner, this))
        {
            throw new ArgumentException("Owner cannot be the dialog itself.", nameof(owner));
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnClosed()
        {
            Closed -= OnClosed;
            EndModal(owner);
            tcs.TrySetResult();
        }

        Closed += OnClosed;

        try
        {
            BeginModal(owner);
        }
        catch (Exception ex)
        {
            Closed -= OnClosed;
            EndModal(owner);
            tcs.TrySetException(ex);
        }

        return tcs.Task;
    }

    /// <summary>
    /// Shows the window as a modal dialog and blocks the caller until it is closed, running a nested
    /// message loop so input, rendering, timers, and animation stay responsive. Requires a running
    /// application loop and must be called on the UI thread; otherwise use <see cref="ShowDialogAsync"/>.
    /// </summary>
    /// <param name="owner">Optional owner window to disable while the dialog is open.</param>
    public void ShowDialog(Window? owner = null)
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            throw new InvalidOperationException("Cannot show a closed window.");
        }

        if (!Application.IsRunning)
        {
            throw new InvalidOperationException("ShowDialog requires a running application loop. Use Application.Run, or call ShowDialogAsync.");
        }

        owner ??= ResolveDefaultOwner();

        if (owner != null && ReferenceEquals(owner, this))
        {
            throw new ArgumentException("Owner cannot be the dialog itself.", nameof(owner));
        }

        // Release modal state from the Closed event, which fires before the native window is destroyed, so the
        // owner is re-enabled/activated *before* destruction. Doing it after the loop (post-destroy) makes Win32
        // hand the foreground elsewhere for a frame, flickering the top-level window. The finally is an
        // idempotent safety net for early loop exit (e.g. Application.Shutdown before the dialog closed).
        bool modalEnded = false;
        void EndModalOnce()
        {
            if (modalEnded)
            {
                return;
            }
            modalEnded = true;
            Closed -= OnClosed;
            EndModal(owner);
        }
        void OnClosed() => EndModalOnce();

        Closed += OnClosed;

        try
        {
            BeginModal(owner);
            Application.Current.PlatformHost.RunNestedLoop(() => _lifetimeState != WindowLifetimeState.Closed);
        }
        finally
        {
            EndModalOnce();
        }
    }

    /// <summary>
    /// Host a modal dialog in its own OS window instead of the owner surface; a platform with a
    /// single surface sets it false and the dialog renders inside its owner.
    /// </summary>
    internal static bool PreferNativeDialogWindows = true;

    private InSurfaceDialogHost? _inSurfaceHost;

    /// <summary>The modal dialog living in this window's surface, if one is open.</summary>
    internal Window? ActiveInSurfaceDialog { get; private set; }

    /// <summary>
    /// Applies modal state and shows the window: marks it as a dialog, disables and parents to the owner,
    /// inherits the owner icon, then shows and activates. Shared by <see cref="ShowDialog"/> and <see cref="ShowDialogAsync"/>.
    /// </summary>
    private void BeginModal(Window? owner)
    {
        _isDialogWindow = true;

        // A single-surface host has one window to live in, so a dialog opened without an owner
        // still has somewhere to go; the active-window search finds nothing while the page is
        // unfocused, and failing over to a native window is not an option there.
        if (!PreferNativeDialogWindows)
        {
            owner ??= ResolveSingleSurfaceOwner();
        }

        if (owner != null)
        {
            owner.AcquireModalDisable();
            owner.RegisterModalChild(this);
        }

        if (owner != null && Icon == null && owner.Icon != null)
            Icon = owner.Icon;
        if (!PreferNativeDialogWindows && owner != null)
        {
            ShowInSurface(owner);
            return;
        }

        Show(owner);
        Activate();
    }

    // The dialog never gets a backend here, which is also what lets Close take the backend-less
    // path and raise Closed so an awaiting caller resumes.
    private void ShowInSurface(Window owner)
    {
        Owner = owner;
        owner.RegisterOwnedChild(this);
        RunBuildHookBeforeShow();
        Application.Current.RegisterWindow(this);
        ReconcileTreeTheme(Application.Current.Theme);
        if (Content is not UIElement content)
        {
            return;
        }

        _inSurfaceHost = new InSurfaceDialogHost(this, content, owner);
        owner.OverlayLayer.Add(_inSurfaceHost);
        // Started after the host is attached so the chrome plays its entrance instead of landing.
        _inSurfaceHost.PlayEntrance();
        _inSurfaceHost.RefreshActiveBorder();
        _lifetimeState = WindowLifetimeState.Shown;
        owner.ActiveInSurfaceDialog = this;
        owner._inSurfaceHost?.RefreshActiveBorder();
        Closed += RemoveInSurfaceHost;

        // The dialog shares its owner's focus manager, so keys would keep going to whatever the
        // owner had focused; moving focus inside is what makes the dialog answer them.
        if (Input.FocusManager.FindFirstFocusable(content) is UIElement first)
        {
            owner.FocusManager.SetFocus(first);
        }

        owner.Invalidate();
    }

    private Window? ResolveSingleSurfaceOwner()
    {
        if (!Application.IsRunning)
        {
            return null;
        }

        var windows = Application.Current.AllWindows;
        for (int i = 0; i < windows.Count; i++)
        {
            if (!ReferenceEquals(windows[i], this))
            {
                return windows[i];
            }
        }

        return null;
    }

    private void RemoveInSurfaceHost()
    {
        Closed -= RemoveInSurfaceHost;
        if (_inSurfaceHost == null)
        {
            return;
        }

        if (Owner != null && ReferenceEquals(Owner.ActiveInSurfaceDialog, this))
        {
            Owner.ActiveInSurfaceDialog = null;
            Owner._inSurfaceHost?.RefreshActiveBorder();
        }

        // The dialog is closed as far as its caller is concerned; the host only stays on screen long
        // enough to fade, and takes no input while it does.
        var host = _inSurfaceHost;
        var owner = Owner;
        _inSurfaceHost = null;
        host.FadeOutAndRemove(() =>
        {
            host.Detach();
            owner?.OverlayLayer.Remove(host);
            owner?.Invalidate();
        });
        owner?.Invalidate();
    }

    /// <summary>
    /// Releases modal state acquired by <see cref="BeginModal"/>: re-enables the owner, unregisters this dialog,
    /// and reactivates the next topmost modal (or the owner). Safe to call even when setup failed partway.
    /// </summary>
    private void EndModal(Window? owner)
    {
        if (owner == null)
        {
            return;
        }

        owner.ReleaseModalDisable();
        owner.UnregisterModalChild(this);
        if (owner._lifetimeState != WindowLifetimeState.Closed)
        {
            var target = owner.GetTopModalChild() ?? owner;
            target.Activate();
        }
    }

    private void RegisterModalChild(Window child)
    {
        if (child == null || ReferenceEquals(child, this))
        {
            return;
        }

        if (_modalChildren.Contains(child))
        {
            return;
        }

        _modalChildren.Add(child);
    }

    private void UnregisterModalChild(Window child)
    {
        _modalChildren.Remove(child);
    }

    private Window? ResolveDefaultOwner()
    {
        if (!Application.IsRunning)
        {
            return null;
        }

        var windows = Application.Current.AllWindows;
        for (int i = 0; i < windows.Count; i++)
        {
            var w = windows[i];
            if (!ReferenceEquals(w, this) && w.IsActive)
            {
                return w;
            }
        }

        for (int i = 0; i < windows.Count; i++)
        {
            var w = windows[i];
            if (!ReferenceEquals(w, this) && w.Handle != 0)
            {
                return w;
            }
        }

        return null;
    }

    private void RegisterOwnedChild(Window child)
    {
        if (child == null || ReferenceEquals(child, this))
        {
            return;
        }

        if (_ownedChildren.Contains(child))
        {
            return;
        }

        _ownedChildren.Add(child);
    }

    private void UnregisterOwnedChild(Window child)
    {
        _ownedChildren.Remove(child);
    }

    internal Window? GetTopModalChild()
    {
        Window? current = this;
        Window? result = null;

        while (current != null)
        {
            Window? next = null;
            for (int i = current._modalChildren.Count - 1; i >= 0; i--)
            {
                var child = current._modalChildren[i];
                if (child != null && child._lifetimeState != WindowLifetimeState.Closed)
                {
                    next = child;
                    break;
                }
            }

            if (next == null)
            {
                break;
            }

            result = next;
            current = next;
        }

        return result;
    }

    /// <summary>
    /// Whether input to this surface belongs to <paramref name="modal"/>: the modal window itself,
    /// or a popup/overlay it owns. Platforms without an OS-level disabled window emulate modality by
    /// dropping input aimed elsewhere, and a menu the modal opened is a surface of the modal, not a
    /// window competing with it.
    /// </summary>
    internal bool IsInModalScope(Window modal)
    {
        for (Window? current = this; current != null; current = current.Owner)
        {
            if (ReferenceEquals(current, modal))
            {
                return true;
            }
            if (!current.IsNonActivatingSurface)
            {
                break;
            }
        }
        return false;
    }

    internal void NotifyInputWhenDisabled()
    {
        var child = GetTopModalChild();
        child?.Activate();
    }

    // Internal so platform services showing a native dialog can make it modal by disabling the owner
    // window for the dialog's duration, which is what an owned native dialog does.
    internal void AcquireModalDisable()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            return;
        }

        _modalDisableCount++;
        if (_modalDisableCount == 1)
        {
            // A disabled window receives no release, so an element capture would outlive the modal.
            EndElementCapture();
            _backend?.SetEnabled(false);
        }
    }

    internal void ReleaseModalDisable()
    {
        if (_modalDisableCount <= 0)
        {
            return;
        }

        _modalDisableCount--;
        if (_modalDisableCount == 0 && _backend != null)
        {
            _backend.SetEnabled(true);
        }
    }

    private void EnsureBackend()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            throw new InvalidOperationException("The window is closed.");
        }

        if (_backend != null)
        {
            return;
        }

        if (!Application.IsRunning)
        {
            throw new InvalidOperationException("Application is not running. Call Application.Run() first.");
        }

        _backend = Application.Current.PlatformHost.CreateWindowBackend(this);
        _backend.SetResizable(WindowSize.IsResizable);
        if (ExtendClientAreaTitleBarHeight > 0)
            _backend.SetExtendClientAreaToTitleBar(ExtendClientAreaTitleBarHeight);
    }

    /// <summary>Where the element was last drawn on this window's surface, or its layout box when the scene has no place for it.</summary>
    private Rect SurfaceBoundsOf(UIElement element)
    {
        if (_renderScene?.FindNode(element) is Rendering.Retained.VisualNode node && !node.SurfaceBounds.IsEmpty)
        {
            return node.SurfaceBounds;
        }
        else
        {
            return element.Bounds;
        }
    }

    /// <summary>
    /// Queues <paramref name="element"/> for visual-state reconciliation at the next layout pass.
    /// Called by <see cref="UIElement.InvalidateVisualState"/>.
    /// </summary>
    internal void RegisterVisualStateDirty(UIElement element)
    {
        // Registrations while UpdateVisualStates is running are allowed: its indexed loop
        // re-reads Count, so entries appended mid-pass (e.g. a resolve dirtying a named part)
        // are reconciled in the same pass.
        _visualStateDirtyList.Add(element);
    }

    /// <summary>
    /// Reconciles visual states for all elements that called <see cref="UIElement.InvalidateVisualState"/>
    /// since the last update. Offscreen elements snap (no animation); onscreen elements animate.
    /// </summary>
    public void UpdateVisualStates()
    {
        if (_visualStateDirtyList.Count == 0)
        {
            return;
        }

        const int MAX_REQUEUES = 8;
        var viewport = new Rect(ClientSize);
        int queued = _visualStateDirtyList.Count;
        _visualStateRequeues?.Clear();

        for (int i = 0; i < _visualStateDirtyList.Count || TakeLastLooks(); i++)
        {
            var element = _visualStateDirtyList[i];

            // Skip elements that left before the update; the flag of one that entered another window is that window's.
            if (element.FindVisualRoot() != this)
            {
                continue;
            }

            // Added while the update runs. Triggers that keep changing each other's conditions add an element without
            // end, so it stays in the state it has by then until something else changes it.
            if (i >= queued)
            {
                _visualStateRequeues ??= new(ReferenceEqualityComparer.Instance);
                _visualStateRequeues.TryGetValue(element, out int requeues);
                _visualStateRequeues[element] = requeues + 1;
                if (requeues == MAX_REQUEUES)
                {
                    // Still marked, so nothing adds it until the others are through and it is looked at once more.
                    (_visualStateLastLooks ??= new()).Add(element);
                    continue;
                }
                else if (requeues > MAX_REQUEUES + 1)
                {
                    element.ClearVisualStateDirty();
                    LogUnsettledVisualState(element, requeues);
                    continue;
                }
            }

            element.ClearVisualStateDirty();

            // Offscreen: snap to avoid wasting animations on invisible pixels. The scene's surface box says where
            // an element under a transform is drawn; its layout box stands in until the scene has placed it.
            bool onscreen = element.SkipViewportCull || viewport.IntersectsWith(SurfaceBoundsOf(element));
            element.ResolveVisualStateInternal(snap: !onscreen);
        }

        _visualStateDirtyList.Clear();
        _visualStateRequeues?.Clear();
    }

    /// <summary>Queues the elements that reached the limit again; returns whether there were any.</summary>
    private bool TakeLastLooks()
    {
        if (_visualStateLastLooks == null || _visualStateLastLooks.Count == 0)
        {
            return false;
        }

        _visualStateDirtyList.AddRange(_visualStateLastLooks);
        _visualStateLastLooks.Clear();
        return true;
    }

    [Conditional("DEBUG")]
    private static void LogUnsettledVisualState(UIElement element, int requeues)
        => Debug.WriteLine(
            $"[MewUI] the visual state of {element.GetType().Name} did not settle after {requeues} more rounds of one update; its triggers keep changing a property they compare.");

    /// <summary>
    /// Runs the update pass for the window content: reconciles queued visual-state
    /// invalidations, then performs measure/arrange when layout is dirty.
    /// </summary>
    public void PerformLayout()
    {
        if (Handle == 0)
        {
            return;
        }

        if (_updatePassDepth > 0)
        {
            // Synchronous re-entry: a platform can report the applied size from inside the resize call
            // while a pass is running, and its handler calls back into PerformLayout. The size is
            // already recorded; signal the outer pass to re-converge instead of nesting a layout.
            _updateGeneration++;
            return;
        }

        _updatePassDepth++;
        try
        {
            PerformLayoutCore();
            CompleteUpdatePass();
        }
        finally
        {
            _updatePassDepth--;
            _arrangeRequests.Clear();
            _arrangeRequestsRetried.Clear();
        }
    }

    /// <summary>
    /// How many update passes this window completed. An element that entered since the last one has no shown look yet.
    /// </summary>
    internal uint CompletedPassCount { get; private set; }

    private void CompleteUpdatePass()
    {
        uint ended = CompletedPassCount++;

        // Overlay layout runs last, so an element it added may still wait for its first state, which the next pass gives.
        for (int i = 0; i < _visualStateDirtyList.Count; i++)
        {
            var element = _visualStateDirtyList[i];
            if (element.HoldsTransitionsSince(this, ended))
            {
                UIElement.HoldTransitionsUnder(element);
            }
        }
    }

    private void PerformLayoutCore()
    {
        bool profiling = DevToolsGate.IsSupported && PerformanceProfiler.Instance.IsEnabled;
        long layoutStart = profiling ? Stopwatch.GetTimestamp() : 0;
        long measureTicks = 0;
        long arrangeTicks = 0;
        bool measureRan = false;
        bool arrangeRan = false;
        using var layoutScope = profiling ? ProfilerMarkers.WindowLayout.Auto() : default;

        // Reconcile queued visual-state invalidations before layout reads state-dependent
        // properties (e.g. a style trigger may adjust size/padding based on IsEnabled).
        using (profiling ? ProfilerMarkers.VisualStateUpdate.Auto() : default)
        {
            UpdateVisualStates();
        }

        // Window is the visual root - it has no Parent, so OnVisualRootChanged never fires.
        // Resolve its style here before reading layout-affecting properties like Padding.
        using (profiling ? ProfilerMarkers.StyleResolve.Auto() : default)
        {
            EnsureStyleResolved();
        }

        // Window bypasses MeasureOverride, so the template lifecycle runs here.
        ApplyTemplate();

        var visualRoot = EffectiveVisualRoot;
        if (visualRoot == null)
        {
            return;
        }

        var padding = Padding;
        var mode = WindowSize.Mode;

        // For FitContent modes, measure content with per-axis constraints first (max on fit axes,
        // the spec'd size on fixed axes), then resize the window to the content's desired size.
        if (mode is WindowSizeMode.FitContentWidth or WindowSizeMode.FitContentHeight or WindowSizeMode.FitContentSize)
        {
            var spec = WindowSize;
            var measureWidth = (mode is WindowSizeMode.FitContentWidth or WindowSizeMode.FitContentSize
                ? spec.MaxWidth
                : spec.Width) - padding.HorizontalThickness;
            var measureHeight = (mode is WindowSizeMode.FitContentHeight or WindowSizeMode.FitContentSize
                ? spec.MaxHeight
                : spec.Height) - padding.VerticalThickness;

            long measureStart = profiling ? Stopwatch.GetTimestamp() : 0;
            using (profiling ? ProfilerMarkers.ContentMeasure.Auto() : default)
            {
                visualRoot.Measure(new Size(Math.Max(0, measureWidth), Math.Max(0, measureHeight)));
            }
            if (profiling)
            {
                measureTicks += Stopwatch.GetTimestamp() - measureStart;
            }
            measureRan = true;

            var desired = visualRoot.DesiredSize;
            var fitWidth = mode is WindowSizeMode.FitContentWidth or WindowSizeMode.FitContentSize
                ? Math.Min(desired.Width + padding.HorizontalThickness, spec.MaxWidth)
                : spec.Width;
            var fitHeight = mode is WindowSizeMode.FitContentHeight or WindowSizeMode.FitContentSize
                ? Math.Min(desired.Height + padding.VerticalThickness, spec.MaxHeight)
                : spec.Height;

            // A zero-size client cannot back a render surface; keep at least one pixel per axis.
            fitWidth = Math.Max(fitWidth, 1);
            fitHeight = Math.Max(fitHeight, 1);

            // Snap to pixel boundaries to avoid fractional DIP sizes that cause
            // mismatches between the view backing size and the rendering surface.
            double dpiScale = DpiScale;
            if (dpiScale > 0)
            {
                fitWidth = Math.Ceiling(fitWidth * dpiScale) / dpiScale;
                fitHeight = Math.Ceiling(fitHeight * dpiScale) / dpiScale;
            }

            // Submit only when the target changes, and accept whatever client size the platform
            // applies - possibly clamped to an OS minimum. The fit contract is
            // max(content, OS minimum); a clamped result is never re-fought.
            var target = new Size(fitWidth, fitHeight);
            if (!_hasRequestedClientSize || target != _requestedClientSize || Dpi != _requestedClientSizeDpi)
            {
                _hasRequestedClientSize = true;
                _requestedClientSize = target;
                _requestedClientSizeDpi = Dpi;
                _backend?.SetClientSize(target.Width, target.Height);
            }
        }

        var clientSize = ClientSize;

        // Cheap per-paint path: nothing arrived since the last completed pass and the inputs are
        // unchanged, so measure/arrange would be a no-op tree walk.
        if (clientSize == _lastLayoutClientSizeDip &&
            padding == _lastLayoutPadding &&
            visualRoot == _lastLayoutContent &&
            _hostedPortalOrigin == _lastLayoutPortalOrigin &&
            _updateGeneration == _layoutCompletedGeneration)
        {
            if (profiling)
            {
                _lastLayoutPerformanceStats = new LayoutPerformanceStats(
                    FrameTimingBuilder.ToMilliseconds(Stopwatch.GetTimestamp() - layoutStart),
                    FrameTimingBuilder.ToMilliseconds(measureTicks),
                    FrameTimingBuilder.ToMilliseconds(arrangeTicks),
                    layoutRan: false,
                    measureRan,
                    arrangeRan);
            }
            return;
        }

        const int maxPasses = 8;
        bool converged = false;
        ulong cleanGeneration = 0;
        // Populated only in the final rounds of a run that is failing to settle, so a non-convergence
        // report can show which elements keep re-invalidating across passes rather than a lone final
        // snapshot. A layout that converges in the usual one or two passes never allocates this.
        List<string>? passDiagnostics = null;

        for (int pass = 0; pass < maxPasses; pass++)
        {
            // Re-read per round: a synchronous size report in the previous round may have recorded a
            // new applied client size, and a mid-round style change may have altered Padding.
            clientSize = ClientSize;
            padding = Padding;
            var contentSize = clientSize.Deflate(padding);
            if (_hostedPortalRoot != null)
                contentSize = new Size(contentSize.Width / _hostedPortalScale, contentSize.Height / _hostedPortalScale);

            ulong generationBefore = _updateGeneration;

            long measureStart = profiling ? Stopwatch.GetTimestamp() : 0;
            using (profiling ? ProfilerMarkers.ContentMeasure.Auto() : default)
            {
                // A clean tree under an unchanged constraint returns immediately; no dirty gate needed.
                visualRoot.Measure(contentSize);
            }
            if (profiling)
            {
                measureTicks += Stopwatch.GetTimestamp() - measureStart;
            }
            measureRan = true;

            long arrangeStart = profiling ? Stopwatch.GetTimestamp() : 0;
            using (profiling ? ProfilerMarkers.ContentArrange.Auto() : default)
            {
                // A hosted portal subtree is arranged at the owner's coordinates (HostedPortalOrigin);
                // for regular windows the origin is zero and this is the plain client rect.
                IsArrangingContent = true;
                try
                {
                    visualRoot.Arrange(new Rect(
                        padding.Left + _hostedPortalOrigin.X,
                        padding.Top + _hostedPortalOrigin.Y,
                        contentSize.Width,
                        contentSize.Height));
                }
                finally
                {
                    IsArrangingContent = false;
                }
            }

            if (SettleArrangeRequests())
            {
                _updateGeneration++;
            }
            if (profiling)
            {
                arrangeTicks += Stopwatch.GetTimestamp() - arrangeStart;
            }
            arrangeRan = true;

            if (_updateGeneration == generationBefore)
            {
                converged = true;
                cleanGeneration = generationBefore;
                break;
            }

            if (pass >= maxPasses - 2)
            {
                (passDiagnostics ??= new List<string>()).Add(
                    $"pass {pass}: {DescribeDirtyElements(visualRoot)}");
            }

            // Consume visual-state invalidations that arrived mid-round before the next round
            // reads state-dependent properties.
            UpdateVisualStates();
        }

        _lastLayoutClientSizeDip = clientSize;
        _lastLayoutPadding = padding;
        _lastLayoutContent = visualRoot;
        _lastLayoutPortalOrigin = _hostedPortalOrigin;

        using (profiling ? ProfilerMarkers.OverlayLayout.Auto() : default)
        {
            LayoutAdorners();
            LayoutPopups();
            OverlayLayer.Layout(clientSize);
        }

        if (_backdropElements.Count > 0)
        {
            RefreshElementBackdrop();
        }

        if (converged && _updateGeneration == cleanGeneration)
        {
            _layoutCompletedGeneration = _updateGeneration;
        }
        else
        {
            // Unsettled: the pass budget ran out, or overlay layout invalidated again. Hand the
            // dispatcher exactly one continuation; chaining passes from inside is what spun.
            if (!converged)
            {
                LogNonConvergedLayout(visualRoot, passDiagnostics);
            }

            PostUpdatePass();
        }

        if (profiling)
        {
            _lastLayoutPerformanceStats = new LayoutPerformanceStats(
                FrameTimingBuilder.ToMilliseconds(Stopwatch.GetTimestamp() - layoutStart),
                FrameTimingBuilder.ToMilliseconds(measureTicks),
                FrameTimingBuilder.ToMilliseconds(arrangeTicks),
                layoutRan: true,
                measureRan,
                arrangeRan);
        }
    }

    private void LayoutAdorners()
    {
        if (_adorners.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _adorners.Count; i++)
        {
            var adorned = _adorners[i].Adorned;
            var adorner = _adorners[i].Element;

            if (!adorner.IsVisible || !IsShownHere(adorned))
            {
                continue;
            }

            // MewUI bounds are in window coordinates, so we can arrange directly.
            // Window is the root element and is never arranged by a parent, so its Bounds
            // stays at (0,0,0,0). Use the client size rect when the adorned element is this window.
            var bounds = ReferenceEquals(adorned, this)
                ? new Rect(0, 0, ClientSize.Width, ClientSize.Height)
                : adorned.GetBoundsInRoot();
            adorner.Measure(new Size(bounds.Width, bounds.Height));
            adorner.Arrange(bounds);
        }
    }

    /// <summary>Whether an adorned element is in this window and shown; its adorners are shown only with it.</summary>
    private bool IsShownHere(UIElement adorned)
    {
        for (Element? current = adorned; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, this))
            {
                return true;
            }

            if (current is UIElement element && !element.IsVisible)
            {
                return false;
            }
        }

        return false;
    }

    private void LayoutPopups()
    {
        _popupManager.LayoutDirtyPopups();
    }

    // Diagnostic only - runs when the convergence loop exhausts its pass budget. Dirty flags are
    // not a convergence criterion (overlay chrome and hidden elements stay legitimately dirty).
    [Conditional("DEBUG")]
    private static void LogNonConvergedLayout(Element root, List<string>? passDiagnostics)
    {
        Debug.WriteLine("[MewUI] layout did not converge within the pass budget");
        if (passDiagnostics != null)
        {
            foreach (var pass in passDiagnostics)
            {
                Debug.WriteLine($"[MewUI]   {pass}");
            }
        }

        Debug.WriteLine($"[MewUI]   still dirty: {DescribeDirtyElements(root)}");
    }

    // Lists the still-dirty elements with their ancestor path so a non-convergence report identifies
    // the re-invalidating subtree. Bounded so a large thrashing tree stays readable.
    private static string DescribeDirtyElements(Element root)
    {
        var builder = new StringBuilder();
        int count = 0;
        VisualTree.Visit(root, e =>
        {
            if (count >= 12 || (!e.IsMeasureDirty && !e.IsArrangeDirty))
            {
                return;
            }

            if (count > 0)
            {
                builder.Append("; ");
            }

            builder.Append(DescribeElementPath(e));
            if (e.IsMeasureDirty && e.IsArrangeDirty)
            {
                builder.Append(" (measure,arrange)");
            }
            else if (e.IsMeasureDirty)
            {
                builder.Append(" (measure)");
            }
            else
            {
                builder.Append(" (arrange)");
            }

            count++;
        });

        return count == 0 ? "none" : builder.ToString();
    }

    private static string DescribeElementPath(Element element)
    {
        var builder = new StringBuilder(element.GetType().Name);
        int depth = 0;
        for (Element? parent = element.Parent; parent != null && depth < 4; parent = parent.Parent, depth++)
        {
            builder.Append('<').Append(parent.GetType().Name);
        }

        return builder.ToString();
    }

    public void Invalidate() => RequestRender();

    /// <summary>
    /// Invalidates the window's visuals so the next frame repaints them.
    /// </summary>
    public override void InvalidateVisual() => RequestRender();

    internal override void NotifyDescendantRenderDirty(ref Rendering.Retained.RenderDirtyRequest request)
    {
        QueueRenderDirty(in request);

        // Waking goes through the public entry point so a window that observes it still does.
        InvalidateVisual();
    }

    private void InvalidateBackend()
    {
        if (_backend == null)
        {
            return;
        }

        _backend.Invalidate(true);
    }

    public override void InvalidateMeasure()
    {
        base.InvalidateMeasure();
        RequestUpdatePass();
    }

    /// <summary>
    /// Invalidates arrangement and schedules an update pass.
    /// </summary>
    public override void InvalidateArrange()
    {
        base.InvalidateArrange();
        RequestUpdatePass();
    }

    /// <summary>
    /// Schedules the pre-render update pass: visual-state update, then measure/arrange when
    /// layout is dirty, then a render. Both layout invalidation and visual-state invalidation
    /// funnel here - the visual-state update is the first step of the pass, not a separate
    /// pipeline stage.
    /// </summary>
    internal void RequestUpdatePass()
    {
        _updateGeneration++;
        if (_updatePassDepth > 0)
        {
            // The running pass owns pass-internal invalidation: the generation bump above is the
            // arrival signal its convergence loop (or end-of-pass continuation) consumes. Posting
            // here would spin - the dispatcher releases the merge key before execution, so a
            // mid-pass post becomes a fresh work item instead of merging.
            return;
        }

        PostUpdatePass();
    }

    private void PostUpdatePass()
    {
        var dispatcher = ApplicationDispatcher;
        if (dispatcher == null)
        {
            // Fallback: we have no UI dispatcher yet; rely on immediate invalidation.
            InvalidateBackend();
            return;
        }

        _cachedUpdatePass ??= () =>
        {
            PerformLayout();
            RequestRender();
        };
        (dispatcher as IDispatcherCore)?.PostMerged(_updatePassMergeKey, _cachedUpdatePass, DispatcherPriority.Layout);
    }

    internal void RequestRender()
    {
        var dispatcher = ApplicationDispatcher;
        if (dispatcher == null)
        {
            InvalidateBackend();
            return;
        }

        _cachedInvalidateBackend ??= InvalidateBackend;
        (dispatcher as IDispatcherCore)?.PostMerged(_renderMergeKey, _cachedInvalidateBackend, DispatcherPriority.Render);
    }

    internal bool SetFocusedElement(UIElement element) => FocusManager.SetFocus(element);

    public void RequerySuggested()
    {
        static void Reevaluate(Element element) => (element as UIElement)?.ReevaluateSuggestedIsEnabled();

        // A popup window and an in-surface dialog show a tree that another window roots.
        if ((_hostedPortalRoot ?? _inSurfaceHost) is Element shownElsewhere)
        {
            VisitVisualTree(shownElsewhere, Reevaluate);
        }

        VisitRootedElements(Reevaluate);
    }

    /// <summary>
    /// Captures mouse input for the specified element until released. The request is ignored for an element
    /// that is not in a window's tree, not effectively enabled, or hidden, and the capture ends when the holder
    /// leaves the tree or becomes disabled or hidden.
    /// </summary>
    /// <param name="element">Element that should receive captured mouse events.</param>
    public void CaptureMouse(UIElement element) => CaptureMouse(element, null);

    /// <summary>
    /// Captures mouse input for the element and runs <paramref name="onCaptureLost"/> once when the
    /// capture ends for any reason: release, another element capturing, pointer cancel, or the
    /// platform revoking it. Returns false, without capturing, when the element may not hold the capture.
    /// </summary>
    public bool CaptureMouse(UIElement element, Action? onCaptureLost)
    {
        if (_lifetimeState == WindowLifetimeState.Closed || !CanHoldMouseCapture(element))
        {
            return false;
        }

        // Content hosted in a native popup window reaches this via its owner (FindVisualRoot returns
        // the owner in the portal model), but its input flows through the popup surface: capture there
        // instead so drag events route to the element and the owner's dismiss watch is not disturbed.
        var inputHost = element.ResolveInputHostWindow();
        if (inputHost != null && !ReferenceEquals(inputHost, this))
        {
            _captureDelegatedTo = inputHost;
            return inputHost.CaptureMouse(element, onCaptureLost);
        }

        EnsureBackend();

        if (_backend!.Handle == 0)
        {
            return false;
        }

        _captureDelegatedTo = null;
        if (_capturedElement != null && !ReferenceEquals(_capturedElement, element))
        {
            _capturedElement.SetMouseCaptured(false);
            NotifyCaptureLost();
        }

        _capturedElement = element;
        _captureLostCallback = onCaptureLost;
        element.SetMouseCaptured(true);
        AcquireOsCapture();
        return true;
    }

    // The popup surface a capture was delegated to, so a later ReleaseMouseCapture on this owner window
    // (callers resolve capture/release symmetrically through FindVisualRoot) reaches the same surface.
    private Window? _captureDelegatedTo;

    // Runs once when the current capture ends; set together with _capturedElement.
    private Action? _captureLostCallback;

    /// <summary>
    /// Releases any active mouse capture for this window.
    /// </summary>
    public void ReleaseMouseCapture()
    {
        if (_captureDelegatedTo is Window delegated)
        {
            _captureDelegatedTo = null;
            delegated.ReleaseMouseCapture();
            return;
        }

        ReleaseLocalCapture();
    }

    internal void AttachBackend(IWindowBackend backend)
    {
        _backend = backend;
        _backend.SetTitle(Title);
        _backend.SetResizable(WindowSize.IsResizable);
        _backend.SetIcon(Icon);
        _backend.SetOpacity(Opacity);
        _backend.SetAllowsTransparency(AllowsTransparency);
        if (ExtendClientAreaTitleBarHeight > 0)
            _backend.SetExtendClientAreaToTitleBar(ExtendClientAreaTitleBarHeight);
        if (Borderless)
            _backend.SetBorderless(true);
        if (!double.IsNaN(WindowSize.Width) || !double.IsNaN(WindowSize.Height))
        {
            // Push the spec'd axes; a fit axis (NaN) keeps its current value until the fit
            // branch submits its content-derived target.
            _backend.SetClientSize(
                double.IsNaN(WindowSize.Width) ? ClientSize.Width : WindowSize.Width,
                double.IsNaN(WindowSize.Height) ? ClientSize.Height : WindowSize.Height);
        }

        // A fresh backend starts a fresh sizing transaction.
        _hasRequestedClientSize = false;
        // Before the window is revealed: platforms decide stacking and placement from the owner they see at map time.
        if (Owner != null && Owner.Handle != 0)
            _backend.SetOwner(Owner.Handle);
        if (Topmost)
            _backend.SetTopmost(true);
        if (!ShowInTaskbar)
            _backend.SetShowInTaskbar(false);
        if (!CanMinimize)
            _backend.SetCanMinimize(false);
        if (!CanMaximize)
            _backend.SetCanMaximize(false);
        if (!CanClose)
            _backend.SetCanClose(false);
        if (PlatformOptions != null)
            _backend.SetPlatformOptions(PlatformOptions);
        if (AsksForSystemBackdrop)
            PushSystemBackdrop();
        if (AllowDrop)
            _backend.SetAllowDrop(true);
        RefreshNativeChromeButtonInset();
    }

    internal void ReleaseWindowGraphicsResources(nint windowHandle)
    {
        if (_closePhase >= WindowClosePhase.GraphicsReleased)
        {
            return;
        }

        _closePhase = WindowClosePhase.GraphicsReleased;
        ReleaseRetainedScene();

        if (windowHandle == 0)
        {
            return;
        }

        // Dispose the cached render context BEFORE the factory tears down its window
        // resources - backends may still hold references that the factory is about to free.
        ReleasePresentSurfaceContext();
        _renderContext?.Dispose();
        _renderContext = null;
        _cachedRenderTarget = null;

        if (GraphicsFactory is IWindowResourceReleaser releaser)
        {
            releaser.ReleaseWindowResources(windowHandle);
        }
        GraphicsFactory.ResourceCache?.Maintain(RenderCacheMaintenanceMode.WindowClosed);
    }

    /// <summary>Sets the window DPI and, when the value changes, runs the DpiChanged pass over attached content.</summary>
    internal void SetDpi(uint dpi)
    {
        uint oldDpi = Dpi;
        if (oldDpi == dpi)
        {
            return;
        }

        RetireThreadTarget();
        Dpi = dpi;
        SetValue(DpiScalePropertyKey, dpi / 96.0);
        RaiseDpiChanged(oldDpi, dpi);
    }

    /// <summary>
    /// Client size this window last asked the platform for, or null while no fit target stands.
    /// A platform driving an OS-owned resize can hold its rectangle to this instead of letting the
    /// window settle at a size layout already replaced.
    /// </summary>
    internal Size? RequestedClientSize => _hasRequestedClientSize ? _requestedClientSize : null;

    /// <summary>
    /// Forgets the client size this window last asked the platform for, so the next layout submits
    /// its fit target again. Needed after something outside layout resizes the window, such as the
    /// OS move loop stamping its own rectangle over a resize made while a drag was in flight.
    /// </summary>
    internal void InvalidateSizingTransaction()
    {
        _hasRequestedClientSize = false;
        InvalidateMeasure();
    }

    internal void SetClientSizeDip(double widthDip, double heightDip)
    {
        SetValue(ClientSizePropertyKey, new Size(widthDip, heightDip));

        // A platform resizes the window through its own state transitions, which can show or hide the native buttons.
        RefreshNativeChromeButtonInset();
    }

    internal void SetIsActive(bool isActive)
    {
        if (IsActive == isActive)
        {
            return;
        }

        IsActive = isActive;
        FocusManager.InvalidateFocusVisualStates();

        // An inactive window keeps no element capture: its release may land in another application.
        if (!isActive)
        {
            EndElementCapture();
            ClearPendingKeySequence();
        }

        // Dialogs living in this surface have no backend of their own to hear about the change.
        for (var dialog = ActiveInSurfaceDialog; dialog != null; dialog = dialog.ActiveInSurfaceDialog)
        {
            dialog._inSurfaceHost?.RefreshActiveBorder();
        }
    }

    internal void RaiseLoaded()
    {
        if (_loadedRaised)
        {
            return;
        }

        _loadedRaised = true;
        RefreshNativeChromeButtonInset();

        SubscribeGpuInteropInvalidation();

        // Lay out first so Loaded handlers observe an arranged tree (Bounds are valid), matching WPF.
        PerformLayout();
        Loaded?.Invoke();

        // Loaded handlers commonly set content or bindings that were deferred until load (e.g. filling
        // a label). Re-run layout so the arranged tree already reflects those changes before the first
        // paint (which every backend performs in PresentSurface, after this returns). Cheap no-op when
        // Loaded changed nothing (PerformLayout early-outs on a clean tree).
        PerformLayout();

        if (_firstFrameRenderedPending && !_firstFrameRenderedRaised)
        {
            _firstFrameRenderedPending = false;
            _firstFrameRenderedRaised = true;
            FirstFrameRendered?.Invoke();
        }
    }

    internal void RaiseClosed()
    {
        if (_lifetimeState == WindowLifetimeState.Closed)
        {
            return;
        }

        ForgetMouseCapture();

        if (Owner != null)
        {
            Owner.UnregisterOwnedChild(this);
        }

        if (_ownedChildren.Count > 0)
        {
            var ownedChildren = _ownedChildren.ToArray();
            _ownedChildren.Clear();
            for (int i = 0; i < ownedChildren.Length; i++)
            {
                try { ownedChildren[i]?.Close(); }
                catch (Exception ex) { Application.RouteLifecycleException(ex); }
            }
        }

        // Close modal children first (best-effort) so modal tasks complete before owner closes.
        // Copy to avoid modification during Close()->RaiseClosed cascades.
        if (_modalChildren.Count > 0)
        {
            var children = _modalChildren.ToArray();
            _modalChildren.Clear();
            for (int i = 0; i < children.Length; i++)
            {
                try { children[i]?.Close(); }
                catch (Exception ex) { Application.RouteLifecycleException(ex); }
            }
        }

        RetireThreadTarget();
        _lifetimeState = WindowLifetimeState.Closed;
        _closePhase = WindowClosePhase.Closed;
        _closeApproved = false;
        _closeDecisionPending = false;
        CompletePendingCloseResult(true);
        UnsubscribeFromDispatcherChanged();
        UnsubscribeGpuInteropInvalidation();
        CancelLostFrameRetry();

        if (Application.IsRunning)
        {
            Application.Current.UnregisterWindow(this);
        }

        Closed?.Invoke();
    }


    /// <summary>
    /// Monotonic counter bumped whenever the backend reports GPU device/target invalidation
    /// (device lost, render-target device change, display change). Render caches compare against
    /// this to discard offscreen surfaces built on a now-invalid device and rebuild them.
    /// </summary>
    internal int DeviceGeneration => Volatile.Read(ref _deviceGeneration);

    private int _deviceGeneration;

    private void SubscribeGpuInteropInvalidation()
    {
        if (_gpuInvalidationSource != null)
        {
            return;
        }

        if (GraphicsFactory is IGpuInteropInvalidationSource source)
        {
            _gpuInvalidationSource = source;
            source.GpuInteropInvalidated += OnGpuInteropInvalidated;
        }
    }

    private void UnsubscribeGpuInteropInvalidation()
    {
        if (_gpuInvalidationSource != null)
        {
            _gpuInvalidationSource.GpuInteropInvalidated -= OnGpuInteropInvalidated;
            _gpuInvalidationSource = null;
        }
    }

    private void OnGpuInteropInvalidated(object? sender, GpuInteropInvalidatedEventArgs e)
        => InvalidateRenderDevice(e.Reason == GpuInteropInvalidationReason.DeviceLost);

    internal void InvalidateRenderDevice(bool deviceLost = true)
    {
        // A new device generation invalidates every render cache built on the old device.
        Interlocked.Increment(ref _deviceGeneration);
        if (deviceLost)
        {
            Interlocked.Increment(ref _deviceLosses);
        }

        // Device notifications can arrive from another thread or inside the pass that lost the device.
        if (ApplicationDispatcher is IDispatcher dispatcher && (!dispatcher.IsOnUIThread || _renderFrameActive))
        {
            dispatcher.BeginInvoke(DispatcherPriority.Render, ApplyRenderDeviceInvalidation);
            return;
        }

        ApplyRenderDeviceInvalidation();
    }

    private void ApplyRenderDeviceInvalidation()
    {
        if (IsClosed)
        {
            return;
        }

        NotePresentedFrameLost();
        if ((_windowThread != null && _windowThread.Key.DeviceGeneration != DeviceGeneration) ||
            (_threadTarget != null && _threadTarget.Key.DeviceGeneration != DeviceGeneration))
        {
            RetireThreadTarget();
        }

        GraphicsFactory.ResourceCache?.Maintain(RenderCacheMaintenanceMode.DeviceLost);
        InvalidateVisual();
    }

    internal void RaiseClientSizeChanged(double widthDip, double heightDip) => ClientSizeChanged?.Invoke(new Size(widthDip, heightDip));

    internal void RenderFrame(IWindowSurface surface)
    {
        // Reentrant paint (e.g. a cross-thread paint request dispatched while this frame is
        // still open, as with a window hosted in another process's tree) would nest
        // BeginFrame on the cached context and corrupt the backend's begin/end pairing.
        // Skip and repaint on the next dispatcher cycle instead.
        if (_renderFrameActive)
        {
            RequestRender();
            return;
        }

        if (_lostFrameRetry != null)
        {
            return;
        }

        ResetCaptureBudgetForFrame();

        // Some platforms can render before Loaded is raised due to Run/Show/Dispatcher ordering.
        // Ensure Loaded is raised as soon as the dispatcher is available, and always before FirstFrameRendered.
        if (!_loadedRaised && Application.IsRunning && Application.Current.Dispatcher != null)
        {
            RaiseLoaded();
        }

        ArgumentNullException.ThrowIfNull(surface);
        var clientSize = ClientSize;
        var target = _cachedRenderTarget;
        if (target == null || !target.TryUpdateSurface(surface))
        {
            RetireThreadTarget();
            // Surface or pixel size changed - cached context references stale handles.
            NotePresentedFrameLost();
            _renderContext?.Dispose();
            _renderContext = null;
            target = new WindowRenderTarget(surface);
            _cachedRenderTarget = target;
        }

        _renderFrameActive = true;
        _frameEventsDue = false;
        WatchForFrameLoss();
        bool lost;
        try
        {
            if (!TryRenderThreadFrame(target, clientSize) && !TryRenderFrameThroughRetainedSurface(target, clientSize))
            {
                RenderFrameCore(target, clientSize);
            }

            lost = IsFrameLost();
        }
        catch (InvalidOperationException) when (IsFrameLost())
        {
            // Taking an image of a surface that went with the device throws.
            lost = true;
        }
        finally
        {
            _renderFrameActive = false;
            _renderScene?.NoteFrameEnded();
        }

        if (lost)
        {
            DiscardLostFrame();
            return;
        }

        RaiseFrameEvents();
    }

    internal void RenderFrameToSurface(IRenderSurface surface)
    {
        if (DrawFrameToSurface(surface))
        {
            RaiseFrameEvents();
        }
        else
        {
            _frameEventsDue = false;
        }
    }

    /// <summary>Draws a frame into the surface and returns false when the device was lost meanwhile.</summary>
    private bool DrawFrameToSurface(IRenderSurface surface)
    {
        if (surface == null)
        {
            throw new ArgumentNullException(nameof(surface));
        }

        double scale = TargetScale(surface);
        var clientSizeDip = new Size(surface.PixelWidth / scale, surface.PixelHeight / scale);

        WatchForFrameLoss();
        try
        {
            if (!TryRenderFrameWithOverlay(surface, clientSizeDip))
            {
                RenderFrameCore(surface, clientSizeDip);
            }

            return !IsFrameLost();
        }
        finally
        {
            _renderScene?.NoteFrameEnded();
        }
    }

    /// <summary>The scale a target draws at, which may be below 1; a target that reports none draws at 1.</summary>
    private static double TargetScale(IRenderTarget target) => target.DpiScale > 0 ? target.DpiScale : 1.0;

    /// <summary>Ends the frame and releases a context made for this frame alone, even when ending it throws.</summary>
    private static void EndFrameAndRelease(IGraphicsContext context, bool oneShot, bool profiling)
    {
        // Kept out of RenderFrameCore: a trimmed build dropped the release when it sat in that method's finally.
        try
        {
            if (profiling)
            {
                bool presentWait = Application.IsRunning && Application.Current.RenderLoopSettings.VSyncEnabled;
                using (presentWait ? ProfilerMarkers.Present.Auto() : ProfilerMarkers.EndFrame.Auto())
                {
                    context.EndFrame();
                }
            }
            else
            {
                context.EndFrame();
            }
        }
        finally
        {
            if (oneShot)
            {
                context.Dispose();
            }
        }
    }

    private void RenderFrameCore(IRenderTarget target, Size clientSize)
    {
        var frameTiming = DevToolsGate.IsSupported && !_excludeFromProfiler
            ? PerformanceProfiler.Instance.BeginFrame(_profilerSourceId)
            : default;

        // Reading the gate here lets the trimmer drop every marker and timing branch below it.
        bool profiling = DevToolsGate.IsSupported && frameTiming.Enabled;
        long phaseStart;

        // Render surfaces are one-shot (different target instance per call).
        // Window-targeted contexts are cached so backends can pool per-frame state.
        // The frame surface is drawn into every frame, so its context stays too: what a context gathers
        // as it draws, the realized text runs above all, would otherwise be built again every frame.
        // A presenter's surface is handed in every frame too, and keeps its context the same way.
        bool keptFrame = ReferenceEquals(target, _retainedFrameSurface);
        bool keptPresent = !keptFrame && _presentSurface != null && ReferenceEquals(target, _presentSurface);
        bool oneShot = target is IRenderSurface && !keptFrame && !keptPresent;
        IGraphicsContext context;
        if (oneShot)
        {
            context = GraphicsFactory.CreateContext(target);
        }
        else if (keptFrame)
        {
            context = _retainedFrameContext ??= GraphicsFactory.CreateContext(target);
        }
        else if (keptPresent)
        {
            context = _presentSurfaceContext ??= GraphicsFactory.CreateContext(target);
        }
        else
        {
            context = _renderContext ??= GraphicsFactory.CreateContext(target);
        }

        try
        {
            phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
            using (profiling ? ProfilerMarkers.BeginFrame.Auto() : default)
            {
                context.BeginFrame(target);
            }
            if (profiling)
            {
                frameTiming.BeginFrameTicks += Stopwatch.GetTimestamp() - phaseStart;
            }

            Color clearColor;
            if (AllowsTransparency)
            {
                // Layered windows use premultiplied alpha compositing.
                clearColor = Color.Transparent;
            }
            else
            {
                // Default to an opaque window background when the user does not specify one.
                clearColor = EffectiveOpaqueBackground;
            }

            // The scene is brought up to date before anything is cleared, because what the frame has
            // to repaint is decided from the finished scene.
            NoteSceneCountsBeforeUpdate();
            Rect? retainedDirtyRect;
            if (_hostedPortalRoot is UIElement portalRoot)
            {
                // The subtree stays arranged in the owner's coordinates. Taking the scene under the
                // transform that puts it on this surface makes what it reports as changed this
                // surface's coordinates, like any other window's.
                context.Save();
                try
                {
                    context.Scale(_hostedPortalScale, _hostedPortalScale);
                    context.Translate(-_hostedPortalOrigin.X, -_hostedPortalOrigin.Y);
                    retainedDirtyRect = UpdateRetainedScene(context, target, portalRoot, isPortal: true);
                }
                finally
                {
                    context.Restore();
                }
            }
            else if (EffectiveVisualRoot is UIElement sceneRoot)
            {
                retainedDirtyRect = UpdateRetainedScene(context, target, sceneRoot, isPortal: false);
            }
            else
            {
                retainedDirtyRect = null;
            }

            // A frame that repaints areas paints each one on its own: erase it, clip to it, and replay
            // what touches it. Areas far apart then cost what they cover, not what lies between them.
            // When the target still holds the frame this one would draw, no area is painted at all. The
            // frame still ends the usual way, so what counts frames keeps counting them.
            int paintedAreaCount = RepaintsNothing(retainedDirtyRect) ? 0 : retainedDirtyRect == null ? 1 : _frameDirtyRects.Count;
            _frameRepaintedNothing = paintedAreaCount == 0;
            if (paintedAreaCount > 0)
            {
                NoteDirtyMarks(retainedDirtyRect, clientSize);
            }

            for (int paintedAreaIndex = 0; paintedAreaIndex < paintedAreaCount; paintedAreaIndex++)
            {
                Rect? paintedArea = retainedDirtyRect == null ? null : _frameDirtyRects[paintedAreaIndex];

                phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
                using (profiling ? ProfilerMarkers.Clear.Auto() : default)
                {
                    if (paintedArea is Rect dirtyRectToErase)
                    {
                        EraseRetainedDirtyRect(context, dirtyRectToErase, clearColor);
                    }
                    else
                    {
                        context.Clear(clearColor);
                    }

                    bool drawsBackdropFallback = DrawsBackdropFallback;
                    if (drawsBackdropFallback)
                    {
                        context.FillRectangle(paintedArea ?? new Rect(0, 0, clientSize.Width, clientSize.Height), BackdropFallbackBrush!);
                    }

                    if ((AllowsTransparency || drawsBackdropFallback) && Background.A > 0)
                    {
                        // Draw the background through the normal pipeline so alpha is handled consistently.
                        context.FillRectangle(paintedArea ?? new Rect(0, 0, clientSize.Width, clientSize.Height), Background);
                    }
                }
                if (profiling)
                {
                    frameTiming.RenderBodyTicks += Stopwatch.GetTimestamp() - phaseStart;
                }

                // Cull viewport in this surface's coordinates. A portal subtree is drawn under the transform that
                // puts it here, and Render carries each element's box through that transform before the check.
                var previousCullViewport = UIElement.RenderCullViewport;
                var previousFrameContext = UIElement.RenderFrameContext;
                UIElement.RenderCullViewport = new Rect(0, 0, clientSize.Width, clientSize.Height);
                UIElement.RenderFrameContext = context;

                // Ensure nothing paints outside the client area.
                context.Save();
                // Clip should not shrink due to edge rounding; snap outward to avoid 1px clipping at non-100% DPI.
                context.SetClip(LayoutRounding.SnapViewportRectToPixels(new Rect(0, 0, clientSize.Width, clientSize.Height), DpiScale));

                // A frame that repaints part of the surface keeps every layer inside the area it erased.
                if (paintedArea is Rect dirtyClip)
                {
                    context.IntersectClip(dirtyClip);
                }

                try
                {
                    bool sceneDrewTheSurface = false;
                    phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
                    using (profiling ? ProfilerMarkers.ContentRender.Auto() : default)
                    {
                        if (_hostedPortalRoot != null)
                        {
                            // The portal subtree is arranged in the owner's coordinate space; shift it back
                            // to this surface's origin for painting.
                            context.Save();
                            context.Scale(_hostedPortalScale, _hostedPortalScale);
                            context.Translate(-_hostedPortalOrigin.X, -_hostedPortalOrigin.Y);
                            if (!TryRenderRetainedBody(context, paintedArea))
                            {
                                _hostedPortalRoot.Render(context);
                            }
                            context.Restore();
                        }
                        else if (EffectiveVisualRoot is UIElement bodyRoot)
                        {
                            // The scene holds the body and every layer over it, so one replay draws them all.
                            sceneDrewTheSurface = TryRenderRetainedBody(context, paintedArea);
                            if (!sceneDrewTheSurface)
                            {
                                _frameDrewEveryRoot = true;
                                bodyRoot.Render(context);
                            }
                        }
                        else
                        {
                            EffectiveVisualRoot?.Render(context);
                        }
                    }
                    if (profiling)
                    {
                        frameTiming.RenderBodyTicks += Stopwatch.GetTimestamp() - phaseStart;
                    }

                    phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
                    using (profiling ? ProfilerMarkers.AdornerRender.Auto() : default)
                    {
                        for (int i = 0; !sceneDrewTheSurface && i < _adorners.Count; i++)
                        {
                            var adorner = _adorners[i].Element;

                            // The performance monitor draws last so it can report this frame's own cost.
                            if (DevToolsGate.IsSupported && ReferenceEquals(adorner, _devTools?.PerformanceAdorner))
                            {
                                continue;
                            }

                            if (IsShownHere(_adorners[i].Adorned))
                            {
                                adorner.Render(context);
                            }
                        }
                    }
                    if (profiling)
                    {
                        frameTiming.RenderBodyTicks += Stopwatch.GetTimestamp() - phaseStart;
                    }

                    phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
                    using (profiling ? ProfilerMarkers.PopupRender.Auto() : default)
                    {
                        if (!sceneDrewTheSurface)
                        {
                            _popupManager.Render(context);
                        }
                    }
                    if (profiling)
                    {
                        frameTiming.RenderBodyTicks += Stopwatch.GetTimestamp() - phaseStart;
                    }

                    phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
                    using (profiling ? ProfilerMarkers.OverlayRender.Auto() : default)
                    {
                        if (!sceneDrewTheSurface)
                        {
                            OverlayLayer.Render(context);
                        }
                    }
                    if (profiling)
                    {
                        frameTiming.RenderBodyTicks += Stopwatch.GetTimestamp() - phaseStart;
                    }

                    if (!sceneDrewTheSurface && DevToolsGate.IsSupported && _devTools?.PerformanceAdorner is Adorner performanceAdorner)
                    {
                        phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
                        using (profiling ? ProfilerMarkers.DevToolsRender.Auto() : default)
                        {
                            performanceAdorner.Render(context);
                        }
                        if (profiling)
                        {
                            frameTiming.DevToolsTicks += Stopwatch.GetTimestamp() - phaseStart;
                        }
                    }

                }
                finally
                {
                    context.Restore();
                    UIElement.RenderCullViewport = previousCullViewport;
                    UIElement.RenderFrameContext = previousFrameContext;
                }
            }

            LimitInPlacePresent(context, target, retainedDirtyRect);

            // A target that keeps its contents would keep the marks too, so they are drawn only where
            // the next frame starts clean; the frame surface gets them when it is put on screen.
            if (target is not Rendering.IPersistentFrameSurface)
            {
                DrawDirtyMarks(context);
            }

            if (context is GraphicsContextBase gcb)
                LastFrameStats = new RenderStats(gcb.DrawCallCount, gcb.CullCount, gcb.PrimitiveStats);
        }
        finally
        {
            // EndFrame must run even if rendering throws so backend GPU/COM state is closed.
            // For oneShot contexts, Dispose must also run to return pooled collections.
            phaseStart = profiling ? Stopwatch.GetTimestamp() : 0;
            EndFrameAndRelease(context, oneShot, profiling);
            GraphicsFactory.ResourceCache?.Maintain(RenderCacheMaintenanceMode.Frame);
            if (profiling)
            {
                frameTiming.EndFrameTicks += Stopwatch.GetTimestamp() - phaseStart;
                if (Application.IsRunning && Application.Current.RenderLoopSettings.VSyncEnabled)
                {
                    frameTiming.PresentTicks += frameTiming.EndFrameTicks;
                    frameTiming.EndFrameTicks = 0;
                }
            }
        }

        if (DevToolsGate.IsSupported)
        {
            var profiler = PerformanceProfiler.Instance;
            profiler.CommitFrame(ref frameTiming, _lastLayoutPerformanceStats, LastFrameStats.DrawCalls, LastFrameStats.CullCount, LastFrameStats.PrimitiveStats);
            LastFramePerformanceStats = profiler.LatestFrame;
        }

        _frameEventsDue = true;
    }

    /// <summary>Raises events once the completed frame has been handed to the presenter.</summary>
    internal void RaiseFrameEvents()
    {
        if (!_frameEventsDue)
        {
            return;
        }

        _frameEventsDue = false;
        NotifyFrameRendered();
    }

    private void NotifyFrameRendered()
    {
        _lostFrames = 0;
        if (!_firstFrameRenderedRaised)
        {
            if (_loadedRaised)
            {
                _firstFrameRenderedRaised = true;
                FirstFrameRendered?.Invoke();
            }
            else
            {
                _firstFrameRenderedPending = true;
            }
        }

        FrameRendered?.Invoke();
    }

    internal void SetBuildCallback(Action<Window> build)
    {
        BuildCallback = build;
    }

    internal void SetBuildCallback(Action<Window> callback, Delegate buildSource)
    {
        BuildCallback = callback;
        // Register the original user build delegate (not the wrapping callback) so Hot Reload
        // detects edits to the actual build lambda.
        HotReload.HotReloadRegistry.RegisterBuild(this, buildSource);
    }

    /// <summary>
    /// Builds this window's content and configuration. Runs once before the first
    /// <see cref="Show"/> when no composition-site build callback owns the build; override in
    /// subclasses instead of calling the fluent Build extension from the constructor.
    /// </summary>
    protected virtual void OnBuild()
    {
    }

    internal void RunBuildHookBeforeShow()
    {
        if (_buildHookRan)
        {
            return;
        }
        _buildHookRan = true;

        // Build ownership: a composition-site callback owns the build; the virtual hook only
        // runs when no callback was set (mirrors UserControl, where external Content wins).
        if (BuildCallback != null)
        {
            return;
        }

        HotReload.HotReloadRegistry.RegisterWindow(this);
        OnBuild();
        HotReload.HotReloadState.RecordBuild(this);
    }

    /// <summary>Re-runs the virtual build hook for hot reload / preview rebuilds.</summary>
    internal void InvokeOnBuildHook() => OnBuild();

    /// <summary>
    /// Development-only misuse check: a window that overrides <see cref="OnBuild"/> owns its
    /// build, so attaching a composition-site build callback would silently shadow it.
    /// Compiled out of release builds, so no reflection reaches AOT.
    /// </summary>
    [Conditional("DEBUG")]
    internal void GuardBuildOwnership()
    {
        Action probe = OnBuild;
        if (probe.Method.DeclaringType != typeof(Window))
        {
            throw new InvalidOperationException(
                $"{GetType().Name} overrides OnBuild(), so the type owns its build. " +
                "Use fluent property setters for composition-site tweaks instead of Build(...).");
        }
    }

    private void SubscribeToDispatcherChanged()
    {
        if (_subscribedToDispatcherChanged)
        {
            return;
        }

        _subscribedToDispatcherChanged = true;
        Application.DispatcherChanged += OnDispatcherChanged;
    }

    private void UnsubscribeFromDispatcherChanged()
    {
        if (!_subscribedToDispatcherChanged)
        {
            return;
        }

        _subscribedToDispatcherChanged = false;
        Application.DispatcherChanged -= OnDispatcherChanged;
    }

    private void OnDispatcherChanged(IDispatcher? dispatcher)
    {
        if (dispatcher == null)
        {
            return;
        }

        // Ensure Loaded is raised on the UI thread.
        dispatcher.Invoke(() =>
        {
            UnsubscribeFromDispatcherChanged();
            RaiseLoaded();
        });
    }

    internal void DisposeVisualTree()
    {
        if (_closePhase >= WindowClosePhase.VisualsDisposed)
        {
            return;
        }

        _closePhase = WindowClosePhase.VisualsDisposed;

        if (EffectiveVisualRoot is Element visualRoot)
        {
            DisposeDeep(visualRoot);
        }

        // A templated window may hold logical content that no presenter projected;
        // it lives outside the visual root and must still be disposed.
        if (Content is Element content && content.Parent == null)
        {
            DisposeDeep(content);
        }

        OverlayLayer.Dispose();

        ClearCommandSources();

        DisposeAdorners();
        _popupManager.Dispose();
    }

    /// <summary>Disposes every element of the tree under <paramref name="root"/>, which ends their bindings.</summary>
    internal static void DisposeDeep(Element root)
        => VisualTree.Visit(root, static element => (element as IDisposable)?.Dispose());

    private void DisposeAdorners()
    {
        // Disposing an element may take adorners off, so the list is emptied before the first one.
        var adorners = _adorners.ToArray();
        _adorners.Clear();
        foreach (var adorner in adorners)
        {
            DisposeDeep(adorner.Element);
            adorner.Element.ContextParentOverride = null;
            adorner.Element.Parent = null;
        }
    }

    /// <summary>Re-runs the theme pass on elements whose stored theme differs from the decided application theme.</summary>
    internal void ReconcileTreeTheme(Theme currentTheme)
    {
        ReconcileTheme(currentTheme);
        VisitRootedElements(element => (element as FrameworkElement)?.ReconcileTheme(currentTheme));
    }

    /// <summary>
    /// Visits every element whose visual root is this window, the window itself left out: the content, then the
    /// overlays, open popups and adorners, which are not its visual children.
    /// </summary>
    internal void VisitRootedElements(Action<Element> visitor)
    {
        var roots = CollectVisualRoots();
        for (int i = 0; i < roots.Count; i++)
        {
            VisitVisualTree(roots[i], visitor);
        }
    }

    private List<Element> CollectVisualRoots()
    {
        var roots = new List<Element>();

        // A popup window draws a tree that another window roots, and that window visits it.
        if (EffectiveVisualRoot is Element content && ReferenceEquals(content.FindVisualRoot(), this))
        {
            roots.Add(content);
        }

        OverlayLayer.CollectRoots(roots);
        _popupManager.CollectRoots(roots);
        for (int i = 0; i < _adorners.Count; i++)
        {
            roots.Add(_adorners[i].Element);
        }

        return roots;
    }

    internal void BroadcastThemeChanged(Theme oldTheme, Theme newTheme)
    {
        _backend?.EnsureTheme(newTheme.IsDark);

        NotifyThemeChanged(oldTheme, newTheme);
        VisitRootedElements(element => (element as FrameworkElement)?.NotifyThemeChanged(oldTheme, newTheme));
        _popupManager.OnThemeChanged(oldTheme, newTheme);

        // The owner's walk reached the frame before this window resolved its background.
        _inSurfaceHost?.RefreshFrameBackground();

        ThemeChanged?.Invoke(oldTheme, newTheme);
    }

    internal static void VisitVisualTree(Element element, Action<Element> visitor) => VisualTree.Visit(element, visitor);

    /// <summary>
    /// Re-resolves controls whose context chain passes through <paramref name="scope"/>. The walk
    /// includes portal and overlay surfaces that are not descendants of the scope in the visual tree.
    /// A null scope represents the application StyleSheet and refreshes every control in the window.
    /// </summary>
    internal void RefreshStyles(Element? scope, bool animate)
    {
        void Refresh(Element element)
        {
            if (element is not FrameworkElement frameworkElement ||
                (scope != null && !IsInStyleContext(frameworkElement, scope)))
            {
                return;
            }

            frameworkElement.ResolveAndApplyStyle(animate);
        }

        Refresh(this);
        VisitRootedElements(Refresh);
    }

    internal void InvalidateStyleSheetLazyCaches()
    {
        var sheets = new HashSet<StyleSheet>();

        void Collect(Element element)
        {
            if (element is FrameworkElement { StyleSheet: { } sheet })
            {
                sheets.Add(sheet);
            }
        }

        Collect(this);
        VisitRootedElements(Collect);

        foreach (var sheet in sheets)
        {
            sheet.InvalidateLazyCache();
        }
    }

    private static bool IsInStyleContext(Element element, Element scope)
    {
        for (Element? current = element; current != null; current = current.ContextParent)
        {
            if (ReferenceEquals(current, scope))
            {
                return true;
            }
        }

        return false;
    }

    private void RaiseDpiChanged(uint oldDpi, uint newDpi)
    {
        OnDpiChanged(oldDpi, newDpi);
        DpiChanged?.Invoke(oldDpi, newDpi);

        _popupManager.ClosePinnedPopups();

        // A portal keeps owner layout DPI, so a popup window has nothing to tell the tree it only draws. Every
        // cache is cleared before the first notification, which may read the DPI of an element further on.
        VisitRootedElements(static element => element.ClearDpiCache());
        VisitRootedElements(element => (element as FrameworkElement)?.NotifyDpiChanged(oldDpi, newDpi));

        _popupManager.OnDpiChanged();
    }

    internal void CloseAllPopups()
        => _popupManager.CloseAllPopups();

    /// <summary>
    /// Closes every popup this window holds on behalf of <paramref name="owner"/>. Called when the owner
    /// leaves the visual tree, so a popup cannot outlive the element it is anchored to.
    /// </summary>
    internal void ClosePopupsOwnedBy(UIElement owner)
        => _popupManager.ClosePopupsOwnedBy(owner);

    /// <summary>
    /// Opens a popup whose placement is measured only after it is rooted and style-resolved in this
    /// window. Placement is always a callback: measuring a popup before it is rooted reads registered
    /// defaults rather than this window's styles, fonts, theme and DPI.
    /// </summary>
    internal Rect ShowPopup(UIElement owner, UIElement popup, Func<Window, Rect> measureBounds, bool sizeToContent = false, bool staysOpen = false, bool pinToScreen = false, Popup? popupElement = null)
        => _popupManager.ShowPopup(owner, popup, measureBounds, sizeToContent, staysOpen, pinToScreen, popupElement);

    internal void QueuePopupOpen(Popup popup)
        => _popupManager.QueuePopupOpen(popup);

    internal void RefreshPopupPlacement(UIElement popup, bool force)
        => _popupManager.RefreshPopupPlacement(popup, force);

    internal void RefreshPopupMaterials() => _popupManager.RefreshMaterials();

    /// <summary>Resolves again what takes the default popup material: the open popups and the navigation panes that overlay content like one.</summary>
    internal void RefreshDefaultPopupMaterial()
    {
        _popupManager.RefreshMaterials();
        VisitRootedElements(static element => (element as NavigationView)?.UpdatePaneMaterial());
    }

    internal void RetargetPopup(UIElement popup, UIElement owner)
        => _popupManager.RetargetPopup(popup, owner);

    internal Rect GetPopupBounds(UIElement popup)
        => _popupManager.GetPopupBounds(popup);

    /// <summary>
    /// Applies the close policy; true when the press itself closed a popup by landing on that popup's
    /// trigger, in which case the caller must not route the press any further.
    /// </summary>
    internal bool RequestClosePopups(PopupCloseRequest request)
        => _popupManager.RequestClosePopups(request);

    /// <summary>
    /// The region, in this window's client coordinates, that popup placement math may use. In-surface
    /// popups are confined to the client area; natively hosted popups may use the work area of the
    /// monitor containing <paramref name="anchorBounds"/>, so they can extend beyond this window.
    /// Falls back to the client area when the platform cannot report a work area.
    /// An <paramref name="anchorElement"/> inside a popup that stays where it opened measures against
    /// that popup's screen position instead of where this window has since moved.
    /// </summary>
    internal Rect GetPopupPlacementRegion(Rect anchorBounds, UIElement? anchorElement = null)
    {
        var clientRegion = new Rect(0, 0, ClientSize.Width, ClientSize.Height);
        if (!PopupManager.PreferNativePopups || _backend == null || Handle == 0 || !Application.IsRunning)
        {
            return clientRegion;
        }

        var pinnedOrigin = _popupManager.ResolvePlacementClientOrigin(anchorElement);
        var anchorCenterPx = PopupClientToScreen(new Point(
            anchorBounds.X + (anchorBounds.Width / 2),
            anchorBounds.Y + (anchorBounds.Height / 2)), pinnedOrigin);
        var workAreaPx = Application.Current.PlatformHost.GetWorkAreaForPoint(anchorCenterPx);
        if (workAreaPx.Width <= 0 || workAreaPx.Height <= 0)
        {
            return clientRegion;
        }

        workAreaPx = GetPopupWorkArea(workAreaPx);
        var topLeft = PopupScreenToClient(new Point(workAreaPx.X, workAreaPx.Y), pinnedOrigin);
        var bottomRight = PopupScreenToClient(new Point(workAreaPx.Right, workAreaPx.Bottom), pinnedOrigin);
        return new Rect(
            topLeft.X,
            topLeft.Y,
            Math.Max(0, bottomRight.X - topLeft.X),
            Math.Max(0, bottomRight.Y - topLeft.Y));
    }

    /// <summary>
    /// The area, in screen pixels, that natively hosted popups of this window may use on a monitor, given that
    /// monitor's work area; by default the work area itself. Override to let popups reach over a part of the screen
    /// the work area leaves out, such as a strip the application keeps for itself.
    /// </summary>
    /// <param name="workAreaPx">The work area of the monitor the popup's anchor is on, in screen pixels.</param>
    protected virtual Rect GetPopupWorkArea(Rect workAreaPx) => workAreaPx;

    /// <summary>
    /// <see cref="ClientToScreen"/> for a popup placed against <paramref name="pinnedClientOrigin"/>, as
    /// if this window's client origin were still there; null converts against the current position.
    /// </summary>
    internal Point PopupClientToScreen(Point clientPointDip, Point? pinnedClientOrigin)
    {
        var screenPoint = ClientToScreen(clientPointDip);
        if (pinnedClientOrigin.HasValue)
        {
            var currentOrigin = ClientToScreen(Point.Zero);
            return new Point(
                screenPoint.X - (currentOrigin.X - pinnedClientOrigin.Value.X),
                screenPoint.Y - (currentOrigin.Y - pinnedClientOrigin.Value.Y));
        }
        else
        {
            return screenPoint;
        }
    }

    /// <summary>The inverse of <see cref="PopupClientToScreen"/>.</summary>
    internal Point PopupScreenToClient(Point screenPoint, Point? pinnedClientOrigin)
    {
        if (pinnedClientOrigin.HasValue)
        {
            var currentOrigin = ClientToScreen(Point.Zero);
            return ScreenToClient(new Point(
                screenPoint.X + (currentOrigin.X - pinnedClientOrigin.Value.X),
                screenPoint.Y + (currentOrigin.Y - pinnedClientOrigin.Value.Y)));
        }
        else
        {
            return ScreenToClient(screenPoint);
        }
    }

    internal void ShowToolTip(UIElement owner, Element content, Size availableSize, Func<Size, Rect> place)
        => _popupManager.ShowToolTip(owner, content, availableSize, place);

    internal void CloseToolTip(UIElement? owner = null)
        => _popupManager.CloseToolTip(owner);

    internal bool TryGetPopupOwner(UIElement popup, out UIElement owner)
        => _popupManager.TryGetPopupOwner(popup, out owner);

    internal bool TryGetEnclosingPopup(UIElement element, out UIElement popupRoot)
        => _popupManager.TryGetEnclosingPopup(element, out popupRoot);

    internal void UpdatePopup(UIElement popup, Rect bounds)
        => _popupManager.UpdatePopup(popup, bounds);

    internal void ClosePopup(UIElement popup)
        => _popupManager.ClosePopup(popup, PopupCloseKind.UserInitiated);

    internal void ClosePopup(UIElement popup, PopupCloseKind kind)
        => _popupManager.ClosePopup(popup, kind);

    internal void OnAfterMouseDownHitTest(Point positionInWindow, MouseButton button, UIElement? element)
    {
        // Centralized "mouse down" policy invoked by platform backends after hit testing.
        // Clicking on window background should clear keyboard focus (e.g. TextBox loses focus),
        // even when no element participates in hit testing for that point.
        if (button == MouseButton.Left && element == null)
        {
            FocusManager.ClearFocus();
        }

        if (DevToolsGate.IsSupported)
        {
            _devTools?.OnAfterMouseDownHitTest(positionInWindow, button, element);
        }
    }

    internal void OnFocusChanged(UIElement? newFocusedElement)
        => _popupManager.RequestClosePopups(PopupCloseRequest.FocusChanged(newFocusedElement));

    internal void CancelImeComposition() => _backend?.CancelImeComposition();

    protected override UIElement? OnHitTest(Point point)
    {
        var overlayHit = OverlayLayer.HitTest(point);
        if (overlayHit != null)
        {
            return overlayHit;
        }

        var popupHit = _popupManager.HitTest(point);
        if (popupHit != null)
        {
            return popupHit;
        }

        for (int i = _adorners.Count - 1; i >= 0; i--)
        {
            if (!IsShownHere(_adorners[i].Adorned))
            {
                continue;
            }

            var hit = _adorners[i].Element.HitTest(point);
            if (hit != null)
            {
                return hit;
            }
        }

        return (EffectiveVisualRoot as UIElement)?.HitTest(point);
    }

    internal void AddAdornerInternal(UIElement adornedElement, UIElement adorner)
    {
        ArgumentNullException.ThrowIfNull(adornedElement);
        ArgumentNullException.ThrowIfNull(adorner);

        // Attach to this window so FindVisualRoot()/theme/DPI work, and resolve through the adorned
        // element the way a popup resolves through its owner: an adorner decorates that element, so
        // its inherited values and styles are the ones it should be drawn with.
        adorner.Parent = this;
        adorner.ContextParentOverride = adornedElement;

        _adorners.Add(new AdornerEntry
        {
            Adorned = adornedElement,
            Element = adorner
        });

        RequestUpdatePass();
        RequestRender();
    }

    internal bool RemoveAdornerInternal(UIElement adorner)
    {
        for (int i = _adorners.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_adorners[i].Element, adorner))
            {
                _adorners[i].Element.ContextParentOverride = null;
                _adorners[i].Element.Parent = null;
                _adorners.RemoveAt(i);
                RequestUpdatePass();
                RequestRender();
                return true;
            }
        }

        return false;
    }

    internal int RemoveAllAdornersInternal(UIElement adornedElement)
    {
        int removed = 0;
        for (int i = _adorners.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_adorners[i].Adorned, adornedElement))
            {
                _adorners[i].Element.ContextParentOverride = null;
                _adorners[i].Element.Parent = null;
                _adorners.RemoveAt(i);
                removed++;
            }
        }

        if (removed > 0)
        {
            RequestUpdatePass();
            RequestRender();
        }

        return removed;
    }

    internal void ClearAdornersInternal()
    {
        if (_adorners.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _adorners.Count; i++)
        {
            _adorners[i].Element.ContextParentOverride = null;
            _adorners[i].Element.Parent = null;
        }

        _adorners.Clear();
        RequestUpdatePass();
        RequestRender();
    }

    internal void EnsureTheme(Theme theme)
    {
        _backend?.EnsureTheme(theme.IsDark);
    }

    private void ResolveStartupPosition()
    {
        if (StartupLocation != WindowStartupLocation.CenterOwner || Owner == null)
            return;

        if (Owner._backend == null || Owner.Handle == 0)
            return;

        var ownerPos = Owner.Position;
        var ownerSize = Owner.ClientSize;
        StartupPosition = new Point(
            ownerPos.X + (ownerSize.Width - Width) / 2,
            ownerPos.Y + (ownerSize.Height - Height) / 2);
    }

    private void ThrowIfShown()
    {
        if (_lifetimeState == WindowLifetimeState.Shown)
            throw new InvalidOperationException("This property must be set before the window is shown.");
    }
}

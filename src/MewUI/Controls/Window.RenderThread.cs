using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Retained;

namespace Aprillz.MewUI;

public partial class Window
{
    private ThreadTarget? _threadTarget;
    private WindowThreadTarget? _windowThread;
    private RecordingState? _recordingState;
    private bool? _useRenderThread;
    private bool _waitingForWindow;
    private bool _closingWorker;
    private bool _capturingThreadFrame;
    private bool _threadFailed;

    /// <summary>Enables asynchronous replay on supported opaque windows.</summary>
    internal bool UseRenderThread
    {
        get => _useRenderThread ?? (GraphicsFactory is IWindowFrameDevice device && device.UseRenderThread);
        set => _useRenderThread = value;
    }

    internal bool UsesDirectRenderThread => _windowThread != null;

    // The worker posts completion to the dispatcher. Once it owns the latest frame,
    // only new damage or an exposure can require another capture.
    internal bool CanWaitForWindowInvalidation => UsesDirectRenderThread && PlatformReportsLostFrames && !_presentedFrameLost;

    internal int ThreadPartialPresents { get; private set; }
    internal int ThreadFramesPresented { get; private set; }
    internal int ThreadFramesSubmitted { get; private set; }
    internal int LastPresentedThreadFrame { get; private set; }
    internal int LastRenderThreadId { get; private set; }
    internal Exception? RenderThreadError { get; private set; }
    internal Task RenderThreadStopped { get; private set; } = Task.CompletedTask;

    private void RetireThreadTarget()
    {
        var retired = _threadTarget;
        var windowThread = _windowThread;
        if (retired == null && windowThread == null)
        {
            return;
        }

        _threadTarget = null;
        _windowThread = null;
        NotePresentedFrameLost();
        _preservingTarget = null;
        LastFrameSnapshot = null;
        _renderScene?.MarkFullyDirty();
        var stopped = retired?.Stop() ?? windowThread!.Stop();
        RenderThreadStopped = RenderThreadStopped.IsCompletedSuccessfully
            ? stopped : Task.WhenAll(RenderThreadStopped, stopped);
    }

    private bool ReleaseWorkerBeforeClose()
    {
        if ((_windowThread == null && RenderThreadStopped.IsCompleted) ||
            GraphicsFactory is not IWindowFrameDevice || ApplicationDispatcher is not IDispatcher dispatcher)
        {
            return true;
        }

        RetireThreadTarget();
        if (RenderThreadStopped.IsCompleted)
        {
            return true;
        }

        // Keep the native drawable alive through the last present without blocking the message loop.
        _closingWorker = true;
        _closeDecisionPending = true;
        _ = RenderThreadStopped.ContinueWith(_ => dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _closeDecisionPending = false;
            if (!IsClosed)
            {
                _closeApproved = true;
                Close();
            }
        }), TaskScheduler.Default);
        return false;
    }

    private bool DeferUntilWindowReleased()
    {
        if (RenderThreadStopped.IsCompleted || GraphicsFactory is not IWindowFrameDevice ||
            ApplicationDispatcher is not IDispatcher dispatcher)
        {
            return false;
        }

        // A swap already in flight must finish before another context draws this window.
        if (!_waitingForWindow)
        {
            WaitForWindowRelease(dispatcher);
        }

        return true;
    }

    private void WaitForWindowRelease(IDispatcher dispatcher)
    {
        _waitingForWindow = true;
        _ = RenderThreadStopped.ContinueWith(_ => dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _waitingForWindow = false;
            if (!IsClosed)
            {
                RequestRender();
            }
        }), TaskScheduler.Default);
    }

    private bool TryRenderThreadFrame(WindowRenderTarget target, Size clientSize)
    {
        if (_closingWorker || DeferUntilWindowReleased())
        {
            return true;
        }

        var device = GraphicsFactory as IFrameDevice;
        var windowDevice = GraphicsFactory as IWindowFrameDevice;
        if (!UseRenderThread || _threadFailed || (!_firstFrameRenderedRaised && windowDevice == null) || IsClosed ||
            AllowsTransparency || DrawsBackdropFallback || _hostedPortalRoot != null ||
            DirtyRegionOverlayEnabled || (device == null && windowDevice == null) ||
            ApplicationDispatcher is not IDispatcher dispatcher || EffectiveVisualRoot is not UIElement root ||
            target.PixelWidth <= 0 || target.PixelHeight <= 0)
        {
            RetireThreadTarget();
            return DeferUntilWindowReleased();
        }

        var key = new ThreadTargetKey(target.PixelWidth, target.PixelHeight, target.DpiScale,
            clientSize, DeviceGeneration, EffectiveOpaqueBackground);
        if ((_threadTarget != null && _threadTarget.Key != key) || (_windowThread != null && _windowThread.Key != key))
        {
            RetireThreadTarget();
            return DeferUntilWindowReleased();
        }

        // The worker replays directly to its window. A retained surface from synchronous drawing
        // no longer participates in the frame, including when its device is later lost.
        if (windowDevice != null && _retainedFrameSurface != null)
        {
            ReleaseRetainedFrameSurface();
        }

        IRenderTarget? staging = windowDevice != null ? target : AcquireRetainedFrameSurface(target);
        if (staging == null)
        {
            RetireThreadTarget();
            return DeferUntilWindowReleased();
        }

        if (staging is IPersistentFrameSurface persistent)
        {
            // Recording only needs the context state, never a cleared pixel buffer.
            persistent.PreserveContentsOnBeginFrame = true;
        }

        var active = _threadTarget;
        var ready = active?.TakeReady();
        try
        {
            if (ready == null || RenderDirtyQueue.Queued.Count != 0)
            {
                Rect? damage;
                IGraphicsContext context = windowDevice != null
                    ? _recordingState ??= new RecordingState()
                    : _retainedFrameContext ??= GraphicsFactory.CreateContext(staging);
                context.BeginFrame(staging);
                try
                {
                    _capturingThreadFrame = true;
                    damage = UpdateRetainedScene(context, staging, root, isPortal: false);
                }
                finally
                {
                    _capturingThreadFrame = false;
                    context.EndFrame();
                }

                if (key.DeviceGeneration != DeviceGeneration || IsFrameLost())
                {
                    return true;
                }

                if (_workerFrame == null || IsClosed)
                {
                    RetireThreadTarget();
                    _preservingTarget = null;
                    _renderScene?.MarkFullyDirty();
                    return DeferUntilWindowReleased();
                }

                if (windowDevice != null)
                {
                    if (_windowThread == null)
                    {
                        // The synchronous context can refer to the native surface the worker is taking over.
                        _renderContext?.Dispose();
                        _renderContext = null;
                        var create = windowDevice.CreateWindowRendererFactory(target);
                        if (create == null)
                        {
                            return false;
                        }

                        _windowThread = new WindowThreadTarget(key, create, dispatcher, OnWindowPresented);
                    }

                    // Idle pulses can revisit the same scene. A served repaint must reach the presenter
                    // even when the retained commands are identical and the snapshot can be reused.
                    if (CanWaitForWindowInvalidation && !RenderDirtyQueue.ConsumedContent &&
                        _windowThread.LastSubmitted == _workerFrame && damage is Rect area && area.IsEmpty)
                    {
                        _skippedPresents++;
                        return true;
                    }

                    if (!_windowThread.Submit(_workerFrame, ThreadFramesSubmitted + 1))
                    {
                        RetireThreadTarget();
                        return DeferUntilWindowReleased();
                    }

                    // A later exposure must survive the callback of a frame already in flight.
                    _presentedFrameLost = false;
                    ThreadFramesSubmitted++;
                    return true;
                }

                active ??= _threadTarget = CreateThreadTarget(key, device!, dispatcher);
                if (!active.Submit(_workerFrame, ThreadFramesSubmitted + 1, damage))
                {
                    RetireThreadTarget();
                    return false;
                }

                ThreadFramesSubmitted++;
            }

            if (ready == null)
            {
                return true;
            }

            try
            {
                if (!device!.TryPresent(target, ready.Surface))
                {
                    using var image = GraphicsFactory.CreateImageView(ready.Surface);
                    var output = _renderContext ??= GraphicsFactory.CreateContext(target);
                    output.BeginFrame(target);
                    try
                    {
                        output.DrawImage(image, new Rect(0, 0, clientSize.Width, clientSize.Height));
                    }
                    finally
                    {
                        output.EndFrame();
                    }
                }
            }
            finally
            {
                // Finish all native reads before the worker can reuse this surface.
                device!.FlushFrame();
            }

            if (IsFrameLost())
            {
                return true;
            }

            _presentedFrameLost = false;
            _presents++;
            ThreadFramesPresented++;
            if (ready.Partial)
            {
                ThreadPartialPresents++;
            }

            LastPresentedThreadFrame = ready.Id;
            LastRenderThreadId = active!.ThreadId;
            active.ReturnReady();
            ready = null;
            _frameEventsDue = true;
            return true;
        }
        finally
        {
            if (ready != null)
            {
                active!.ReturnReady();
            }
        }
    }

    private ThreadTarget CreateThreadTarget(ThreadTargetKey key, IFrameDevice device, IDispatcher dispatcher)
    {
        Action<int>? deliver = null;
        return new ThreadTarget(key, device.CreateWorkerFactory(), completed =>
        {
            deliver ??= CreateReadyCallback(completed);
            PostCompletion(dispatcher, deliver, 0);
        });
    }

    private Action<int> CreateReadyCallback(ThreadTarget target) => _ => OnThreadReady(target);

    private static void PostCompletion(IDispatcher dispatcher, Action<int> callback, int id)
    {
        if (dispatcher is IDispatcherCore core)
        {
            core.Post(DispatcherPriority.Render, callback, id);
        }
        else
        {
            PostWithOperation(dispatcher, callback, id);
        }
    }

    private static void PostWithOperation(IDispatcher dispatcher, Action<int> callback, int id)
        => dispatcher.BeginInvoke(DispatcherPriority.Render, () => callback(id));

    private void OnWindowPresented(WindowThreadTarget completed, int id, bool presented, Exception? error)
    {
        if (IsClosed || _windowThread != completed || completed.Key.DeviceGeneration != DeviceGeneration)
        {
            return;
        }

        if (error != null)
        {
            RenderThreadError = error;
            _threadFailed = true;
            RetireThreadTarget();
            RequestRender();
            return;
        }

        if (!presented)
        {
            // No pending frame may bypass the window's retry policy.
            completed.ResetAfterLoss();
            DiscardLostFrame();
            return;
        }

        _presents++;
        ThreadFramesPresented++;
        LastPresentedThreadFrame = id;
        LastRenderThreadId = completed.ThreadId;
        NotifyFrameRendered();
    }

    private sealed class WindowThreadTarget
    {
        private readonly FrameWorker _worker;
        private IWindowFrameRenderer? _renderer;
        private int _retired;

        internal ThreadTargetKey Key { get; }
        internal int ThreadId { get; private set; }

        internal WindowThreadTarget(ThreadTargetKey key, Func<IWindowFrameRenderer> create,
            IDispatcher dispatcher, Action<WindowThreadTarget, int, bool, Exception?> notify)
        {
            Action<int> deliver = id => notify(this, id, true, null);
            Action<int> retry = id => notify(this, id, false, null);
            Key = key;
            var viewport = LayoutRounding.SnapViewportRectToPixels(
                new Rect(0, 0, key.ClientSize.Width, key.ClientSize.Height), key.Scale);
            _worker = new FrameWorker((frame, id) =>
            {
                if (Volatile.Read(ref _retired) != 0)
                {
                    return;
                }

                bool presented;
                try
                {
                    ThreadId = Environment.CurrentManagedThreadId;
                    _renderer ??= create();
                    presented = _renderer.TryPresent(frame, key.Clear, viewport);
                }
                catch (Exception error)
                {
                    if (Interlocked.Exchange(ref _retired, 1) == 0)
                    {
                        PostFailure(id, error);
                    }

                    return;
                }

                if (!presented)
                {
                    PauseAfterLoss();
                }

                if (Volatile.Read(ref _retired) == 0)
                {
                    PostCompletion(dispatcher, presented ? deliver : retry, id);
                }
            }, () => _renderer?.Dispose());

            void PostFailure(int id, Exception error)
                => dispatcher.BeginInvoke(DispatcherPriority.Render, () => notify(this, id, false, error));
        }

        private void PauseAfterLoss() => _worker.Pause();

        internal void ResetAfterLoss()
        {
            LastSubmitted = null;
            _worker.DiscardPendingAndResume();
        }

        internal FrameSnapshot? LastSubmitted { get; private set; }

        internal bool Submit(FrameSnapshot frame, int id)
        {
            if (!_worker.TryPost(frame, id))
            {
                return false;
            }

            LastSubmitted = frame;
            return true;
        }

        internal Task Stop()
        {
            Volatile.Write(ref _retired, 1);
            return _worker.DisposeAsync().AsTask();
        }
    }

    private void OnThreadReady(ThreadTarget completed)
    {
        if (IsClosed || _threadTarget != completed || completed.Key.DeviceGeneration != DeviceGeneration)
        {
            return;
        }

        if (completed.Failure != null)
        {
            RenderThreadError = completed.Failure;
            _threadFailed = true;
            RetireThreadTarget();
        }

        if (_threadFailed || completed.HasReady)
        {
            RequestRender();
        }
    }

    internal readonly record struct ThreadTargetKey(int Width, int Height, double Scale, Size ClientSize,
        int DeviceGeneration, Color Clear);

    internal sealed class ThreadTarget
    {
        private readonly FrameWorker _worker;
        private readonly Rect _viewport;
        private readonly Func<IGraphicsFactory> _createFactory;
        private readonly Action<ThreadTarget> _notify;
        private IGraphicsFactory? _factory;
        private readonly object _gate = new();
        private const int BUFFER_COUNT = 3;
        private const double PARTIAL_AREA_LIMIT = 0.5;
        private readonly Buffer?[] _buffers = new Buffer?[BUFFER_COUNT];
        private readonly Rect?[] _damage = new Rect?[BUFFER_COUNT];
        private int _latestId;
        private Buffer? _reading;
        private Buffer? _ready;

        internal sealed class Buffer(IRenderSurface surface)
        {
            internal IRenderSurface Surface { get; } = surface;
            internal IGraphicsContext? Context { get; set; }
            internal int Id { get; set; }
            internal bool Partial { get; set; }
        }

        private int _retired;

        internal ThreadTargetKey Key { get; }
        internal int ThreadId { get; private set; }
        internal Exception? Failure { get; private set; }
        internal bool HasReady => Volatile.Read(ref _ready) != null;

        internal ThreadTarget(ThreadTargetKey key, Func<IGraphicsFactory> createFactory, Action<ThreadTarget> notify)
        {
            Key = key;
            _viewport = LayoutRounding.SnapViewportRectToPixels(
                new Rect(0, 0, key.ClientSize.Width, key.ClientSize.Height), key.Scale);
            _createFactory = createFactory;
            _notify = notify;
            _worker = new FrameWorker(Render, Release);
        }

        internal bool Submit(FrameSnapshot snapshot, int id, Rect? damage)
        {
            // An offscreen change must not enlarge a later visible update in the same buffer.
            damage = damage?.Intersect(_viewport);
            lock (_gate)
            {
                // Fold even superseded updates into each buffer's damage until that buffer is drawn.
                _latestId = id;
                for (int index = 0; index < _damage.Length; index++)
                {
                    if (_damage[index] is Rect previous && damage is Rect change)
                    {
                        _damage[index] = previous.Union(change);
                    }
                    else
                    {
                        _damage[index] = null;
                    }
                }
            }

            return _worker.TryPost(snapshot, id);
        }

        internal Buffer? TakeReady()
        {
            lock (_gate)
            {
                if (_reading != null)
                {
                    return null;
                }

                _reading = _ready;
                _ready = null;
                return _reading;
            }
        }

        internal void ReturnReady()
        {
            lock (_gate)
            {
                _reading = null;
                Monitor.Pulse(_gate);
            }
        }

        internal Task Stop()
        {
            lock (_gate)
            {
                Volatile.Write(ref _retired, 1);
                _ready = null;
            }

            return _worker.DisposeAsync().AsTask();
        }

        private Buffer GetWritableBuffer(IGraphicsFactory factory, int id, out Rect? damage)
        {
            // Only the worker chooses or allocates a writer. The UI can only take a published buffer.
            int index = 0;
            lock (_gate)
            {
                while (_buffers[index] != null && (_buffers[index] == _reading || _buffers[index] == _ready))
                {
                    index++;
                }

                // A newer submission may have landed after dequeue. Leave its damage intact.
                damage = null;
                if (id == _latestId)
                {
                    damage = _damage[index];
                    _damage[index] = default(Rect);
                }
            }

            if (_buffers[index] == null)
            {
                var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(
                    Key.Width, Key.Height, Key.Scale, hasAlpha: false));
                _buffers[index] = new Buffer(surface);
                if (surface is IPersistentFrameSurface persistent)
                {
                    persistent.PreserveContentsOnBeginFrame = true;
                }
            }

            return _buffers[index]!;
        }

        private void Replay(FrameSnapshot frame, IGraphicsFactory factory, Buffer buffer, Rect? damage)
        {
            buffer.Partial = false;
            var context = buffer.Context ??= factory.CreateContext(buffer.Surface);
            if (buffer.Surface is not IPersistentFrameSurface || context is not IOpaqueDirtyRectContext ||
                damage is Rect bounds && bounds.Width * bounds.Height >= _viewport.Width * _viewport.Height * PARTIAL_AREA_LIMIT)
            {
                damage = null;
            }

            if (RepaintsNothing(damage))
            {
                return;
            }

            context.BeginFrame(buffer.Surface);
            try
            {
                if (damage is Rect area)
                {
                    ((IOpaqueDirtyRectContext)context).ClearRectangle(area, Key.Clear);
                    buffer.Partial = true;
                }
                else
                {
                    context.Clear(Key.Clear);
                }

                context.Save();
                try
                {
                    context.SetClip(damage ?? _viewport);
                    frame.Replay(context, factory, damage);
                }
                finally
                {
                    context.Restore();
                }
            }
            finally
            {
                context.EndFrame();
            }

            ((IFrameDevice)factory).FlushFrame();
        }

        private void Render(FrameSnapshot frame, int id)
        {
            if (Failure != null)
            {
                return;
            }

            try
            {
                ThreadId = Environment.CurrentManagedThreadId;
                _factory ??= _createFactory();
                var buffer = GetWritableBuffer(_factory, id, out var damage);
                Replay(frame, _factory, buffer, damage);
                buffer.Id = id;
                bool notify;
                lock (_gate)
                {
                    if (_retired != 0)
                    {
                        return;
                    }

                    notify = _ready == null;
                    _ready = buffer;
                }

                if (notify)
                {
                    _notify(this);
                }
            }
            catch (Exception error)
            {
                Failure = error;
                if (Volatile.Read(ref _retired) == 0)
                {
                    _notify(this);
                }
            }
        }

        private void Release()
        {
            try
            {
                lock (_gate)
                {
                    while (_reading != null)
                    {
                        Monitor.Wait(_gate);
                    }
                }

                foreach (var buffer in _buffers)
                {
                    try
                    {
                        buffer?.Context?.Dispose();
                    }
                    finally
                    {
                        buffer?.Surface.Dispose();
                    }
                }
            }
            finally
            {
                _factory?.Dispose();
            }
        }
    }
}

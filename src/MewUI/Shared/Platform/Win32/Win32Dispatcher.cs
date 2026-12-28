using Aprillz.MewUI.Native;
using Aprillz.MewUI.Native.Constants;

namespace Aprillz.MewUI.Platform.Win32;

/// <summary>
/// Dispatcher for the Win32 message loop: work is marshalled to the UI thread through a window message
/// and timers run on the window's timer queue.
/// </summary>
public sealed class Win32Dispatcher : SynchronizationContext, IDispatcher, IDispatcherCore
{
    private readonly DispatcherQueue _queue = new();
    // Keyed by the int counter the ids come from: a dictionary over nuint keys would be compiled for this one use.
    private readonly Dictionary<int, Action> _timerCallbacks = new();
    private readonly nint _hwnd;
    private readonly int _mainThreadId;
    private int _nextTimerId;
    private int _invokeRequested;

    internal const uint WM_INVOKE = WindowMessages.WM_USER + 1;

    // Timer ids count up from 1, so the highest one is free.
    private const nuint RESUME_TIMER_ID = uint.MaxValue;

    internal Win32Dispatcher(nint hwnd)
    {
        _hwnd = hwnd;
        _mainThreadId = Environment.CurrentManagedThreadId;
    }

    /// <inheritdoc/>
    public bool IsOnUIThread => Environment.CurrentManagedThreadId == _mainThreadId;

    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        _queue.EnqueueCallback(DispatcherPriority.Normal, d, state);
        RequestInvoke();
    }

    /// <inheritdoc/>
    public override void Send(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);

        if (IsOnUIThread)
        {
            d(state);
            return;
        }

        using var signal = new ManualResetEventSlim(false);
        _queue.EnqueueCallback(DispatcherPriority.Normal, d, state, signal);
        RequestInvoke();
        signal.Wait();
    }

    /// <inheritdoc/>
    void IDispatcherCore.Post(DispatcherPriority priority, Action<int> callback, int sequence)
    {
        _queue.Enqueue(priority, callback, sequence);
        RequestInvoke();
    }

    /// <inheritdoc/>
    public DispatcherOperation BeginInvoke(Action action)
        => BeginInvoke(DispatcherPriority.Normal, action);

    /// <inheritdoc/>
    public DispatcherOperation BeginInvoke(DispatcherPriority priority, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var op = _queue.EnqueueWithOperation(priority, action);
        RequestInvoke();
        return op;
    }

    /// <summary>
    /// Posts <paramref name="action"/> to the UI thread unless an item with the same <paramref name="mergeKey"/>
    /// is already pending; returns whether it was enqueued.
    /// </summary>
    public bool PostMerged(DispatcherMergeKey mergeKey, Action action, DispatcherPriority priority)
    {
        if (!_queue.EnqueueMerged(priority, mergeKey, action))
        {
            return false;
        }

        RequestInvoke();
        return true;
    }

    /// <inheritdoc/>
    public void Invoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsOnUIThread)
            action();
        else
            Send(static state => ((Action)state!)(), action);
    }

    /// <summary>Schedules <paramref name="action"/> on the UI thread after <paramref name="dueTime"/>; disposing the result cancels it.</summary>
    public IDisposable Schedule(TimeSpan dueTime, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (dueTime < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(dueTime), dueTime, "DueTime must be non-negative.");
        }

        nuint timerId = IsOnUIThread ? ScheduleOnUiThread(dueTime, action) : ScheduleFromOtherThread(dueTime, action);
        return new TimerHandle(this, timerId);
    }

    private nuint ScheduleFromOtherThread(TimeSpan dueTime, Action action)
    {
        nuint timerId = 0;
        Invoke(() => timerId = ScheduleOnUiThread(dueTime, action));
        return timerId;
    }

    private nuint ScheduleOnUiThread(TimeSpan dueTime, Action action)
    {
        // Clamp to Win32 timer resolution (milliseconds).
        uint ms = dueTime == TimeSpan.Zero ? 1u : (uint)Math.Max(1, Math.Min(dueTime.TotalMilliseconds, uint.MaxValue));

        int key = unchecked(++_nextTimerId);
        nuint id = (nuint)key;
        _timerCallbacks[key] = action;

        // WM_TIMER will keep firing until killed.
        if (User32.SetTimer(_hwnd, id, ms, 0) == 0)
        {
            _timerCallbacks.Remove(key);
            throw new InvalidOperationException("SetTimer failed.");
        }

        return id;
    }

    internal bool ProcessTimer(nuint timerId)
    {
        if (timerId == RESUME_TIMER_ID)
        {
            ResumeDeferredWork();
            return true;
        }

        int key = unchecked((int)timerId);
        if (!_timerCallbacks.TryGetValue(key, out var callback))
        {
            return false;
        }

        // Kill first (WM_TIMER repeats).
        _timerCallbacks.Remove(key);
        User32.KillTimer(_hwnd, timerId);

        callback();
        return true;
    }

    private void CancelTimer(nuint timerId)
    {
        if (timerId == 0)
        {
            return;
        }

        if (!IsOnUIThread)
        {
            CancelFromOtherThread(timerId);
            return;
        }

        if (_timerCallbacks.Remove(unchecked((int)timerId)))
        {
            User32.KillTimer(_hwnd, timerId);
        }
    }

    private void CancelFromOtherThread(nuint timerId)
        => BeginInvoke(() => CancelTimer(timerId));

    /// <summary>Processes a batch of queued work items on the UI thread.</summary>
    public void ProcessWorkItems()
    {
        // The posted wake message comes ahead of input, so it must not carry on with work that was left for input.
        ProcessWorkItems(HasDeferredWork ? TimeSpan.Zero : DispatcherQueue.BackgroundSlice);
    }

    /// <summary>Whether background work was left for after input and rendering.</summary>
    internal bool HasDeferredWork { get; private set; }

    /// <summary>Carries on with background work; called when no message is waiting.</summary>
    internal void ResumeDeferredWork() => ProcessWorkItems(DispatcherQueue.BackgroundSlice);

    private void ProcessWorkItems(TimeSpan backgroundSlice)
    {
        bool deferred = _queue.Process(backgroundSlice);
        if (deferred == HasDeferredWork)
        {
            return;
        }

        HasDeferredWork = deferred;
        if (deferred)
        {
            // A native modal loop does not run the host loop, but it delivers timers, after input and painting.
            _ = User32.SetTimer(_hwnd, RESUME_TIMER_ID, 1, 0);
        }
        else
        {
            User32.KillTimer(_hwnd, RESUME_TIMER_ID);
        }
    }

    internal void ClearInvokeRequest()
        => Interlocked.Exchange(ref _invokeRequested, 0);

    private void RequestInvoke()
    {
        if (_hwnd == 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _invokeRequested, 1) == 0)
        {
            User32.PostMessage(_hwnd, WM_INVOKE, 0, 0);
        }
    }

    private sealed class TimerHandle : IRearmableTimer
    {
        private Win32Dispatcher? _dispatcher;
        private nuint _timerId;

        public TimerHandle(Win32Dispatcher dispatcher, nuint timerId)
        {
            _dispatcher = dispatcher;
            _timerId = timerId;
        }

        public void Rearm(TimeSpan dueTime, Action action)
        {
            if (_dispatcher != null)
            {
                _timerId = _dispatcher.ScheduleOnUiThread(dueTime, action);
            }
        }

        public void Dispose()
        {
            var dispatcher = Interlocked.Exchange(ref _dispatcher, null);
            if (dispatcher == null)
            {
                return;
            }

            var id = Interlocked.Exchange(ref _timerId, 0);
            dispatcher.CancelTimer(id);
        }
    }
}

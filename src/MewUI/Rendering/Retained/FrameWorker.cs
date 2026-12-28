namespace Aprillz.MewUI.Rendering.Retained;

/// <summary>Replays one target's frames on a dedicated thread, keeping only the newest pending frame.</summary>
internal sealed class FrameWorker : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Action<FrameSnapshot, int> _render;
    private int _pendingId;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FrameSnapshot? _pending;
    private bool _stopping;
    private bool _paused;

    private readonly Action? _release;

    internal FrameWorker(Action<FrameSnapshot> render)
        : this(render == null ? throw new ArgumentNullException(nameof(render)) : (frame, _) => render(frame), null)
    {
    }

    internal FrameWorker(Action<FrameSnapshot, int> render, Action? release)
    {
        ArgumentNullException.ThrowIfNull(render);
        _render = render;
        _release = release;
        new Thread(Run) { IsBackground = true, Name = "MewUI Render" }.Start();
    }

    /// <summary>Completes on shutdown or faults with the render callback's exception.</summary>
    internal Task Completion => _stopped.Task;

    /// <summary>Replaces the pending frame without waiting for the current replay.</summary>
    internal bool TryPost(FrameSnapshot frame, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (_gate)
        {
            if (_stopping)
            {
                return false;
            }

            frame.AcquireRead();
            _pending?.ReleaseRead();
            _pending = frame;
            _pendingId = id;
            Monitor.Pulse(_gate);
            return true;
        }
    }

    /// <summary>Discards pending work and completes after the active replay returns.</summary>
    public ValueTask DisposeAsync()
    {
        Stop();
        return new ValueTask(Completion);
    }

    private void Stop()
    {
        lock (_gate)
        {
            _stopping = true;
            _pending?.ReleaseRead();
            _pending = null;
            Monitor.Pulse(_gate);
        }
    }

    /// <summary>Prevents another replay until the owner has handled a failed presentation.</summary>
    internal void Pause()
    {
        lock (_gate)
        {
            _paused = true;
        }
    }

    /// <summary>Discards frames queued before recovery so that only a fresh submission can resume drawing.</summary>
    internal void DiscardPendingAndResume()
    {
        lock (_gate)
        {
            _pending?.ReleaseRead();
            _pending = null;
            _paused = false;
        }
    }

    private FrameSnapshot? Take(out int id)
    {
        lock (_gate)
        {
            while (!_stopping && (_paused || _pending == null))
            {
                Monitor.Wait(_gate);
            }

            id = _pendingId;
            var frame = _pending;
            _pending = null;
            return frame;
        }
    }

    private void Run()
    {
        try
        {
            try
            {
                while (Take(out int id) is FrameSnapshot frame)
                {
                    try
                    {
                        _render(frame, id);
                    }
                    finally
                    {
                        frame.ReleaseRead();
                    }
                }
            }
            finally
            {
                _release?.Invoke();
            }

            _stopped.SetResult();
        }
        catch (Exception error)
        {
            Stop();
            _stopped.SetException(error);
        }
    }
}

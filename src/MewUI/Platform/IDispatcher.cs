namespace Aprillz.MewUI;

/// <summary>
/// Defines the relative priority used by <see cref="IDispatcher"/> when ordering work items.
/// Higher values run first.
/// </summary>
public enum DispatcherPriority
{
    /// <summary>
    /// Lowest priority work that should only run when idle.
    /// </summary>
    Idle = 0,

    /// <summary>
    /// Background work that should not block interactive UI.
    /// </summary>
    Background = 1,

    /// <summary>
    /// Rendering work (invalidate/paint).
    /// </summary>
    Render = 2,

    /// <summary>
    /// Layout processing (measure/arrange).
    /// </summary>
    Layout = 3,

    /// <summary>
    /// Input processing (mouse/keyboard).
    /// </summary>
    Input = 4,

    /// <summary>
    /// Default priority for <see cref="IDispatcher.BeginInvoke(Action)"/> and
    /// <see cref="SynchronizationContext.Post"/>.
    /// Matches WPF DispatcherPriority.Normal semantics.
    /// </summary>
    Normal = 5,
}

/// <summary>
/// Identifies a merge bucket for merged dispatcher posts.
/// </summary>
public sealed class DispatcherMergeKey
{
    /// <summary>
    /// Gets the associated priority for this merge key (diagnostics only).
    /// </summary>
    public DispatcherPriority Priority { get; }

    internal DispatcherMergeKey(DispatcherPriority priority)
    {
        Priority = priority;
    }

    /// <inheritdoc/>
    public override string ToString() => $"DispatcherMergeKey({Priority})";
}

/// <summary>
/// Represents the status of a <see cref="DispatcherOperation"/>.
/// </summary>
public enum DispatcherOperationStatus
{
    /// <summary>The operation is queued and has not started.</summary>
    Pending,
    /// <summary>The operation is currently executing.</summary>
    Executing,
    /// <summary>The operation has completed.</summary>
    Completed,
    /// <summary>The operation was aborted before execution.</summary>
    Aborted,
    /// <summary>The operation's callback threw; see <see cref="DispatcherOperation.Exception"/>.</summary>
    Faulted,
}

/// <summary>
/// Represents an asynchronous operation dispatched via <see cref="IDispatcher.BeginInvoke(Action)"/>.
/// </summary>
public sealed class DispatcherOperation
{
    private int _status;
    private volatile DispatcherPriority _priority;
    private Action? _action;
    private Exception? _exception;


    internal DispatcherOperation(DispatcherPriority priority, Action action)
    {
        _priority = priority;
        _action = action;
        _status = (int)DispatcherOperationStatus.Pending;
    }


    /// <summary>
    /// Gets or sets the priority of this operation.
    /// Setting the priority while <see cref="Status"/> is <see cref="DispatcherOperationStatus.Pending"/>
    /// causes the work item to be moved to the appropriate queue on the next processing cycle.
    /// Changes after execution has started are ignored.
    /// </summary>
    public DispatcherPriority Priority
    {
        get => _priority;
        set
        {
            if (Status == DispatcherOperationStatus.Pending)
            {
                _priority = value;
            }
        }
    }

    /// <summary>
    /// Gets the current status of this operation.
    /// </summary>
    public DispatcherOperationStatus Status => (DispatcherOperationStatus)Volatile.Read(ref _status);

    /// <summary>
    /// Gets the exception thrown by the callback when <see cref="Status"/> is
    /// <see cref="DispatcherOperationStatus.Faulted"/>; otherwise <see langword="null"/>.
    /// </summary>
    public Exception? Exception => _exception;

    /// <summary>
    /// Attempts to abort the operation. Returns <see langword="true"/> if the operation
    /// was successfully cancelled before execution; otherwise <see langword="false"/>.
    /// </summary>
    public bool Abort()
    {
        if (Interlocked.CompareExchange(
                ref _status,
                (int)DispatcherOperationStatus.Aborted,
                (int)DispatcherOperationStatus.Pending) != (int)DispatcherOperationStatus.Pending)
        {
            return false;
        }

        Interlocked.Exchange(ref _action, null);
        return true;
    }

    internal bool TryMarkExecuting()
        => Interlocked.CompareExchange(
            ref _status,
            (int)DispatcherOperationStatus.Executing,
            (int)DispatcherOperationStatus.Pending) == (int)DispatcherOperationStatus.Pending;

    internal Action TakeActionForExecution()
        => Interlocked.Exchange(ref _action, null)
            ?? throw new InvalidOperationException("Dispatcher operation action was not available after execution started.");

    internal void MarkCompleted()
    {
        bool completed = Interlocked.CompareExchange(
            ref _status,
            (int)DispatcherOperationStatus.Completed,
            (int)DispatcherOperationStatus.Executing) == (int)DispatcherOperationStatus.Executing;

        if (!completed && Status != DispatcherOperationStatus.Aborted)
        {
            throw new InvalidOperationException($"Cannot complete dispatcher operation from state {Status}.");
        }
    }

    internal void MarkFaulted(Exception exception)
    {
        // Publish the exception before the status flips so a reader that observes Faulted sees it
        // (the CompareExchange below is a full barrier).
        _exception = exception;

        bool faulted = Interlocked.CompareExchange(
            ref _status,
            (int)DispatcherOperationStatus.Faulted,
            (int)DispatcherOperationStatus.Executing) == (int)DispatcherOperationStatus.Executing;

        if (!faulted)
        {
            throw new InvalidOperationException($"Cannot fault dispatcher operation from state {Status}.");
        }
    }
}

/// <summary>
/// UI-thread dispatcher used to schedule work items and timers.
/// Platform hosts typically create one dispatcher per window handle.
/// </summary>
public interface IDispatcher
{
    /// <summary>
    /// Gets whether the caller is currently running on the UI thread.
    /// </summary>
    bool IsOnUIThread { get; }

    /// <summary>
    /// Asynchronously executes an action on the UI thread at the default priority.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <returns>A handle that can be used to abort the operation.</returns>
    DispatcherOperation BeginInvoke(Action action);

    /// <summary>
    /// Asynchronously executes an action on the UI thread at the specified priority.
    /// </summary>
    /// <param name="priority">Work item priority.</param>
    /// <param name="action">The action to execute.</param>
    /// <returns>A handle that can be used to abort the operation.</returns>
    DispatcherOperation BeginInvoke(DispatcherPriority priority, Action action);

    /// <summary>
    /// Executes an action synchronously on the UI thread.
    /// If called from the UI thread, the action runs immediately.
    /// If called from another thread, blocks until the action completes.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    void Invoke(Action action);

}

/// <summary>Rearms an elapsed one-shot timer whose owner serializes rearming and disposal.</summary>
internal interface IRearmableTimer : IDisposable
{
    void Rearm(TimeSpan dueTime, Action action);
}

/// <summary>
/// Internal dispatcher operations used by the framework infrastructure.
/// </summary>
internal interface IDispatcherCore
{
    /// <summary>Queues a callback with a sequence number when no operation handle is needed.</summary>
    void Post(DispatcherPriority priority, Action<int> callback, int sequence)
        => ((IDispatcher)this).BeginInvoke(priority, () => callback(sequence));

    /// <summary>
    /// Posts an action to the UI thread, merging duplicates by <paramref name="mergeKey"/>.
    /// If an item with the same key is already pending, the action is not enqueued.
    /// </summary>
    bool PostMerged(DispatcherMergeKey mergeKey, Action action, DispatcherPriority priority);

    /// <summary>
    /// Processes a batch of queued work items.
    /// </summary>
    void ProcessWorkItems();

    /// <summary>
    /// Schedules an action to run on the UI thread after <paramref name="dueTime"/>.
    /// </summary>
    /// <param name="dueTime">Time to wait before running the action.</param>
    /// <param name="action">The action to execute.</param>
    /// <returns>A handle that cancels the scheduled action when disposed.</returns>
    IDisposable Schedule(TimeSpan dueTime, Action action);
}

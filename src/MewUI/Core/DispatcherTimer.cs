namespace Aprillz.MewUI;

/// <summary>
/// UI-thread timer that raises <see cref="Tick"/> on the application's dispatcher.
/// </summary>
public sealed class DispatcherTimer : IDisposable
{
    private readonly object _gate = new();
    private Registration? _scheduled;

    private sealed class Registration
    {
        private readonly DispatcherTimer _timer;
        private readonly Action _callback;
        internal readonly IDispatcherCore Dispatcher;
        internal IDisposable? Handle;
        internal bool Firing;

        internal Registration(DispatcherTimer timer, IDispatcherCore dispatcher)
        {
            Dispatcher = dispatcher;
            _timer = timer;
            _callback = Fire;
        }

        private void Fire() => _timer.OnTick(this);

        internal void Arm(TimeSpan delay)
        {
            if (Handle is IRearmableTimer timer)
            {
                timer.Rearm(delay, _callback);
            }
            else
            {
                Handle?.Dispose();
                Handle = Dispatcher.Schedule(delay, _callback);
            }
        }

        internal void Dispose() => Handle?.Dispose();
    }

    private TimeSpan _interval = TimeSpan.FromMilliseconds(1000);
    private bool _isEnabled;
    private bool _subscribedToDispatcherChanged;

    /// <summary>
    /// Creates a stopped timer with a one second interval.
    /// </summary>
    public DispatcherTimer() { }

    /// <summary>
    /// Creates a stopped timer with the given interval.
    /// </summary>
    public DispatcherTimer(TimeSpan interval)
    {
        Interval = interval;
    }

    /// <summary>
    /// Occurs when the timer interval elapses on the UI dispatcher.
    /// </summary>
    public event Action? Tick;

    /// <summary>
    /// Gets whether the timer is currently running.
    /// </summary>
    public bool IsEnabled
    {
        get
        {
            lock (_gate)
            {
                return _isEnabled;
            }
        }
    }

    /// <summary>
    /// Gets or sets the time between <see cref="Tick"/> events.
    /// </summary>
    public TimeSpan Interval
    {
        get
        {
            lock (_gate)
            {
                return _interval;
            }
        }
        set
        {
            if (value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Interval must be greater than zero.");
            }

            lock (_gate)
            {
                _interval = value;
                if (!_isEnabled || _scheduled?.Firing == true)
                {
                    return;
                }
            }

            // The dispatcher may be waiting for this lock when a background caller changes the interval.
            var dispatcher = TryGetDispatcher();
            if (dispatcher != null)
            {
                if (dispatcher.IsOnUIThread)
                    Reschedule();
                else
                    dispatcher.Invoke(Reschedule);
            }
        }
    }

    /// <summary>
    /// Starts the timer, deferring the first tick until the application dispatcher is available.
    /// </summary>
    public void Start()
    {
        var dispatcher = TryGetDispatcher();
        if (dispatcher == null || dispatcher.IsOnUIThread)
            StartOnDispatcher();
        else
            dispatcher.Invoke(StartOnDispatcher);
    }

    private void StartOnDispatcher()
    {
        lock (_gate)
        {
            if (_isEnabled)
                return;

            _isEnabled = true;
            if (TryGetDispatcher() is IDispatcherCore dispatcher)
            {
                UnsubscribeFromDispatcherChanged();
                Schedule(dispatcher);
            }
            else
            {
                SubscribeToDispatcherChanged();
            }
        }
    }

    /// <summary>Stops the timer and cancels any scheduled tick.</summary>
    public void Stop()
    {
        var dispatcher = TryGetDispatcher();
        if (dispatcher == null || dispatcher.IsOnUIThread)
            StopOnDispatcher();
        else
            dispatcher.Invoke(StopOnDispatcher);
    }

    private void StopOnDispatcher()
    {
        lock (_gate)
        {
            _isEnabled = false;
            UnsubscribeFromDispatcherChanged();
            _scheduled?.Dispose();
            _scheduled = null;
        }
    }

    private void Schedule(IDispatcherCore dispatcher)
    {
        // A callback already dequeued by the dispatcher can outlive cancellation.
        _scheduled?.Dispose();
        _scheduled = new Registration(this, dispatcher);
        _scheduled.Arm(_interval);
    }

    private void OnTick(Registration registration)
    {
        lock (_gate)
        {
            if (!_isEnabled || _scheduled != registration || registration.Firing)
                return;

            if (!ReferenceEquals(TryGetDispatcher(), registration.Dispatcher))
            {
                StopOnDispatcher();
                return;
            }

            registration.Firing = true;
        }

        bool completed = false;
        try
        {
            Tick?.Invoke();
            completed = true;
        }
        finally
        {
            lock (_gate)
            {
                registration.Firing = false;
                // Stop followed by Start in the handler already installed the next registration.
                if (_scheduled == registration)
                {
                    if (completed && _isEnabled)
                    {
                        registration.Arm(_interval);
                    }
                    else
                    {
                        StopOnDispatcher();
                    }
                }
            }
        }
    }

    private void Reschedule()
    {
        lock (_gate)
        {
            if (_isEnabled && _scheduled?.Firing != true && TryGetDispatcher() is IDispatcherCore dispatcher)
                Schedule(dispatcher);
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
            // A failed startup must not leave this subscription active for a later runtime.
            StopOnDispatcher();
        }
        else if (dispatcher.IsOnUIThread)
        {
            StartPendingTimer();
        }
        else
        {
            dispatcher.Invoke(StartPendingTimer);
        }
    }

    private void StartPendingTimer()
    {
        lock (_gate)
        {
            if (!_isEnabled || _scheduled != null || TryGetDispatcher() is not IDispatcherCore dispatcher)
                return;

            UnsubscribeFromDispatcherChanged();
            Schedule(dispatcher);
        }
    }

    private static IDispatcher? TryGetDispatcher()
    {
        if (!Application.IsRunning)
        {
            return null;
        }

        return Application.Current.Dispatcher;
    }

    /// <summary>
    /// Stops the timer.
    /// </summary>
    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}

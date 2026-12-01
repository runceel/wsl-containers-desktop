namespace WslContainersDesktop_App.State;

/// <summary>
/// Holds a cached immutable snapshot and subscriptions for a pure reducer.
/// Notifications invalidate the view; listeners reread the snapshot, not a specific transition.
/// Runtime owners serialize UI mutations on the UI dispatcher.
/// </summary>
public sealed class StateStore<TState, TAction>
    where TState : class
{
    private readonly object _gate = new();
    private readonly Func<TState, TAction, TState> _reducer;
    private readonly List<Subscription> _subscriptions = [];
    private TState _snapshot;

    /// <summary>
    /// Creates a store whose reducer returns immutable snapshots.
    /// </summary>
    public StateStore(TState initialState, Func<TState, TAction, TState> reducer)
    {
        _snapshot = initialState ?? throw new ArgumentNullException(nameof(initialState));
        _reducer = reducer ?? throw new ArgumentNullException(nameof(reducer));
    }

    /// <summary>
    /// Gets the current cached snapshot.
    /// </summary>
    public TState GetSnapshot()
    {
        lock (_gate)
        {
            return _snapshot;
        }
    }

    /// <summary>
    /// Subscribes to snapshot changes and returns an idempotent unsubscribe action.
    /// </summary>
    public Action Subscribe(Action listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        var subscription = new Subscription(listener);
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        return () =>
        {
            lock (_gate)
            {
                subscription.Deactivate();
                _subscriptions.Remove(subscription);
            }
        };
    }

    /// <summary>
    /// Applies an action through the reducer.
    /// </summary>
    public void Dispatch(TAction action)
    {
        Subscription[] subscriptions;
        lock (_gate)
        {
            TState next = _reducer(_snapshot, action)
                ?? throw new InvalidOperationException("The reducer returned a null snapshot.");
            if (EqualityComparer<TState>.Default.Equals(_snapshot, next))
            {
                return;
            }

            _snapshot = next;
            subscriptions = _subscriptions.ToArray();
        }

        List<Exception>? failures = null;
        foreach (Subscription subscription in subscriptions)
        {
            try
            {
                subscription.Notify();
            }
            catch (Exception error)
            {
                (failures ??= []).Add(error);
            }
        }

        if (failures is not null)
        {
            throw new AggregateException("State change listeners failed.", failures);
        }
    }

    private sealed class Subscription(Action listener)
    {
        private Action? _listener = listener;

        public void Notify() => Volatile.Read(ref _listener)?.Invoke();

        public void Deactivate() => Interlocked.Exchange(ref _listener, null);
    }
}

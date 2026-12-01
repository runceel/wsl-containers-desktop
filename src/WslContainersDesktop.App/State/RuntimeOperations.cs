namespace WslContainersDesktop_App.State;

/// <summary>Owns keyed asynchronous operations and their terminal cancellation.</summary>
internal sealed class RuntimeOperations
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Dictionary<string, TaskCompletionSource> _active = new(StringComparer.Ordinal);
    private readonly HashSet<Exception> _ownedFailures = new(ReferenceEqualityComparer.Instance);
    private readonly CancellationToken _token;
    private TaskCompletionSource? _shutdown;

    internal RuntimeOperations() => _token = _cancellation.Token;

    internal bool IsShuttingDown
    {
        get { lock (_gate) { return _shutdown is not null; } }
    }

    /// <summary>Runs a unique operation key until completion.</summary>
    internal Task RunAsync(string key, Func<CancellationToken, Task> operation)
    {
        TaskCompletionSource completion;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_shutdown is not null, this);
            if (_active.ContainsKey(key))
            {
                return Task.CompletedTask;
            }
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _active.Add(key, completion);
        }

        _ = ExecuteAsync(key, operation, completion);
        return completion.Task;
    }

    /// <summary>Cancels and joins every owned operation.</summary>
    internal Task ShutdownAsync()
    {
        TaskCompletionSource completion;
        Task[] pending;
        lock (_gate)
        {
            if (_shutdown is not null) return _shutdown.Task;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdown = completion;
            pending = _active.Values.Select(value => value.Task).ToArray();
        }
        _ = StopAsync(pending, completion);
        return completion.Task;
    }

    internal async Task RunFromUiAsync(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception error) when (IsOwnedShutdownFailure(error))
        {
            // The terminal owner observes late failures; UI callbacks only discard owned cancellation.
        }
    }

    private bool IsOwnedShutdownFailure(Exception error)
    {
        lock (_gate)
        {
            return _shutdown is not null
                && ((error is ObjectDisposedException disposed && disposed.ObjectName == typeof(RuntimeOperations).FullName)
                    || (error is OperationCanceledException canceled && canceled.CancellationToken == _token)
                    || _ownedFailures.Contains(error));
        }
    }

    private async Task ExecuteAsync(string key, Func<CancellationToken, Task> operation, TaskCompletionSource completion)
    {
        Exception? failure = null;
        bool canceled = false;
        try
        {
            await operation(_token).ConfigureAwait(false);
            _token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException error) when (_token.IsCancellationRequested && error.CancellationToken == _token)
        {
            canceled = true;
        }
        catch (Exception error)
        {
            failure = error;
        }

        lock (_gate)
        {
            _active.Remove(key);
            if (failure is not null)
            {
                if (_shutdown is not null) _ownedFailures.Add(failure);
                completion.TrySetException(failure);
            }
            else if (canceled)
            {
                completion.TrySetCanceled(_token);
            }
            else
            {
                completion.TrySetResult();
            }
        }
    }

    private async Task StopAsync(Task[] pending, TaskCompletionSource completion)
    {
        List<Exception> failures = [];
        try { _cancellation.Cancel(); } catch (Exception error) { failures.Add(error); }
        foreach (Task operation in pending)
        {
            try { await operation.ConfigureAwait(false); }
            catch (OperationCanceledException error) when (operation.IsCanceled
                && _token.IsCancellationRequested && error.CancellationToken == _token) { }
            catch (Exception error) { failures.Add(error); }
        }
        try { _cancellation.Dispose(); } catch (Exception error) { failures.Add(error); }
        if (failures.Count == 0) completion.TrySetResult();
        else completion.TrySetException(failures.Count == 1 ? failures[0] : new AggregateException("Runtime shutdown failed.", failures));
    }
}

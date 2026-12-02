using System.Collections.Immutable;
using WslContainersDesktop.Application.Exceptions;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>Owns container list queries and resource-keyed lifecycle operations.</summary>
public sealed class ContainerListRuntime(IContainerManagementService service, IUiDispatcher? dispatcher = null)
{
    private readonly RuntimeOperations _operations = new();
    private readonly IUiDispatcher _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
    private readonly object _stateGate = new();
    private readonly Dictionary<string, Container> _failedDeletes = new(StringComparer.Ordinal);
    private long _requestId;
    private long _operationId;
    private long _mutationEpoch;
    private int _mutations;
    private bool _reloadPending;

    /// <summary>Gets shared immutable container listing state.</summary>
    public StateStore<ContainerListState, ContainerListAction> Store { get; } = new(new(), ContainerListReducer.Reduce);
    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;
    /// <summary>Refreshes authoritative container rows.</summary>
    public Task RefreshAsync() => _operations.RunAsync(
        $"refresh:{Interlocked.Increment(ref _operationId)}", token => QueryAsync(token));
    /// <summary>Starts a stopped container by ID.</summary>
    public Task StartAsync(string id) => ExecuteAsync(id, ContainerRowOperation.Starting);
    /// <summary>Stops a running container by ID.</summary>
    public Task StopAsync(string id) => ExecuteAsync(id, ContainerRowOperation.Stopping);
    /// <summary>Restarts a running container by ID.</summary>
    public Task RestartAsync(string id) => ExecuteAsync(id, ContainerRowOperation.Restarting);
    /// <summary>Deletes a stopped container after UI confirmation.</summary>
    public Task DeleteAsync(string id) => ExecuteAsync(id, ContainerRowOperation.Deleting);
    /// <summary>Executes a confirmed start/stop snapshot after validating live selection and state.</summary>
    public Task ExecuteBulkAsync(ContainerBulkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Operation is not (ContainerRowOperation.Starting or ContainerRowOperation.Stopping))
            throw new ArgumentOutOfRangeException(nameof(request), "Only bulk start and stop are supported.");
        return _operations.RunAsync("bulk", token => ExecuteBulkCoreAsync(request, token));
    }
    /// <summary>Cancels and joins all owned work.</summary>
    public Task ShutdownAsync() => _operations.ShutdownAsync();
    /// <summary>Observes UI work with the terminal owner's error boundary.</summary>
    public Task RunFromUiAsync(Func<Task> operation) => _operations.RunFromUiAsync(operation);

    private Task ExecuteAsync(string id, ContainerRowOperation operation)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return _operations.RunAsync($"container:{id}", token => ExecuteCoreAsync(id, operation, token));
    }

    private async Task ExecuteBulkCoreAsync(ContainerBulkRequest request, CancellationToken token)
    {
        bool approvedSelection = false;
        await OnUiAsync(() =>
        {
            approvedSelection = request.SelectionRevision == Store.GetSnapshot().SelectionRevision;
            Store.Dispatch(new ContainerListAction.BulkStarted());
        }, token).ConfigureAwait(false);
        try
        {
            foreach (Container target in request.Rows.DistinctBy(row => row.Id))
            {
                var result = new ContainerBulkResult(target, ContainerBulkOutcome.Skipped);
                bool eligible = false;
                await OnUiAsync(() =>
                {
                    ContainerListState state = Store.GetSnapshot();
                    Container? live = state.VisibleContainers.FirstOrDefault(row => row.Id == target.Id);
                    eligible = approvedSelection && state.SelectedIds.Contains(target.Id)
                        && live is not null && ContainerIdentity.Key(live) == ContainerIdentity.Key(target)
                        && !state.PendingOperations.ContainsKey(target.Id) && IsAllowed(live, request.Operation);
                }, token).ConfigureAwait(false);
                if (eligible)
                    await _operations.RunAsync($"container:{target.Id}", async innerToken =>
                    {
                        result = await ExecuteCoreAsync(target.Id, request.Operation, innerToken, target).ConfigureAwait(false) ?? result;
                    }).ConfigureAwait(false);
                await OnUiAsync(() => Store.Dispatch(new ContainerListAction.BulkResultAdded(result)), token).ConfigureAwait(false);
            }
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                // Keep batch ownership through resynchronization so another dispatch cannot race the final query.
                await QueryAsync(token, recovery: true).ConfigureAwait(false);
                await OnUiAsync(() =>
                {
                    _reloadPending = false;
                    Store.Dispatch(new ContainerListAction.BulkFinished());
                }, token).ConfigureAwait(false);
            }
        }
    }

    private async Task QueryAsync(CancellationToken token, bool recovery = false)
    {
        long request = 0;
        long epoch = 0;
        long errorRevision = 0;
        await OnUiAsync(() =>
        {
            request = ++_requestId;
            epoch = _mutationEpoch;
            errorRevision = Store.GetSnapshot().ErrorRevision;
            if (_mutations > 0) _reloadPending = true;
            Store.Dispatch(new ContainerListAction.LoadStarted());
        }, token).ConfigureAwait(false);
        try
        {
            IReadOnlyList<Container> result = await service.GetContainersAsync(token).ConfigureAwait(false);
            ImmutableArray<Container> rows = result.ToImmutableArray();
            await OnUiAsync(() =>
            {
                if (request != _requestId || epoch != _mutationEpoch) return;
                Store.Dispatch(new ContainerListAction.Loaded(rows,
                    ClearError: !recovery && Store.GetSnapshot().ErrorRevision == errorRevision));
                ResolveFailedDeletes(authoritative: true);
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            if (recovery)
                System.Diagnostics.Trace.TraceError("Container list resynchronization failed: {0}", error);
            await OnUiAsync(() =>
            {
                if (request != _requestId || epoch != _mutationEpoch) return;
                if (!recovery) Store.Dispatch(new ContainerListAction.Failed(error.Message));
                ResolveFailedDeletes(authoritative: false);
            }, token).ConfigureAwait(false);
        }
        finally
        {
            if (!token.IsCancellationRequested)
                await OnUiAsync(() =>
                {
                    if (request == _requestId) Store.Dispatch(new ContainerListAction.LoadFinished());
                }, token).ConfigureAwait(false);
        }
    }

    private async Task<ContainerBulkResult?> ExecuteCoreAsync(string id, ContainerRowOperation operation, CancellationToken token,
        Container? bulkTarget = null)
    {
        Container? original = null;
        long errorRevision = 0;
        bool started = false;
        bool succeeded = false;
        string? failure = null;
        try
        {
            await OnUiAsync(() =>
            {
                ContainerListState state = Store.GetSnapshot();
                original = state.Containers.FirstOrDefault(row => row.Id == id);
                if (state.IsBulkRunning && bulkTarget is null)
                {
                    Store.Dispatch(new ContainerListAction.Failed(new InvalidContainerOperationException(id, OperationName(operation)).Message));
                    return;
                }
                if (bulkTarget is not null && (original is null || !state.SelectedIds.Contains(id)
                    || !state.VisibleContainers.Any(row => row.Id == id)
                    || ContainerIdentity.Key(original) != ContainerIdentity.Key(bulkTarget))) return;
                if (original is null)
                {
                    Store.Dispatch(new ContainerListAction.Failed(new ContainerNotFoundException(id).Message));
                    return;
                }
                if (!IsAllowed(original, operation))
                {
                    Store.Dispatch(new ContainerListAction.Failed(new InvalidContainerOperationException(id, OperationName(operation)).Message));
                    return;
                }
                _mutations++;
                _mutationEpoch++;
                _requestId++;
                _failedDeletes.Remove(id);
                errorRevision = Store.GetSnapshot().ErrorRevision;
                started = true;
                Store.Dispatch(new ContainerListAction.LoadFinished());
                Store.Dispatch(new ContainerListAction.OperationStarted(id, operation));
            }, token).ConfigureAwait(false);
            if (!started) return null;
            if (operation == ContainerRowOperation.Deleting)
            {
                await service.DeleteAsync(id, token).ConfigureAwait(false);
                await OnUiAsync(() =>
                {
                    InvalidateQueries();
                    Store.Dispatch(new ContainerListAction.Deleted(id,
                        ClearError: Store.GetSnapshot().ErrorRevision == errorRevision));
                }, token).ConfigureAwait(false);
            }
            else
            {
                Container updated = await (operation switch
                {
                    ContainerRowOperation.Starting => service.StartAsync(id, token),
                    ContainerRowOperation.Stopping => service.StopAsync(id, token),
                    _ => service.RestartAsync(id, token),
                }).ConfigureAwait(false);
                await OnUiAsync(() =>
                {
                    InvalidateQueries();
                    Store.Dispatch(new ContainerListAction.OperationApplied(updated,
                        ClearError: !Store.GetSnapshot().IsBulkRunning && Store.GetSnapshot().ErrorRevision == errorRevision));
                }, token).ConfigureAwait(false);
            }
            succeeded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            failure = error.Message;
            await OnUiAsync(() =>
            {
                if (started && original is not null && operation == ContainerRowOperation.Deleting)
                    _failedDeletes[id] = original;
                Store.Dispatch(new ContainerListAction.Failed(error.Message));
            }, token).ConfigureAwait(false);
        }
        finally
        {
            if (started && !token.IsCancellationRequested)
                await CompleteMutationAsync(id, operation != ContainerRowOperation.Deleting || !succeeded, token).ConfigureAwait(false);
        }
        return original is null ? null : new(bulkTarget ?? original,
            succeeded ? ContainerBulkOutcome.Succeeded : ContainerBulkOutcome.Failed, failure);
    }

    private async Task CompleteMutationAsync(string id, bool synchronize, CancellationToken token)
    {
        bool reload = false;
        await OnUiAsync(() =>
        {
            _mutations--;
            InvalidateQueries();
            Store.Dispatch(new ContainerListAction.OperationFinished(id));
            _reloadPending |= synchronize;
            if (_mutations == 0 && !Store.GetSnapshot().IsBulkRunning)
            {
                reload = _reloadPending;
                _reloadPending = false;
            }
        }, token).ConfigureAwait(false);
        if (reload) await QueryAsync(token, recovery: true).ConfigureAwait(false);
    }

    private void InvalidateQueries()
    {
        _mutationEpoch++;
        _requestId++;
    }

    private void ResolveFailedDeletes(bool authoritative)
    {
        foreach (string id in _failedDeletes.Keys.ToArray())
        {
            if (Store.GetSnapshot().PendingOperations.ContainsKey(id)) continue;
            if (!authoritative) Store.Dispatch(new ContainerListAction.RestoreDeleted(_failedDeletes[id]));
            _failedDeletes.Remove(id);
        }
    }

    private static bool IsAllowed(Container row, ContainerRowOperation operation) => operation switch
    {
        ContainerRowOperation.Starting => row.CanStart,
        ContainerRowOperation.Stopping => row.CanStop,
        ContainerRowOperation.Restarting => row.CanRestart,
        ContainerRowOperation.Deleting => row.CanDelete,
        _ => false,
    };

    private static string OperationName(ContainerRowOperation operation) => operation switch
    {
        ContainerRowOperation.Starting => nameof(StartAsync),
        ContainerRowOperation.Stopping => nameof(StopAsync),
        ContainerRowOperation.Restarting => nameof(RestartAsync),
        _ => nameof(DeleteAsync),
    };

    private Task OnUiAsync(Action action, CancellationToken token) =>
        _dispatcher.InvokeAsync(() => { lock (_stateGate) { action(); } }, token);
}

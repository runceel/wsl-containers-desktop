using System.Collections.Immutable;
using WslContainersDesktop.Application.Exceptions;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>Owns network I/O independently of mounted rows and pages.</summary>
public sealed class NetworksRuntime(INetworkManagementService service, IUiDispatcher? dispatcher = null)
{
    private readonly RuntimeOperations _operations = new();
    private readonly IUiDispatcher _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
    private readonly object _stateGate = new();
    private long _requestId;
    private long _operationId;
    private long _mutationEpoch;
    private int _mutations;
    private bool _reloadPending;
    private readonly List<ContainerNetworkResource> _createdInBatch = [];

    /// <summary>Gets shared immutable network state.</summary>
    public StateStore<NetworksState, NetworksAction> Store { get; } = new(new(), NetworksReducer.Reduce);
    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;
    /// <summary>Refreshes the authoritative list.</summary>
    public Task RefreshAsync() => _operations.RunAsync(
        $"refresh:{Interlocked.Increment(ref _operationId)}", token => QueryAsync(token));
    /// <summary>Creates a network from current input.</summary>
    public Task CreateAsync() => _operations.RunAsync("create", CreateCoreAsync);
    /// <summary>Deletes a network by stable name.</summary>
    public Task DeleteAsync(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return _operations.RunAsync($"delete:{name}", token => DeleteCoreAsync(name, token));
    }
    /// <summary>Cancels and joins owned I/O.</summary>
    public Task ShutdownAsync() => _operations.ShutdownAsync();
    /// <summary>Observes UI work with the terminal owner's error boundary.</summary>
    public Task RunFromUiAsync(Func<Task> operation) => _operations.RunFromUiAsync(operation);

    private async Task QueryAsync(CancellationToken token, ContainerNetworkResource? created = null,
        IReadOnlyList<ContainerNetworkResource>? settledFallback = null)
    {
        long request = 0;
        long epoch = 0;
        bool canPublish = false;
        await OnUiAsync(() =>
        {
            request = ++_requestId;
            epoch = _mutationEpoch;
            canPublish = _mutations == (created is null ? 0 : 1);
            if (!canPublish) _reloadPending = true;
            if (created is null && settledFallback is null) Store.Dispatch(new NetworksAction.LoadStarted());
        }, token).ConfigureAwait(false);
        try
        {
            IReadOnlyList<ContainerNetworkResource> networks = await service.GetNetworksAsync(token).ConfigureAwait(false);
            IReadOnlyList<ContainerNetworkResource> effective = networks.Count != 0 ? networks
                : created is not null ? new[] { created } : settledFallback ?? networks;
            ImmutableArray<NetworkRowState> rows = effective
                .Select(NetworkRowState.FromNetwork).ToImmutableArray();
            await OnUiAsync(() =>
            {
                if (canPublish && request == _requestId && epoch == _mutationEpoch)
                    Store.Dispatch(new NetworksAction.Loaded(rows));
                else if (_mutations > 0) _reloadPending = true;
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() =>
            {
                if (canPublish && request == _requestId && epoch == _mutationEpoch)
                    Store.Dispatch(new NetworksAction.Failed(error.Message));
            }, token).ConfigureAwait(false);
        }
        finally
        {
            if (!token.IsCancellationRequested)
                await OnUiAsync(() =>
                {
                    if (request == _requestId) Store.Dispatch(new NetworksAction.LoadFinished());
                }, token).ConfigureAwait(false);
        }
    }

    private async Task CreateCoreAsync(CancellationToken token)
    {
        string input = "";
        bool started = false;
        try
        {
            await OnUiAsync(() =>
            {
                input = Store.GetSnapshot().NewNetworkName;
                if (string.IsNullOrWhiteSpace(input))
                {
                    Store.Dispatch(new NetworksAction.Failed("Network name is required."));
                    return;
                }
                BeginMutation();
                started = true;
                Store.Dispatch(new NetworksAction.LoadFinished());
                Store.Dispatch(new NetworksAction.CreateStarted());
            }, token).ConfigureAwait(false);
            if (!started) return;
            ContainerNetworkResource created = await service.CreateAsync(input.Trim(), token).ConfigureAwait(false);
            await OnUiAsync(() =>
            {
                _createdInBatch.Add(created);
                Store.Dispatch(new NetworksAction.Created(input));
            }, token).ConfigureAwait(false);
            await QueryAsync(token, created).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() => Store.Dispatch(new NetworksAction.Failed(error.Message)), token).ConfigureAwait(false);
        }
        finally
        {
            if (started && !token.IsCancellationRequested)
                await CompleteMutationAsync(new NetworksAction.CreateFinished(), token).ConfigureAwait(false);
        }
    }

    private async Task DeleteCoreAsync(string name, CancellationToken token)
    {
        bool started = false;
        try
        {
            await OnUiAsync(() =>
            {
                NetworkRowState? row = Store.GetSnapshot().Networks.FirstOrDefault(row => row.Name == name);
                if (row is null) return;
                if (row.IsSystem)
                {
                    Store.Dispatch(new NetworksAction.Failed($"Network '{name}' is a system network and cannot be deleted."));
                    return;
                }
                if (row.IsInUse)
                {
                    Store.Dispatch(new NetworksAction.Failed(FormatInUse(name, row.ConnectedContainerNames)));
                    return;
                }
                BeginMutation();
                started = true;
                Store.Dispatch(new NetworksAction.LoadFinished());
                Store.Dispatch(new NetworksAction.DeleteStarted(name));
            }, token).ConfigureAwait(false);
            if (!started) return;
            await service.DeleteAsync(name, token).ConfigureAwait(false);
            await OnUiAsync(() =>
            {
                _createdInBatch.RemoveAll(network => network.Name == name);
                Store.Dispatch(new NetworksAction.Deleted(name));
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            string message = error is NetworkInUseException inUse
                ? FormatInUse(inUse.NetworkName, inUse.ConnectedContainerNames) : error.Message;
            await OnUiAsync(() => Store.Dispatch(new NetworksAction.Failed(message)), token).ConfigureAwait(false);
        }
        finally
        {
            if (started && !token.IsCancellationRequested)
                await CompleteMutationAsync(new NetworksAction.DeleteFinished(name), token).ConfigureAwait(false);
        }
    }

    private void BeginMutation()
    {
        _mutations++;
        _mutationEpoch++;
        _requestId++;
    }

    private async Task CompleteMutationAsync(NetworksAction finished, CancellationToken token)
    {
        ContainerNetworkResource[]? reload = null;
        await OnUiAsync(() =>
        {
            _mutations--;
            _mutationEpoch++;
            if (_mutations == 0)
            {
                if (_reloadPending) reload = _createdInBatch.ToArray();
                _reloadPending = false;
                _createdInBatch.Clear();
            }
            Store.Dispatch(finished);
        }, token).ConfigureAwait(false);
        if (reload is not null)
            await QueryAsync(token, settledFallback: reload).ConfigureAwait(false);
    }

    private Task OnUiAsync(Action action, CancellationToken token) =>
        _dispatcher.InvokeAsync(() => { lock (_stateGate) { action(); } }, token);

    private static string FormatInUse(string name, IReadOnlyList<string> references) =>
        $"Network '{name}' is in use by: {string.Join(", ", references)}";
}

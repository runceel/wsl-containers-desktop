using WslContainersDesktop.Application.Ports;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>Owns detail requests independently of the visible panel.</summary>
public sealed class ContainerDetailsRuntime(IContainerManagementService service, IUiDispatcher? dispatcher = null)
{
    private readonly RuntimeOperations _operations = new();
    private readonly IUiDispatcher _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
    private readonly object _stateGate = new();
    private long _operationId;
    private long _generation;

    /// <summary>Gets shared immutable detail state.</summary>
    public StateStore<ContainerDetailsState, ContainerDetailsAction> Store { get; } = new(new(), ContainerDetailsReducer.Reduce);
    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;
    /// <summary>Opens the latest detail selection by ID.</summary>
    public Task OpenAsync(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return _operations.RunAsync($"open:{Interlocked.Increment(ref _operationId)}", token => OpenCoreAsync(id, token));
    }
    /// <summary>Closes the inline panel and invalidates pending requests.</summary>
    public Task CloseAsync() => _operations.RunAsync($"close:{Interlocked.Increment(ref _operationId)}", token => OnUiAsync(() =>
    {
        _generation++;
        Store.Dispatch(new ContainerDetailsAction.Closed());
    }, token));
    /// <summary>Cancels and joins owned requests.</summary>
    public Task ShutdownAsync() => _operations.ShutdownAsync();
    /// <summary>Observes UI work with the terminal owner's error boundary.</summary>
    public Task RunFromUiAsync(Func<Task> operation) => _operations.RunFromUiAsync(operation);

    private async Task OpenCoreAsync(string id, CancellationToken token)
    {
        long generation = 0;
        await OnUiAsync(() =>
        {
            generation = ++_generation;
            Store.Dispatch(new ContainerDetailsAction.Opening(id));
        }, token).ConfigureAwait(false);
        try
        {
            var detail = await service.GetContainerDetailAsync(id, token).ConfigureAwait(false);
            await OnUiAsync(() =>
            {
                if (generation == _generation) Store.Dispatch(new ContainerDetailsAction.Loaded(detail));
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() =>
            {
                if (generation == _generation) Store.Dispatch(new ContainerDetailsAction.Failed(error.Message));
            }, token).ConfigureAwait(false);
        }
    }

    private Task OnUiAsync(Action action, CancellationToken token) =>
        _dispatcher.InvokeAsync(() => { lock (_stateGate) { action(); } }, token);
}

using WslContainersDesktop.Application.Ports;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>Owns dashboard queries independently of mounted views.</summary>
public sealed class DashboardRuntime(IDashboardService service, IUiDispatcher? dispatcher = null)
{
    private readonly RuntimeOperations _operations = new();
    private readonly IUiDispatcher _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
    private readonly object _stateGate = new();

    /// <summary>Gets shared immutable dashboard state.</summary>
    public StateStore<DashboardState, DashboardAction> Store { get; } = new(new(), DashboardReducer.Reduce);
    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;
    /// <summary>Refreshes dashboard values with keyed singleflight.</summary>
    public Task RefreshAsync() => _operations.RunAsync("refresh", RefreshCoreAsync);
    /// <summary>Cancels and joins owned requests.</summary>
    public Task ShutdownAsync() => _operations.ShutdownAsync();
    /// <summary>Observes work with the terminal owner's error boundary.</summary>
    public Task RunFromUiAsync(Func<Task> operation) => _operations.RunFromUiAsync(operation);

    private async Task RefreshCoreAsync(CancellationToken token)
    {
        await OnUiAsync(() => Store.Dispatch(new DashboardAction.LoadStarted()), token).ConfigureAwait(false);
        try
        {
            DashboardSnapshot snapshot = await service.GetSnapshotAsync(token).ConfigureAwait(false);
            DashboardState projection = DashboardState.FromSnapshot(snapshot);
            await OnUiAsync(() => Store.Dispatch(new DashboardAction.Loaded(projection)), token).ConfigureAwait(false);
        }
        finally
        {
            if (!token.IsCancellationRequested)
                await OnUiAsync(() => Store.Dispatch(new DashboardAction.LoadFinished()), token).ConfigureAwait(false);
        }
    }

    private Task OnUiAsync(Action action, CancellationToken token) =>
        _dispatcher.InvokeAsync(() => { lock (_stateGate) { action(); } }, token);
}

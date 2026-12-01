using System.Globalization;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>
/// Owns settings operations independently of mounted UI components.
/// </summary>
public sealed class SettingsRuntime(ISettingsService service, IUiDispatcher? dispatcher = null)
{
    private readonly IUiDispatcher _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
    private readonly RuntimeOperations _operations = new();

    /// <summary>Gets the shared immutable settings store.</summary>
    public StateStore<SettingsState, SettingsAction> Store { get; } = new(new SettingsState(), SettingsReducer.Reduce);

    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;

    /// <summary>Loads integration status and limits.</summary>
    public Task RefreshAsync() => RunOperationAsync(RefreshCoreAsync);

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        await DispatchAsync(new SettingsAction.LoadStarted(), cancellationToken).ConfigureAwait(false);
        WslIntegrationStatus status = await service.GetIntegrationStatusAsync(cancellationToken).ConfigureAwait(false);
        await DispatchAsync(new SettingsAction.IntegrationLoaded(status), cancellationToken).ConfigureAwait(false);
        await ReloadLimitsAsync(cancellationToken).ConfigureAwait(false);
        await DispatchAsync(new SettingsAction.LoadCompleted(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves validated resource inputs.</summary>
    public Task SaveAsync() => RunOperationAsync(token => WriteCoreAsync(reset: false, token));

    /// <summary>Resets resource limits after UI confirmation.</summary>
    public Task ResetAsync() => RunOperationAsync(token => WriteCoreAsync(reset: true, token));

    /// <summary>Observes a UI operation without rethrowing failures already owned by terminal shutdown.</summary>
    public Task RunFromUiAsync(Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return _operations.RunFromUiAsync(operation);
    }

    /// <summary>Cancels owned work and waits for its terminal completion.</summary>
    public Task ShutdownAsync() => _operations.ShutdownAsync();

    private async Task WriteCoreAsync(bool reset, CancellationToken cancellationToken)
    {
        SettingsState state = Store.GetSnapshot();
        if (!state.MeetsRequirements)
        {
            await DispatchAsync(new SettingsAction.Failed(SettingsMessages.RequirementsNotMet), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!state.HasLoadedResourceLimits)
        {
            await DispatchAsync(new SettingsAction.Failed(state.ErrorMessage
                ?? "Resource limits have not been loaded, so they cannot be changed."), cancellationToken).ConfigureAwait(false);
            return;
        }

        WslResourceLimits limits = WslResourceLimits.Defaults;
        if (!reset)
        {
            if (!TryParseInput(state.MemoryMegabytesInput, out int? memory)
                || !TryParseInput(state.ProcessorCountInput, out int? processors))
            {
                await DispatchAsync(new SettingsAction.Failed(SettingsMessages.InvalidInput), cancellationToken).ConfigureAwait(false);
                return;
            }

            limits = new WslResourceLimits(memory, processors);
        }

        await DispatchAsync(new SettingsAction.WriteStarted(), cancellationToken).ConfigureAwait(false);
        if (reset)
        {
            await service.ResetResourceLimitsAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await service.SaveResourceLimitsAsync(limits, cancellationToken).ConfigureAwait(false);
        }

        await ReloadLimitsAsync(cancellationToken).ConfigureAwait(false);
        await DispatchAsync(new SettingsAction.WriteCompleted(reset ? SettingsMessages.Reset : SettingsMessages.Saved),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ReloadLimitsAsync(CancellationToken cancellationToken)
    {
        await DispatchAsync(new SettingsAction.LimitsReloadStarted(), cancellationToken).ConfigureAwait(false);
        WslResourceLimits limits = await service.GetResourceLimitsAsync(cancellationToken).ConfigureAwait(false);
        await DispatchAsync(new SettingsAction.LimitsLoaded(limits), cancellationToken).ConfigureAwait(false);
    }

    private Task DispatchAsync(SettingsAction action, CancellationToken cancellationToken) =>
        _dispatcher.InvokeAsync(() => Store.Dispatch(action), cancellationToken);

    private Task RunOperationAsync(Func<CancellationToken, Task> operation) =>
        _operations.RunAsync("settings", async token =>
    {
        try
        {
            await operation(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            if (token.IsCancellationRequested)
            {
                throw;
            }
            await DispatchAsync(new SettingsAction.Failed(error.Message), token).ConfigureAwait(false);
        }
    });

    private static bool TryParseInput(string input, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return true;
        }

        if (int.TryParse(input.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int parsed) && parsed > 0)
        {
            value = parsed;
            return true;
        }

        return false;
    }
}

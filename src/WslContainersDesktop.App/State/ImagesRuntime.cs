using System.Collections.Immutable;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>Owns image I/O and container startup independently of pages and dialogs.</summary>
public sealed class ImagesRuntime(IImageManagementService images, IContainerManagementService containers,
    IUiDispatcher? dispatcher = null)
{
    private readonly RuntimeOperations _operations = new();
    private readonly IUiDispatcher _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
    private readonly object _stateGate = new();
    private long _requestId;
    private long _operationId;
    private long _mutationEpoch;
    private int _mutations;
    private bool _reloadPending;

    /// <summary>Gets shared immutable image state.</summary>
    public StateStore<ImagesState, ImagesAction> Store { get; } = new(new(), ImagesReducer.Reduce);
    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;
    /// <summary>Refreshes authoritative images.</summary>
    public Task RefreshAsync() => _operations.RunAsync(
        $"refresh:{Interlocked.Increment(ref _operationId)}", token => QueryAsync(token));
    /// <summary>Pulls the submitted reference.</summary>
    public Task PullAsync() => _operations.RunAsync("pull", PullCoreAsync);
    /// <summary>Deletes an image selected by its logical row key.</summary>
    public Task DeleteAsync(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        string id = Store.GetSnapshot().Images.FirstOrDefault(image => ImageIdentity.Key(image) == key)?.Id ?? key;
        return _operations.RunAsync($"delete:{id}", token => DeleteCoreAsync(key, token));
    }
    /// <summary>Starts a container from an image selected by logical row key.</summary>
    public Task RunAsync(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return _operations.RunAsync("run", token => RunCoreAsync(key, token));
    }
    /// <summary>Cancels and joins owned I/O.</summary>
    public Task ShutdownAsync() => _operations.ShutdownAsync();
    /// <summary>Observes UI work with the terminal owner's error boundary.</summary>
    public Task RunFromUiAsync(Func<Task> operation) => _operations.RunFromUiAsync(operation);

    private async Task QueryAsync(CancellationToken token, bool afterPull = false, bool settled = false,
        long? operationErrorRevision = null)
    {
        long request = 0;
        long epoch = 0;
        bool canPublish = false;
        long errorRevision = 0;
        await OnUiAsync(() =>
        {
            request = ++_requestId;
            epoch = _mutationEpoch;
            canPublish = _mutations == (afterPull ? 1 : 0);
            if (!canPublish) _reloadPending = true;
            errorRevision = operationErrorRevision ?? Store.GetSnapshot().ErrorRevision;
            if (!afterPull && !settled) Store.Dispatch(new ImagesAction.LoadStarted());
        }, token).ConfigureAwait(false);
        try
        {
            IReadOnlyList<ContainerImage> result = await images.GetImagesAsync(token).ConfigureAwait(false);
            ImmutableArray<ContainerImage> rows = result.ToImmutableArray();
            await OnUiAsync(() =>
            {
                if (canPublish && request == _requestId && epoch == _mutationEpoch)
                {
                    Store.Dispatch(new ImagesAction.Loaded(rows,
                        ClearError: !settled && Store.GetSnapshot().ErrorRevision == errorRevision));
                }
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
                    Store.Dispatch(new ImagesAction.Failed(error.Message, ClearStatus: !afterPull && !settled));
            }, token).ConfigureAwait(false);
        }
        finally
        {
            if (!token.IsCancellationRequested)
                await OnUiAsync(() =>
                {
                    if (request == _requestId) Store.Dispatch(new ImagesAction.LoadFinished());
                }, token).ConfigureAwait(false);
        }
    }

    private async Task PullCoreAsync(CancellationToken token)
    {
        string input = "";
        long errorRevision = 0;
        bool started = false;
        try
        {
            await OnUiAsync(() =>
            {
                input = Store.GetSnapshot().PullReference;
                if (string.IsNullOrWhiteSpace(input))
                {
                    Store.Dispatch(new ImagesAction.Failed("Image reference is required."));
                    return;
                }
                BeginMutation();
                errorRevision = Store.GetSnapshot().ErrorRevision;
                started = true;
                Store.Dispatch(new ImagesAction.LoadFinished());
                Store.Dispatch(new ImagesAction.PullStarted());
            }, token).ConfigureAwait(false);
            if (!started) return;
            await images.PullAsync(input.Trim(), token).ConfigureAwait(false);
            await OnUiAsync(() => Store.Dispatch(new ImagesAction.Pulled(input,
                ClearError: Store.GetSnapshot().ErrorRevision == errorRevision)), token).ConfigureAwait(false);
            await QueryAsync(token, afterPull: true, operationErrorRevision: errorRevision).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() => Store.Dispatch(new ImagesAction.Failed(error.Message)), token).ConfigureAwait(false);
        }
        finally
        {
            if (started && !token.IsCancellationRequested)
                await CompleteMutationAsync(new ImagesAction.PullFinished(), token).ConfigureAwait(false);
        }
    }

    private async Task DeleteCoreAsync(string key, CancellationToken token)
    {
        ContainerImage? image = null;
        long errorRevision = 0;
        bool started = false;
        try
        {
            await OnUiAsync(() =>
            {
                image = FindImage(key);
                if (image is null) return;
                BeginMutation();
                errorRevision = Store.GetSnapshot().ErrorRevision;
                started = true;
                Store.Dispatch(new ImagesAction.LoadFinished());
                Store.Dispatch(new ImagesAction.DeleteStarted(image.Id));
            }, token).ConfigureAwait(false);
            if (!started || image is null) return;
            await images.DeleteAsync(image.Id, token).ConfigureAwait(false);
            await OnUiAsync(() => Store.Dispatch(new ImagesAction.Deleted(key,
                ClearError: Store.GetSnapshot().ErrorRevision == errorRevision)), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() => Store.Dispatch(new ImagesAction.Failed(error.Message)), token).ConfigureAwait(false);
        }
        finally
        {
            if (started && image is not null && !token.IsCancellationRequested)
                await CompleteMutationAsync(new ImagesAction.DeleteFinished(image.Id), token).ConfigureAwait(false);
        }
    }

    private async Task RunCoreAsync(string key, CancellationToken token)
    {
        ContainerImage? image = null;
        ImageRunInputs submitted = new();
        long errorRevision = 0;
        bool started = false;
        try
        {
            await OnUiAsync(() =>
            {
                image = FindImage(key);
                if (image is null) return;
                submitted = Store.GetSnapshot().RunInputs;
                errorRevision = Store.GetSnapshot().ErrorRevision;
                started = true;
                Store.Dispatch(new ImagesAction.RunStarted());
            }, token).ConfigureAwait(false);
            if (!started || image is null) return;
            await containers.RunAsync(submitted.ToRequest(image), token).ConfigureAwait(false);
            await OnUiAsync(() => Store.Dispatch(new ImagesAction.Ran(submitted,
                ClearError: Store.GetSnapshot().ErrorRevision == errorRevision)), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() => Store.Dispatch(new ImagesAction.Failed(error.Message)), token).ConfigureAwait(false);
        }
        finally
        {
            if (started && !token.IsCancellationRequested)
                await OnUiAsync(() => Store.Dispatch(new ImagesAction.RunFinished()), token).ConfigureAwait(false);
        }
    }

    private ContainerImage? FindImage(string key)
    {
        ContainerImage? image = Store.GetSnapshot().Images.FirstOrDefault(image => ImageIdentity.Key(image) == key);
        if (image is null)
            Store.Dispatch(new ImagesAction.Failed("The selected image is no longer available."));
        return image;
    }

    private void BeginMutation()
    {
        _mutations++;
        _mutationEpoch++;
        _requestId++;
    }

    private async Task CompleteMutationAsync(ImagesAction finished, CancellationToken token)
    {
        bool reload = false;
        await OnUiAsync(() =>
        {
            _mutations--;
            _mutationEpoch++;
            if (_mutations == 0)
            {
                reload = _reloadPending;
                _reloadPending = false;
            }
            Store.Dispatch(finished);
        }, token).ConfigureAwait(false);
        if (reload) await QueryAsync(token, settled: true).ConfigureAwait(false);
    }

    private Task OnUiAsync(Action action, CancellationToken token) =>
        _dispatcher.InvokeAsync(() => { lock (_stateGate) { action(); } }, token);
}

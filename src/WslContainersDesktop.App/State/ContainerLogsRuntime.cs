using System.Collections.Immutable;
using System.Threading.Channels;
using WslContainersDesktop.Application.Exceptions;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Collections;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>Owns bounded log delivery and reader lifetime across all log views.</summary>
public sealed class ContainerLogsRuntime
{
    private const string Missing = "The selected container does not exist.";
    private const string Stopped = "This container is stopped. Existing logs are displayed, but no live log follow is active.";
    private readonly IContainerManagementService _service;
    private readonly IUiDispatcher _dispatcher;
    private readonly RuntimeOperations _operations = new();
    private readonly SemaphoreSlim _switchGate = new(1, 1);
    private readonly object _stateGate = new();
    private readonly object _queueGate = new();
    private readonly object _shutdownGate = new();
    private readonly Queue<string> _paused = new();
    private readonly int _capacity;
    private CancellationTokenSource? _followCancellation;
    private Task? _followTask;
    private Task? _shutdown;
    private Channel<PendingLine>? _pending;
    private long _operationId;
    private long _generation;
    private long _displayGeneration;

    /// <summary>Creates a shared log reader with bounded display and pending buffers.</summary>
    public ContainerLogsRuntime(IContainerManagementService service, IUiDispatcher? dispatcher = null, int capacity = 5000)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _service = service;
        _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
        _capacity = capacity;
        Store = new(new ContainerLogsState { Capacity = capacity }, ContainerLogsReducer.Reduce);
    }
    /// <summary>Gets the immutable shared log store.</summary>
    public StateStore<ContainerLogsState, ContainerLogsAction> Store { get; }
    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;
    /// <summary>Loads snapshot logs and follows a running container.</summary>
    public Task OpenAsync(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return RunAsync(token => OpenCoreAsync(id, token));
    }
    /// <summary>Hides only the inline panel.</summary>
    public Task HideAsync() => ChangeAsync(() => Store.Dispatch(new ContainerLogsAction.VisibilityChanged(false)));
    /// <summary>Changes only the shared display filter, without restarting the reader.</summary>
    public Task SetSearchAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return ChangeAsync(() => Store.Dispatch(new ContainerLogsAction.SearchChanged(text)));
    }
    /// <summary>Copies the visible snapshot on the UI thread through a host clipboard boundary.</summary>
    public Task CopyVisibleAsync(Action<string> writeClipboard)
    {
        ArgumentNullException.ThrowIfNull(writeClipboard);
        return ChangeAsync(() =>
        {
            ImmutableArray<ContainerOutputLine> lines = Store.GetSnapshot().VisibleLines;
            if (lines.IsEmpty) return;
            try
            {
                writeClipboard(string.Join(Environment.NewLine, lines.Select(line => line.Text)));
                Store.Dispatch(new ContainerLogsAction.CopyCompleted(null));
            }
            catch (Exception error)
            {
                Store.Dispatch(new ContainerLogsAction.CopyCompleted(error.Message));
            }
        });
    }
    /// <summary>Buffers incoming output without stopping the reader.</summary>
    public Task PauseAsync() => ChangeAsync(() => Store.Dispatch(new ContainerLogsAction.PauseChanged(true)));
    /// <summary>Displays retained paused output in order.</summary>
    public Task ResumeAsync() => ChangeAsync(() =>
    {
        Store.Dispatch(new ContainerLogsAction.PauseChanged(false));
        Store.Dispatch(new ContainerLogsAction.Appended(_paused.ToImmutableArray()));
        _paused.Clear();
    });
    /// <summary>Clears displayed, queued, and paused output without stopping the reader.</summary>
    public Task ClearAsync() => ChangeAsync(() =>
    {
        ResetPending();
        Store.Dispatch(new ContainerLogsAction.Cleared());
    });
    /// <summary>Cancels and joins the current reader before closing the inline panel.</summary>
    public Task CloseAsync() => RunAsync(async token =>
    {
        long generation = 0;
        await OnUiAsync(() =>
        {
            generation = ++_generation;
            ResetPending();
            Store.Dispatch(new ContainerLogsAction.VisibilityChanged(false));
        }, token).ConfigureAwait(false);
        await _switchGate.WaitAsync(token).ConfigureAwait(false);
        try { if (IsCurrent(generation)) await StopFollowAsync().ConfigureAwait(false); }
        finally { _switchGate.Release(); }
    });
    /// <summary>Cancels and joins all owned requests and output delivery.</summary>
    public Task ShutdownAsync()
    {
        lock (_shutdownGate) { return _shutdown ??= ShutdownCoreAsync(); }
    }
    /// <summary>Observes UI work with the terminal owner's error boundary.</summary>
    public Task RunFromUiAsync(Func<Task> operation) => _operations.RunFromUiAsync(operation);

    private async Task OpenCoreAsync(string id, CancellationToken token)
    {
        long generation = 0;
        long displayGeneration = 0;
        await OnUiAsync(() =>
        {
            generation = ++_generation;
            ResetPending();
            displayGeneration = _displayGeneration;
            Store.Dispatch(new ContainerLogsAction.Opening(id));
        }, token).ConfigureAwait(false);
        try
        {
            await _switchGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!IsCurrent(generation)) return;
                await StopFollowAsync().ConfigureAwait(false);
            }
            finally { _switchGate.Release(); }
            if (!IsCurrent(generation)) return;

            IReadOnlyList<Container> containers = await _service.GetContainersAsync(token).ConfigureAwait(false);
            if (!IsCurrent(generation)) return;
            Container? container = containers.FirstOrDefault(row => row.Id == id);
            if (container is null)
            {
                await StatusAsync(generation, Missing, false, token).ConfigureAwait(false);
                return;
            }
            IReadOnlyList<string> lines = await _service.GetContainerLogsAsync(id, token).ConfigureAwait(false);
            await OnUiAsync(() =>
            {
                if (!IsCurrent(generation)) return;
                if (displayGeneration == _displayGeneration) AcceptLines(lines.TakeLast(_capacity).ToImmutableArray());
                Store.Dispatch(new ContainerLogsAction.StatusChanged(container.State == ContainerState.Running ? null : Stopped));
            }, token).ConfigureAwait(false);
            if (container.State != ContainerState.Running) return;

            await _switchGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!IsCurrent(generation)) return;
                _followCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                CancellationTokenSource cancellation = _followCancellation;
                _followTask = _operations.RunAsync($"follow:{generation}", ownerToken =>
                    FollowAsync(id, generation, cancellation.Token, ownerToken));
            }
            finally { _switchGate.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await StatusAsync(generation, error is ContainerNotFoundException ? Missing : error.Message,
                error is not ContainerNotFoundException, token).ConfigureAwait(false);
        }
    }

    private async Task FollowAsync(string id, long generation, CancellationToken sessionToken, CancellationToken ownerToken)
    {
        using var pump = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
        var pending = Channel.CreateBounded<PendingLine>(new BoundedChannelOptions(_capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest, SingleReader = false, SingleWriter = true,
        });
        lock (_queueGate) { _pending = pending; }
        try
        {
            Task reader = ReadAsync(id, pending.Writer, pump.Token);
            Task delivery = DeliverAsync(generation, pending.Reader, pump);
            await Task.WhenAll(reader, delivery).ConfigureAwait(false);
        }
        catch (OperationCanceledException canceled) when (pump.IsCancellationRequested && canceled.CancellationToken == pump.Token)
        {
            ownerToken.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            if (ownerToken.IsCancellationRequested) throw;
            await StatusAsync(generation, error is ContainerNotFoundException ? Missing : error.Message,
                error is not ContainerNotFoundException, ownerToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_queueGate) { if (ReferenceEquals(_pending, pending)) _pending = null; }
        }
    }

    private async Task ReadAsync(string id, ChannelWriter<PendingLine> writer, CancellationToken token)
    {
        Exception? failure = null;
        try
        {
            await foreach (string line in _service.FollowContainerLogsAsync(id, token).ConfigureAwait(false))
            {
                lock (_queueGate)
                {
                    if (!writer.TryWrite(new PendingLine(_displayGeneration, line)))
                        throw new InvalidOperationException("The owned log delivery channel was closed before its reader finished.");
                }
            }
        }
        catch (Exception error) { failure = error; throw; }
        finally { writer.TryComplete(failure); }
    }

    private async Task DeliverAsync(long generation, ChannelReader<PendingLine> reader, CancellationTokenSource pump)
    {
        try
        {
            while (IsCurrent(generation) && await reader.WaitToReadAsync(pump.Token).ConfigureAwait(false))
            {
                // Drain on the UI turn, not before queueing it: the sole pending buffer stays bounded.
                await OnUiAsync(() =>
                {
                    if (!IsCurrent(generation)) return;
                    var batch = ImmutableArray.CreateBuilder<string>();
                    lock (_queueGate)
                    {
                        for (int count = 0; count < _capacity && reader.TryRead(out PendingLine line); count++)
                        {
                            if (line.Generation == _displayGeneration) batch.Add(line.Text);
                        }
                    }
                    AcceptLines(batch.ToImmutable());
                }, pump.Token).ConfigureAwait(false);
            }
        }
        finally { await pump.CancelAsync().ConfigureAwait(false); }
    }

    private async Task StopFollowAsync()
    {
        if (_followCancellation is null) return;
        try
        {
            await _followCancellation.CancelAsync().ConfigureAwait(false);
            if (_followTask is not null) await _followTask.ConfigureAwait(false);
        }
        finally
        {
            _followCancellation.Dispose();
            _followCancellation = null;
            _followTask = null;
        }
    }

    private async Task ShutdownCoreAsync()
    {
        try { await _operations.ShutdownAsync().ConfigureAwait(false); }
        finally
        {
            _followCancellation?.Dispose();
            _followCancellation = null;
            _followTask = null;
            _switchGate.Dispose();
        }
    }

    private void ResetPending()
    {
        lock (_queueGate)
        {
            _displayGeneration++;
            if (_pending is not null) while (_pending.Reader.TryRead(out _)) { }
        }
        _paused.Clear();
    }

    private void AcceptLines(ImmutableArray<string> lines)
    {
        if (lines.IsEmpty) return;
        if (Store.GetSnapshot().IsPaused)
        {
            foreach (string line in lines) BoundedCollection.EnqueueBounded(_paused, line, _capacity);
        }
        else Store.Dispatch(new ContainerLogsAction.Appended(lines));
    }

    private bool IsCurrent(long generation)
    {
        lock (_stateGate) { return generation == _generation; }
    }

    private Task StatusAsync(long generation, string? message, bool isError, CancellationToken token) =>
        OnUiAsync(() =>
        {
            if (IsCurrent(generation)) Store.Dispatch(new ContainerLogsAction.StatusChanged(message, isError));
        }, token);

    private Task ChangeAsync(Action action) => RunAsync(token => OnUiAsync(action, token));
    private Task RunAsync(Func<CancellationToken, Task> operation) =>
        _operations.RunAsync($"logs:{Interlocked.Increment(ref _operationId)}", operation);
    private Task OnUiAsync(Action action, CancellationToken token) =>
        _dispatcher.InvokeAsync(() => { lock (_stateGate) { action(); } }, token);

    private readonly record struct PendingLine(long Generation, string Text);
}

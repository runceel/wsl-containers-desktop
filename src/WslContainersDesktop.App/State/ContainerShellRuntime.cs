using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using WslContainersDesktop.Application.Exceptions;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App.State;

/// <summary>Owns the shared exec session, command sending, and bounded output delivery.</summary>
public sealed class ContainerShellRuntime
{
    private const string Connected = "Shell connected.";
    private const string Disconnected = "Shell disconnected.";
    private const string Stopped = "This container is stopped. Start it before opening a shell.";
    private readonly IContainerManagementService _service;
    private readonly IUiDispatcher _dispatcher;
    private readonly RuntimeOperations _operations = new();
    private readonly SemaphoreSlim _switchGate = new(1, 1);
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly object _stateGate = new();
    private readonly object _queueGate = new();
    private readonly object _shutdownGate = new();
    private readonly int _capacity;
    private ExecOwner? _current;
    private Task? _shutdown;
    private long _operationId;
    private long _generation;
    private long _displayGeneration;
    private string? _terminalFailure;

    /// <summary>Creates a shell owner independent of mounted UI hosts.</summary>
    public ContainerShellRuntime(IContainerManagementService service, IUiDispatcher? dispatcher = null, int capacity = 5000,
        bool terminalMode = false)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _service = service;
        _dispatcher = dispatcher ?? new ImmediateUiDispatcher();
        _capacity = capacity;
        TerminalMode = terminalMode;
        Store = new(new ContainerShellState { Capacity = capacity }, ContainerShellReducer.Reduce);
    }
    /// <summary>Gets shared immutable shell presentation.</summary>
    public StateStore<ContainerShellState, ContainerShellAction> Store { get; }
    /// <summary>Gets whether this runtime requires a raw terminal port rather than a line editor.</summary>
    public bool TerminalMode { get; }
    /// <summary>Gets the active exec identity for rejecting input from a stale renderer.</summary>
    public long TerminalSessionId => GetCurrent()?.TerminalSession ?? 0;
    /// <summary>Gets the bounded, single-consumer terminal output stream.</summary>
    public ChannelReader<TerminalOutputFrame> TerminalOutput => _terminalOutput.Reader;
    private readonly Channel<TerminalOutputFrame> _terminalOutput = Channel.CreateBounded<TerminalOutputFrame>(1);
    /// <summary>Sends unchanged terminal input only to the matching live exec.</summary>
    public Task WriteTerminalInputAsync(long session, string input)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(input.Length, 16384);
        return TerminalOperationAsync(session, terminal => terminal.WriteInputAsync(input, GetTerminalToken(session)));
    }
    /// <summary>Resizes the matching live terminal, in character cells.</summary>
    public Task ResizeTerminalAsync(long session, int columns, int rows) =>
        TerminalOperationAsync(session, terminal => terminal.ResizeAsync(columns, rows, GetTerminalToken(session)));
    /// <summary>Notifies the native host owner to release the single emulator at application shutdown.</summary>
    public event Func<Task>? TerminalShutdown;
    /// <summary>Fails closed after a renderer failure; a new application lifetime is required to recover.</summary>
    public Task ReportTerminalErrorAsync(string message)
    {
        if (IsShuttingDown) return OnUiAsync(() =>
            Store.Dispatch(new ContainerShellAction.StatusChanged(false, message, true)), CancellationToken.None);
        return RunAsync(async token =>
        {
            await OnUiAsync(() =>
            {
                Volatile.Write(ref _terminalFailure, message);
                Store.Dispatch(new ContainerShellAction.StatusChanged(false, message, true));
            }, token).ConfigureAwait(false);
            await _switchGate.WaitAsync(token).ConfigureAwait(false);
            try { await StopCurrentAsync(token).ConfigureAwait(false); }
            finally { _switchGate.Release(); }
        });
    }

    private CancellationToken GetTerminalToken(long session)
    {
        ExecOwner? owner = GetCurrent();
        return owner?.TerminalSession == session ? owner.Cancellation.Token : new CancellationToken(true);
    }

    private Task TerminalOperationAsync(long session, Func<IContainerTerminalSession, Task> operation) =>
        RunAsync(async token =>
        {
            ExecOwner? owner = GetCurrent();
            if (!TerminalMode || Volatile.Read(ref _terminalFailure) is not null ||
                owner?.TerminalSession != session || owner.Port.IsClosed) return;
            try
            {
                if (owner.Port is not IContainerTerminalSession terminal)
                    throw new NotSupportedException("The selected backend does not provide a terminal.");
                await operation(terminal).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (owner.Cancellation.IsCancellationRequested) { }
            catch (Exception error)
            {
                await StatusAsync(owner.Generation, false, error.Message, true, token).ConfigureAwait(false);
                throw;
            }
        });
    /// <summary>Gets whether terminal shutdown has started.</summary>
    public bool IsShuttingDown => _operations.IsShuttingDown;
    /// <summary>Opens or reuses the requested live session.</summary>
    public Task OpenAsync(string id, ContainerDetail? knownDetail = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return RunAsync(token => OpenCoreAsync(id, knownDetail, token, knownDetail?.Name));
    }
    /// <summary>Validates an interactive target request before asking permission to replace this mode's connection.</summary>
    public async Task<bool> RequestOpenAsync(Container target, Func<ContainerShellState, Container, Task<bool>> confirmSwitch)
    {
        bool accepted = false;
        await RunAsync(async token =>
        {
            await _requestGate.WaitAsync(token).ConfigureAwait(false);
            long generation = 0;
            try
            {
                await OnUiAsync(() => generation = _generation, token).ConfigureAwait(false);
                ExecOwner? owner = GetCurrent();
                if (target.State == ContainerState.Running && owner?.Id == target.Id &&
                    !owner.Port.IsClosed && owner.ReaderTask is { IsCompleted: false })
                {
                    await OnUiAsync(() =>
                    {
                        Store.Dispatch(new ContainerShellAction.VisibilityChanged(true));
                        Store.Dispatch(new ContainerShellAction.TargetNamed(target.Name));
                        Store.Dispatch(new ContainerShellAction.StatusChanged(true, Connected));
                    }, token).ConfigureAwait(false);
                    accepted = true;
                    return;
                }
                async Task<bool> ValidateAsync()
                {
                    IReadOnlyList<Container> rows = await _service.GetContainersAsync(token).ConfigureAwait(false);
                    if (!IsCurrent(generation)) return false;
                    Container? latest = rows.FirstOrDefault(row => row.Id == target.Id);
                    if (latest?.State == ContainerState.Running) return true;
                    await OnUiAsync(() =>
                    {
                        if (IsCurrent(generation))
                            Store.Dispatch(new ContainerShellAction.RequestRejected(latest is null
                                ? $"Container '{target.Name}' ({target.Id}) is no longer available." : $"{target.Name}: {Stopped}"));
                    }, token).ConfigureAwait(false);
                    return false;
                }
                if (!await ValidateAsync().ConfigureAwait(false) || !IsCurrent(generation)) return;
                ContainerShellState current = Store.GetSnapshot();
                if (owner is not null && !owner.Port.IsClosed && owner.Id != target.Id)
                {
                    Task<bool>? confirmation = null;
                    await OnUiAsync(() => confirmation = confirmSwitch(current, target), token).ConfigureAwait(false);
                    if (!await confirmation!.WaitAsync(token).ConfigureAwait(false) || !IsCurrent(generation)) return;
                    if (!await ValidateAsync().ConfigureAwait(false) || !IsCurrent(generation)) return;
                }
                await OpenCoreAsync(target.Id, null, token, target.Name).ConfigureAwait(false);
                accepted = true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) throw;
                await OnUiAsync(() =>
                {
                    if (IsCurrent(generation)) Store.Dispatch(new ContainerShellAction.RequestRejected(error.Message));
                }, token).ConfigureAwait(false);
            }
            finally { _requestGate.Release(); }
        }).ConfigureAwait(false);
        return accepted;
    }
    /// <summary>Hides the inline panel without closing the session.</summary>
    public Task HideAsync() => RunAsync(token =>
        OnUiAsync(() => Store.Dispatch(new ContainerShellAction.VisibilityChanged(false)), token));
    /// <summary>Sends the shared command with same-session singleflight.</summary>
    public Task SendAsync() => _operations.RunAsync("send", SendCoreAsync);
    /// <summary>Cancels, closes, and joins the current session.</summary>
    public Task CloseAsync() => RunAsync(async token =>
    {
        long generation = 0;
        await OnUiAsync(() => generation = ++_generation, token).ConfigureAwait(false);
        await _switchGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!IsCurrent(generation)) return;
            await StopCurrentAsync(token).ConfigureAwait(false);
            await OnUiAsync(() =>
            {
                if (!IsCurrent(generation)) return;
                Store.Dispatch(new ContainerShellAction.StatusChanged(false, Disconnected));
                Store.Dispatch(new ContainerShellAction.SendFinished());
                Store.Dispatch(new ContainerShellAction.VisibilityChanged(false));
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() =>
            {
                if (!IsCurrent(generation)) return;
                Store.Dispatch(new ContainerShellAction.StatusChanged(false, error.Message, true));
                Store.Dispatch(new ContainerShellAction.SendFinished());
                Store.Dispatch(new ContainerShellAction.VisibilityChanged(false));
            }, token).ConfigureAwait(false);
        }
        finally { _switchGate.Release(); }
    });
    /// <summary>Cancels, closes, and joins all owned work.</summary>
    public Task ShutdownAsync()
    {
        lock (_shutdownGate) { return _shutdown ??= ShutdownCoreAsync(); }
    }
    /// <summary>Observes UI work with the terminal owner's error boundary.</summary>
    public Task RunFromUiAsync(Func<Task> operation) => _operations.RunFromUiAsync(operation);

    private async Task OpenCoreAsync(string id, ContainerDetail? knownDetail, CancellationToken token, string? name = null)
    {
        long generation = 0;
        long errorRevision = 0;
        await OnUiAsync(() =>
        {
            generation = ++_generation;
            ResetPending();
            Store.Dispatch(new ContainerShellAction.Opening(id, name));
            errorRevision = Store.GetSnapshot().ErrorRevision;
            if (_current?.Id == id && _current.IsSending) Store.Dispatch(new ContainerShellAction.SendStarted());
        }, token).ConfigureAwait(false);
        await _switchGate.WaitAsync(token).ConfigureAwait(false);
        ExecOwner? created = null;
        try
        {
            if (!IsCurrent(generation)) return;
            if (Volatile.Read(ref _terminalFailure) is { } terminalFailure)
            {
                await StatusAsync(generation, false, terminalFailure, true, token).ConfigureAwait(false);
                return;
            }
            bool stopped = knownDetail?.Id == id && knownDetail.State != ContainerState.Running;
            ExecOwner? current = GetCurrent();
            if (!stopped && current?.Id == id && !current.Port.IsClosed && current.ReaderTask is { IsCompleted: false })
            {
                await OnUiAsync(() =>
                {
                    if (!IsCurrent(generation)) return;
                    current.Generation = generation;
                    if (Store.GetSnapshot().ErrorRevision == errorRevision)
                        Store.Dispatch(new ContainerShellAction.StatusChanged(true, Connected));
                    if (current.IsSending) Store.Dispatch(new ContainerShellAction.SendStarted());
                }, token).ConfigureAwait(false);
                return;
            }
            await StopCurrentAsync(token).ConfigureAwait(false);
            if (!IsCurrent(generation)) return;
            if (stopped)
            {
                await StatusAsync(generation, false, Stopped, true, token).ConfigureAwait(false);
                return;
            }
            IContainerExecSession port = await _service.OpenExecSessionAsync(id, token).ConfigureAwait(false);
            created = new ExecOwner(id, port, generation, token);
            if (TerminalMode && port is not IContainerTerminalSession)
                throw new NotSupportedException("The selected backend does not provide a terminal.");
            await OnUiAsync(() =>
            {
                if (!IsCurrent(generation)) return;
                _current = created;
                Store.Dispatch(new ContainerShellAction.StatusChanged(true, Connected));
            }, token).ConfigureAwait(false);
            if (!ReferenceEquals(GetCurrent(), created)) return;
            ExecOwner owner = created;
            try
            {
                owner.ReaderTask = _operations.RunAsync($"output:{generation}", ownerToken => ReadOutputAsync(owner, ownerToken));
            }
            catch (ObjectDisposedException) when (token.IsCancellationRequested)
            {
                token.ThrowIfCancellationRequested();
                throw;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await StatusAsync(generation, false,
                error is InvalidContainerOperationException ? Stopped : error.Message, true, token).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (created is not null && !ReferenceEquals(GetCurrent(), created))
                    await StopOwnerAsync(created).ConfigureAwait(false);
            }
            finally { _switchGate.Release(); }
        }
    }

    private async Task SendCoreAsync(CancellationToken token)
    {
        ExecOwner? owner = null;
        string submitted = string.Empty;
        long historyRevision = 0;
        long echoSequence = 0;
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool succeeded = false;
        try
        {
            await _switchGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                await OnUiAsync(() =>
                {
                    ExecOwner? current = _current;
                    if (current is null || current.Port.IsClosed || current.ReaderTask is { IsCompleted: true } || !IsCurrent(current))
                    {
                        Store.Dispatch(new ContainerShellAction.StatusChanged(false, Disconnected, true));
                        return;
                    }
                    submitted = Store.GetSnapshot().CommandText;
                    historyRevision = Store.GetSnapshot().HistoryRevision;
                    if (string.IsNullOrWhiteSpace(submitted.TrimEnd('\r', '\n'))) return;
                    owner = current;
                    owner.SendJoined = joined.Task;
                    owner.IsSending = true;
                    Store.Dispatch(new ContainerShellAction.SendStarted());
                    if (!TerminalMode)
                    {
                        echoSequence = Store.GetSnapshot().NextSequence;
                        Store.Dispatch(new ContainerShellAction.CommandEchoStarted(submitted.TrimEnd('\r', '\n')));
                    }
                }, token).ConfigureAwait(false);
            }
            finally { _switchGate.Release(); }
            if (owner is null) return;
            try
            {
                await owner.Port.SendCommandAsync(submitted.TrimEnd('\r', '\n'), owner.Cancellation.Token).ConfigureAwait(false);
                succeeded = true;
            }
            catch (OperationCanceledException canceled) when (owner.Cancellation.IsCancellationRequested
                && canceled.CancellationToken == owner.Cancellation.Token)
            {
                token.ThrowIfCancellationRequested();
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) throw;
                await OnUiAsync(() =>
                {
                    if (IsSelectedOwner(owner)) Store.Dispatch(new ContainerShellAction.StatusChanged(false, error.Message, true));
                }, token).ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                if (owner is not null && !token.IsCancellationRequested)
                    await OnUiAsync(() =>
                    {
                        owner.IsSending = false;
                        if (!TerminalMode && IsSelectedOwner(owner))
                            Store.Dispatch(new ContainerShellAction.CommandEchoFinished(echoSequence, succeeded));
                        if (succeeded)
                            Store.Dispatch(new ContainerShellAction.CommandSent(owner.Id, submitted.TrimEnd('\r', '\n'), historyRevision));
                        if (IsSelectedOwner(owner)) Store.Dispatch(new ContainerShellAction.SendFinished(succeeded ? submitted : null));
                    }, token).ConfigureAwait(false);
            }
            finally { joined.TrySetResult(); }
        }
    }

    private async Task ReadOutputAsync(ExecOwner owner, CancellationToken token)
    {
        if (TerminalMode)
        {
            try
            {
                await WriteTerminalOutputAsync(owner, string.Empty).ConfigureAwait(false);
                await foreach (string chunk in owner.Port.ReadOutputAsync(owner.Cancellation.Token).ConfigureAwait(false))
                    await WriteTerminalOutputAsync(owner, chunk).ConfigureAwait(false);
                await StatusAsync(owner.Generation, false, Disconnected, false, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (owner.Cancellation.IsCancellationRequested) { }
            catch (Exception error)
            {
                await StatusAsync(owner.Generation, false, error.Message, true, token).ConfigureAwait(false);
            }
            return;
        }
        using var pump = CancellationTokenSource.CreateLinkedTokenSource(owner.Cancellation.Token);
        var pending = Channel.CreateBounded<PendingChunk>(new BoundedChannelOptions(_capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest, SingleReader = false, SingleWriter = true,
        });
        lock (_queueGate) { owner.Pending = pending; }
        try
        {
            Task reader = ProduceOutputAsync(owner, pending.Writer, pump.Token);
            Task delivery = DeliverOutputAsync(owner, pending.Reader, pump);
            await Task.WhenAll(reader, delivery).ConfigureAwait(false);
            await OnUiAsync(() =>
            {
                if (IsCurrent(owner))
                {
                    Store.Dispatch(new ContainerShellAction.CommandEchoesCleared());
                    Store.Dispatch(new ContainerShellAction.StatusChanged(false, Disconnected));
                }
            }, token).ConfigureAwait(false);
        }

        catch (OperationCanceledException canceled) when (pump.IsCancellationRequested && canceled.CancellationToken == pump.Token)
        {
            token.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) throw;
            await OnUiAsync(() =>
            {
                if (IsSelectedOwner(owner))
                {
                    Store.Dispatch(new ContainerShellAction.CommandEchoesCleared());
                    Store.Dispatch(new ContainerShellAction.StatusChanged(false, error.Message, true));
                }
            }, token).ConfigureAwait(false);
        }
        finally { lock (_queueGate) { owner.Pending = null; } }
    }

    private async Task WriteTerminalOutputAsync(ExecOwner owner, string text)
    {
        var frame = new TerminalOutputFrame(owner.TerminalSession, text);
        await _terminalOutput.Writer.WriteAsync(frame, owner.Cancellation.Token).ConfigureAwait(false);
        await frame.Parsed.WaitAsync(owner.Cancellation.Token).ConfigureAwait(false);
    }

    private async Task ProduceOutputAsync(ExecOwner owner, ChannelWriter<PendingChunk> writer, CancellationToken token)
    {
        Exception? failure = null;
        try
        {
            await foreach (string chunk in owner.Port.ReadOutputAsync(token).ConfigureAwait(false))
            {
                lock (_queueGate)
                {
                    if (!writer.TryWrite(new PendingChunk(_displayGeneration, chunk)))
                        throw new InvalidOperationException("The owned shell output channel closed before its reader finished.");
                }
            }
        }
        catch (Exception error) { failure = error; throw; }
        finally { writer.TryComplete(failure); }
    }

    private async Task DeliverOutputAsync(ExecOwner owner, ChannelReader<PendingChunk> reader, CancellationTokenSource pump)
    {
        try
        {
            while (IsOwned(owner) && await reader.WaitToReadAsync(pump.Token).ConfigureAwait(false))
            {
                await OnUiAsync(() =>
                {
                    bool current = IsCurrent(owner);
                    var batch = ImmutableArray.CreateBuilder<string>();
                    lock (_queueGate)
                    {
                        for (int count = 0; count < _capacity && reader.TryRead(out PendingChunk chunk); count++)
                            if (current && chunk.Generation == _displayGeneration) batch.Add(chunk.Text);
                    }
                    if (batch.Count > 0) Store.Dispatch(new ContainerShellAction.Appended(batch.ToImmutable()));
                }, pump.Token).ConfigureAwait(false);
            }
        }
        finally { await pump.CancelAsync().ConfigureAwait(false); }
    }

    private async Task StopCurrentAsync(CancellationToken token)
    {
        ExecOwner? previous = null;
        await OnUiAsync(() =>
        {
            previous = _current;
            _current = null;
            ResetPending();
            if (!TerminalMode) Store.Dispatch(new ContainerShellAction.CommandEchoesCleared());
        }, token).ConfigureAwait(false);
        if (previous is not null) await StopOwnerAsync(previous).ConfigureAwait(false);
        if (TerminalMode) while (_terminalOutput.Reader.TryRead(out _)) { }
    }

    private static async Task StopOwnerAsync(ExecOwner owner)
    {
        if (owner.Stopped) return;
        owner.Stopped = true;
        List<Exception> failures = [];
        try { await owner.Cancellation.CancelAsync().ConfigureAwait(false); } catch (Exception error) { failures.Add(error); }
        try { await owner.Port.CloseAsync().ConfigureAwait(false); } catch (Exception error) { failures.Add(error); }
        await owner.SendJoined.ConfigureAwait(false);
        if (owner.ReaderTask is not null)
        {
            try { await owner.ReaderTask.ConfigureAwait(false); }
            catch (OperationCanceledException error) when (owner.ReaderTask.IsCanceled
                && owner.OwnerToken.IsCancellationRequested && error.CancellationToken == owner.OwnerToken) { }
            catch (Exception error) { failures.Add(error); }
        }
        owner.Cancellation.Dispose();
        ThrowFailures(failures);
    }

    private async Task ShutdownCoreAsync()
    {
        Task work = _operations.ShutdownAsync();
        List<Exception> failures = [];
        await OnUiAsync(() => Store.Dispatch(new ContainerShellAction.CommandEchoesCleared()), CancellationToken.None).ConfigureAwait(false);
        await _switchGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ExecOwner? previous;
            lock (_stateGate) { previous = _current; _current = null; }
            if (previous is not null)
            {
                try { await StopOwnerAsync(previous).ConfigureAwait(false); } catch (Exception error) { failures.Add(error); }
            }
        }
        finally { _switchGate.Release(); }
        try { await work.ConfigureAwait(false); } catch (Exception error) { failures.Add(error); }
        try
        {
            Task terminalShutdown = Task.CompletedTask;
            await OnUiAsync(() =>
            {
                Store.Dispatch(new ContainerShellAction.ClearAllHistory());
                _terminalOutput.Writer.TryComplete();
                terminalShutdown = TerminalShutdown?.Invoke() ?? Task.CompletedTask;
            }, CancellationToken.None).ConfigureAwait(false);
            await terminalShutdown.ConfigureAwait(false);
        }
        catch (Exception error) { failures.Add(error); }
        _switchGate.Dispose();
        ThrowFailures(failures);
    }

    private static void ThrowFailures(List<Exception> failures)
    {
        Exception[] distinct = failures.Distinct<Exception>(ReferenceEqualityComparer.Instance).ToArray();
        if (distinct.Length > 1)
            distinct = new AggregateException(distinct).Flatten().InnerExceptions.Distinct<Exception>(ReferenceEqualityComparer.Instance).ToArray();
        if (distinct.Length == 1) ExceptionDispatchInfo.Capture(distinct[0]).Throw();
        if (distinct.Length > 1) throw new AggregateException("Shell session cleanup failed.", distinct);
    }

    private ExecOwner? GetCurrent() { lock (_stateGate) { return _current; } }
    private bool IsOwned(ExecOwner owner) { lock (_stateGate) { return ReferenceEquals(_current, owner); } }
    private bool IsSelectedOwner(ExecOwner owner)
    {
        lock (_stateGate) { return ReferenceEquals(_current, owner) && Store.GetSnapshot().SelectedId == owner.Id; }
    }
    private bool IsCurrent(long generation) { lock (_stateGate) { return generation == _generation; } }
    private bool IsCurrent(ExecOwner owner)
    {
        lock (_stateGate) { return ReferenceEquals(_current, owner) && owner.Generation == _generation; }
    }
    private void ResetPending()
    {
        lock (_queueGate)
        {
            _displayGeneration++;
            if (_current?.Pending is { } pending) while (pending.Reader.TryRead(out _)) { }
        }
    }
    private Task StatusAsync(long generation, bool connected, string message, bool error, CancellationToken token) =>
        OnUiAsync(() =>
        {
            if (IsCurrent(generation)) Store.Dispatch(new ContainerShellAction.StatusChanged(connected, message, error));
        }, token);
    private Task RunAsync(Func<CancellationToken, Task> operation) =>
        _operations.RunAsync($"shell:{Interlocked.Increment(ref _operationId)}", operation);
    private Task OnUiAsync(Action action, CancellationToken token) =>
        _dispatcher.InvokeAsync(() => { lock (_stateGate) { action(); } }, token);

    private readonly record struct PendingChunk(long Generation, string Text);
    private sealed class ExecOwner(string id, IContainerExecSession port, long generation, CancellationToken ownerToken)
    {
        internal long TerminalSession { get; } = generation;
        internal string Id { get; } = id;
        internal IContainerExecSession Port { get; } = port;
        internal long Generation { get; set; } = generation;
        internal CancellationToken OwnerToken { get; } = ownerToken;
        internal CancellationTokenSource Cancellation { get; } = CancellationTokenSource.CreateLinkedTokenSource(ownerToken);
        internal Task? ReaderTask { get; set; }
        internal Task SendJoined { get; set; } = Task.CompletedTask;
        internal bool IsSending { get; set; }
        internal Channel<PendingChunk>? Pending { get; set; }
        internal bool Stopped { get; set; }
    }
}

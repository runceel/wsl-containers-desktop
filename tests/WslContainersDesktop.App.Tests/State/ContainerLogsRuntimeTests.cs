using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Threading.Channels;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Dispatching;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerLogsRuntimeTests
{
    [TestMethod]
    public async Task Search_LiteralCaseInsensitiveFilter_PreservesRetainedLinesAndIdentities()
    {
        var runtime = new ContainerLogsRuntime(Service(ContainerState.Stopped));
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["ERROR [a]", "ok", "error [A]"]));
        ContainerLogsState before = runtime.Store.GetSnapshot();
        await runtime.SetSearchAsync("[a]");
        ContainerLogsState filtered = runtime.Store.GetSnapshot();
        CollectionAssert.AreEqual(new[] { "ERROR [a]", "error [A]" }, filtered.VisibleLines.Select(line => line.Text).ToArray());
        Assert.AreSame(before.Lines[0], filtered.VisibleLines[0]);
        Assert.AreEqual(before.Lines, filtered.Lines);
        await runtime.SetSearchAsync("absent");
        Assert.IsEmpty(runtime.Store.GetSnapshot().VisibleLines);
        await runtime.SetSearchAsync("");
        Assert.AreEqual(before.Lines, runtime.Store.GetSnapshot().VisibleLines);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Copy_FilteredSnapshot_UsesVisibleOrderAndReportsFailureWithoutReplacingReaderError()
    {
        var runtime = new ContainerLogsRuntime(Service(ContainerState.Stopped));
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["error one", "ok", "ERROR two"]));
        runtime.Store.Dispatch(new ContainerLogsAction.StatusChanged("reader failed", true));
        await runtime.SetSearchAsync("error");
        string? copied = null;
        await runtime.CopyVisibleAsync(text => copied = text);
        Assert.AreEqual($"error one{Environment.NewLine}ERROR two", copied);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsCopyConfirmed);
        await runtime.CopyVisibleAsync(_ => throw new InvalidOperationException("clipboard unavailable"));
        Assert.AreEqual("clipboard unavailable", runtime.Store.GetSnapshot().CopyError);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsCopyConfirmed);
        Assert.AreEqual("reader failed", runtime.Store.GetSnapshot().StatusMessage);
        await runtime.SetSearchAsync("absent");
        await runtime.CopyVisibleAsync(_ => Assert.Fail("Empty display must not overwrite clipboard."));
        Assert.IsFalse(runtime.Store.GetSnapshot().IsCopyConfirmed);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Search_PausedLiveClearAndEviction_DoesNotLoseHiddenLinesOrRestartReader()
    {
        var service = Service();
        var runtime = new ContainerLogsRuntime(service, capacity: 3);
        await runtime.OpenAsync("a");
        await runtime.SetSearchAsync("error");
        await service.FollowLogsChannel!.Writer.WriteAsync("hidden");
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "hidden");
        await runtime.PauseAsync();
        await runtime.SetSearchAsync("snapshot");
        Assert.AreEqual("snapshot", runtime.Store.GetSnapshot().VisibleLines.Single().Text);
        await runtime.ClearAsync();
        await runtime.ResumeAsync();
        await service.FollowLogsChannel.Writer.WriteAsync("ERROR new");
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "ERROR new");
        Assert.IsEmpty(runtime.Store.GetSnapshot().VisibleLines);
        await runtime.SetSearchAsync("");
        CollectionAssert.AreEqual(new[] { "ERROR new" }, Text(runtime));
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        Assert.AreEqual(0, service.FollowCancellationCount);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Search_HiddenBurst_RetainsNewest5000LinesAndStableMatchIdentity()
    {
        var runtime = new ContainerLogsRuntime(Service(ContainerState.Stopped));
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["error retained"]));
        ContainerOutputLine match = runtime.Store.GetSnapshot().Lines[0];
        await runtime.SetSearchAsync("ERROR");
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(
            Enumerable.Range(1, 4999).Select(index => $"hidden {index}").ToImmutableArray()));
        Assert.AreSame(match, runtime.Store.GetSnapshot().VisibleLines.Single());
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["hidden 5000"]));
        Assert.IsEmpty(runtime.Store.GetSnapshot().VisibleLines);
        await runtime.SetSearchAsync("");
        Assert.HasCount(5000, runtime.Store.GetSnapshot().VisibleLines);
        Assert.AreEqual("hidden 1", runtime.Store.GetSnapshot().VisibleLines[0].Text);
        Assert.AreEqual("hidden 5000", runtime.Store.GetSnapshot().VisibleLines[^1].Text);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Search_DuringPausedSnapshot_DoesNotFilterBufferedOutputBeforeResume()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service(ContainerState.Stopped);
        service.GetContainerLogsResults.Enqueue(() => gate.Task);
        var runtime = new ContainerLogsRuntime(service);
        Task opening = runtime.OpenAsync("a");
        await runtime.PauseAsync();
        await runtime.SetSearchAsync("error");
        gate.SetResult(["normal", "ERROR detail", "normal later"]);
        await opening;
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        await runtime.ResumeAsync();
        Assert.AreEqual("ERROR detail", runtime.Store.GetSnapshot().VisibleLines.Single().Text);
        await runtime.SetSearchAsync("");
        CollectionAssert.AreEqual(new[] { "normal", "ERROR detail", "normal later" }, Text(runtime));
        await runtime.ShutdownAsync();
    }

    private static FakeContainerManagementService Service(ContainerState state = ContainerState.Running) => new()
    {
        DefaultContainers = [new("a", "alpha", "demo", state, DateTimeOffset.UnixEpoch)],
        DefaultLogs = ["snapshot"],
        FollowLogsChannel = Channel.CreateUnbounded<string>(),
    };

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public void Constructor_InvalidCapacity_RejectsUnboundedConfiguration(int capacity) =>
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ContainerLogsRuntime(Service(), capacity: capacity));

    [TestMethod]
    public void Reducer_EvictionAndClear_PreserveLineIdentityEvenWithRepeatedText()
    {
        var state = new ContainerLogsState { Capacity = 2 };
        state = ContainerLogsReducer.Reduce(state, new ContainerLogsAction.Appended(["same", "same"]));
        Assert.HasCount(2, state.Lines);
        ContainerOutputLine retained = state.Lines[1];
        Assert.AreNotEqual(state.Lines[0].Sequence, retained.Sequence);
        state = ContainerLogsReducer.Reduce(state, new ContainerLogsAction.Appended(["last"]));
        Assert.AreSame(retained, state.Lines[0]);
        long sequence = state.Lines[1].Sequence;
        state = ContainerLogsReducer.Reduce(state, new ContainerLogsAction.Cleared());
        Assert.IsTrue(state.IsEmpty);
        state = ContainerLogsReducer.Reduce(state, new ContainerLogsAction.Appended(["same"]));
        Assert.IsGreaterThan(sequence, state.Lines[0].Sequence);
    }

    [TestMethod]
    [DataRow(ContainerState.Stopped, "This container is stopped. Existing logs are displayed, but no live log follow is active.")]
    public async Task Open_NonRunningContainer_ShowsSnapshotAndStoppedStatusWithoutFollow(ContainerState state, string status)
    {
        var service = Service(state);
        var runtime = new ContainerLogsRuntime(service);
        await runtime.OpenAsync("a");
        CollectionAssert.AreEqual(new[] { "snapshot" }, Text(runtime));
        Assert.AreEqual(status, runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsError);
        Assert.IsEmpty(service.FollowContainerLogsCalls);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Open_MissingThenFetchFailure_DistinguishesNonErrorStatusAndError()
    {
        var service = Service();
        service.DefaultContainers = [];
        var runtime = new ContainerLogsRuntime(service);
        await runtime.OpenAsync("missing");
        Assert.AreEqual("The selected container does not exist.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsError);
        service.DefaultContainers = Service().DefaultContainers;
        service.GetContainerLogsException = new InvalidOperationException("logs failed");
        await runtime.OpenAsync("a");
        Assert.AreEqual("logs failed", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsError);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Follow_PauseAndResume_RetainsNewestBoundedLinesWhileHideKeepsReaderAlive()
    {
        var service = Service();
        var dispatcher = new HoldingDispatcher();
        var runtime = new ContainerLogsRuntime(service, dispatcher, 3);
        await runtime.OpenAsync("a");
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        dispatcher.Hold = true;
        await service.FollowLogsChannel!.Writer.WriteAsync("paused");
        await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
        dispatcher.Hold = false;
        await runtime.PauseAsync();
        dispatcher.Release();
        CollectionAssert.AreEqual(new[] { "snapshot" }, Text(runtime));
        await runtime.ResumeAsync();
        CollectionAssert.AreEqual(new[] { "snapshot", "paused" }, Text(runtime));
        await runtime.HideAsync();
        for (int i = 0; i < 5; i++) await service.FollowLogsChannel.Writer.WriteAsync($"line-{i}");
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "line-4");
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        CollectionAssert.AreEqual(new[] { "line-2", "line-3", "line-4" }, Text(runtime));
        Assert.AreEqual(0, service.FollowCancellationCount);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Follow_QueuedBurst_CoalescesDeliveryAndBoundsPendingAndDisplayedLines()
    {
        var service = Service();
        var dispatcher = new HoldingDispatcher();
        var consumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.FollowLineConsumed = line => { if (line == "199") consumed.TrySetResult(); };
        var runtime = new ContainerLogsRuntime(service, dispatcher, 3);
        await runtime.OpenAsync("a");
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        dispatcher.Hold = true;
        await service.FollowLogsChannel!.Writer.WriteAsync("0");
        await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
        for (int i = 1; i < 200; i++) await service.FollowLogsChannel.Writer.WriteAsync(i.ToString());
        await consumed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(1, dispatcher.PendingCount);
        dispatcher.Release();
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "199");
        CollectionAssert.AreEqual(new[] { "197", "198", "199" }, Text(runtime));
        await runtime.CloseAsync();
        Assert.AreEqual(1, service.FollowCancellationCount);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Clear_QueuedAndPausedOutput_DiscardsOldFlushButKeepsLiveReader()
    {
        var service = Service();
        var dispatcher = new HoldingDispatcher();
        var runtime = new ContainerLogsRuntime(service, dispatcher, 3);
        await runtime.OpenAsync("a");
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        dispatcher.Hold = true;
        await service.FollowLogsChannel!.Writer.WriteAsync("obsolete");
        await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
        dispatcher.Hold = false;
        await runtime.PauseAsync();
        await runtime.ClearAsync();
        dispatcher.Release();
        await runtime.ResumeAsync();
        await service.FollowLogsChannel.Writer.WriteAsync("fresh");
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "fresh");
        CollectionAssert.AreEqual(new[] { "fresh" }, Text(runtime));
        Assert.AreEqual(0, service.FollowCancellationCount);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Open_NewerSelectionWhileOldQueryWaits_IgnoresOldSnapshotAndDoesNotStartItsReader()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<Container>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service(ContainerState.Stopped);
        service.GetContainersResults.Enqueue(() => gate.Task);
        var runtime = new ContainerLogsRuntime(service);
        Task older = runtime.OpenAsync("old");
        await runtime.OpenAsync("a");
        gate.SetException(new InvalidOperationException("obsolete"));
        await older;
        Assert.AreEqual("a", runtime.Store.GetSnapshot().SelectedId);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsError);
        CollectionAssert.AreEqual(new[] { "snapshot" }, Text(runtime));
        Assert.IsEmpty(service.FollowContainerLogsCalls);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Close_DuringSnapshotFetch_PreventsLateReaderStartupAndPublication()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<Container>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service();
        service.GetContainersResults.Enqueue(() => gate.Task);
        var runtime = new ContainerLogsRuntime(service);
        Task opening = runtime.OpenAsync("a");
        Assert.AreEqual(1, service.GetContainersCallCount);
        await runtime.CloseAsync();
        ContainerLogsState closed = runtime.Store.GetSnapshot();
        gate.SetResult(service.DefaultContainers);
        await opening;
        Assert.AreSame(closed, runtime.Store.GetSnapshot());
        Assert.IsEmpty(service.FollowContainerLogsCalls);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Shutdown_LateReaderFailure_JoinsAndPreservesOriginalErrorWithoutPublication()
    {
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service();
        service.FollowContainerLogsResults.Enqueue(_ => LateLine(gate.Task));
        var runtime = new ContainerLogsRuntime(service);
        await runtime.OpenAsync("a");
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsFalse(shutdown.IsCompleted);
        ContainerLogsState before = runtime.Store.GetSnapshot();
        var failure = new InvalidOperationException("late follow failed");
        gate.SetException(failure);
        Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }

    [TestMethod]
    public async Task Close_OlderUiCompletionAfterNewOpen_DoesNotStopNewReader()
    {
        var service = Service();
        var dispatcher = new DelayedCompletionDispatcher();
        var runtime = new ContainerLogsRuntime(service, dispatcher);
        await runtime.OpenAsync("a");
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        dispatcher.DelayNext = true;
        Task closing = runtime.CloseAsync();
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        await runtime.OpenAsync("a");
        Assert.HasCount(2, service.FollowContainerLogsCalls);
        dispatcher.Completion.SetResult();
        await closing;
        Assert.AreEqual(1, service.FollowCancellationCount);
        await service.FollowLogsChannel!.Writer.WriteAsync("new reader");
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "new reader");
        Assert.IsTrue(runtime.Store.GetSnapshot().IsVisible);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Follow_ReaderFailure_ShowsErrorAndNewOpenRecovers()
    {
        var service = Service();
        service.FollowContainerLogsException = new InvalidOperationException("follow failed");
        var runtime = new ContainerLogsRuntime(service);
        await runtime.OpenAsync("a");
        await WaitForAsync(runtime, state => state.IsError);
        Assert.AreEqual("follow failed", runtime.Store.GetSnapshot().StatusMessage);
        service.FollowContainerLogsException = null;
        await runtime.OpenAsync("a");
        Assert.IsFalse(runtime.Store.GetSnapshot().IsError);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        await service.FollowLogsChannel!.Writer.WriteAsync("recovered");
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "recovered");
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Pause_BufferedBatches_EvictsOldestBeforeResume()
    {
        var service = Service();
        var dispatcher = new HoldingDispatcher();
        var runtime = new ContainerLogsRuntime(service, dispatcher, 2);
        await runtime.OpenAsync("a");
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        await runtime.PauseAsync();
        for (int i = 0; i < 5; i++)
        {
            dispatcher.StartHolding();
            await service.FollowLogsChannel!.Writer.WriteAsync($"paused-{i}");
            await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
            dispatcher.Release();
            CollectionAssert.AreEqual(new[] { "snapshot" }, Text(runtime));
        }
        await runtime.ResumeAsync();
        CollectionAssert.AreEqual(new[] { "paused-3", "paused-4" }, Text(runtime));
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Clear_DuringSnapshotFetch_DropsSnapshotButContinuesNewLiveOutput()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service();
        service.GetContainerLogsResults.Enqueue(() => gate.Task);
        var runtime = new ContainerLogsRuntime(service);
        Task opening = runtime.OpenAsync("a");
        Assert.HasCount(1, service.GetContainerLogsCalls);
        await runtime.ClearAsync();
        gate.SetResult(["cleared snapshot"]);
        await opening;
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        Assert.HasCount(1, service.FollowContainerLogsCalls);
        await service.FollowLogsChannel!.Writer.WriteAsync("fresh");
        await WaitForAsync(runtime, state => state.Lines.LastOrDefault()?.Text == "fresh");
        CollectionAssert.AreEqual(new[] { "fresh" }, Text(runtime));
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Pause_DuringSnapshotFetch_BuffersBoundedSnapshotUntilResume()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service(ContainerState.Stopped);
        service.GetContainerLogsResults.Enqueue(() => gate.Task);
        var runtime = new ContainerLogsRuntime(service, capacity: 2);
        Task opening = runtime.OpenAsync("a");
        Assert.HasCount(1, service.GetContainerLogsCalls);
        await runtime.PauseAsync();
        gate.SetResult(["old", "new", "latest"]);
        await opening;
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsPaused);
        await runtime.ResumeAsync();
        CollectionAssert.AreEqual(new[] { "new", "latest" }, Text(runtime));
        await runtime.ShutdownAsync();
    }

    private static async IAsyncEnumerable<string> LateLine(Task<string> value) { yield return await value; }
    private static string[] Text(ContainerLogsRuntime runtime) => runtime.Store.GetSnapshot().Lines.Select(line => line.Text).ToArray();

    private static async Task WaitForAsync(ContainerLogsRuntime runtime, Func<ContainerLogsState, bool> predicate)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check() { if (predicate(runtime.Store.GetSnapshot())) completion.TrySetResult(); }
        Action unsubscribe = runtime.Store.Subscribe(Check);
        try { Check(); await completion.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { unsubscribe(); }
    }

    private sealed class HoldingDispatcher : IUiDispatcher
    {
        private readonly ConcurrentQueue<Action> _pending = new();
        public volatile bool Hold;
        public int PendingCount => _pending.Count;
        public TaskCompletionSource Queued { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void StartHolding()
        {
            Queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Hold = true;
        }
        public void Invoke(Action action)
        {
            if (Hold) { _pending.Enqueue(action); Queued.TrySetResult(); }
            else action();
        }
        public void Release()
        {
            Hold = false;
            while (_pending.TryDequeue(out Action? action)) action();
        }

    }

}

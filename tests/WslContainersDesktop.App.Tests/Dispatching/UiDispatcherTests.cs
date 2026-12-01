using WslContainersDesktop_App.Dispatching;

namespace WslContainersDesktop_App_Tests.Dispatching;

[TestClass]
public sealed class UiDispatcherTests
{
    [TestMethod]
    public async Task InvokeAsync_DeferredAction_WaitsForMutationCompletion()
    {
        var dispatcher = new DeferredDispatcher();
        int calls = 0;
        Task pending = ((IUiDispatcher)dispatcher).InvokeAsync(() => calls++);

        Assert.IsFalse(pending.IsCompleted);
        Assert.AreEqual(0, calls);
        dispatcher.Pending!.Invoke();
        await pending;
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task InvokeAsync_ActionFails_PropagatesOriginalFailure()
    {
        IUiDispatcher dispatcher = new ImmediateUiDispatcher();
        var failure = new InvalidOperationException("listener failed");

        InvalidOperationException actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => dispatcher.InvokeAsync(() => throw failure));

        Assert.AreSame(failure, actual);
    }

    [TestMethod]
    public async Task InvokeAsync_QueueRejects_PropagatesFailureWithoutHanging()
    {
        var failure = new InvalidOperationException("queue stopped");
        IUiDispatcher dispatcher = new RejectingDispatcher(failure);

        InvalidOperationException actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => dispatcher.InvokeAsync(() => { }));

        Assert.AreSame(failure, actual);
    }

    [TestMethod]
    public async Task InvokeAsync_CancelBeforeQueuedActionRuns_DoesNotMutate()
    {
        var dispatcher = new DeferredDispatcher();
        using var cancellation = new CancellationTokenSource();
        int calls = 0;
        Task pending = ((IUiDispatcher)dispatcher).InvokeAsync(() => calls++, cancellation.Token);
        cancellation.Cancel();
        dispatcher.Pending!.Invoke();
        try
        {
            await pending;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.AreEqual(0, calls);
        Assert.IsTrue(pending.IsCanceled);
    }

    [TestMethod]
    public async Task InvokeAsync_QueuedCallbackNeverRuns_CancellationReleasesWaiter()
    {
        var dispatcher = new DeferredDispatcher();
        using var cancellation = new CancellationTokenSource();
        int calls = 0;
        Task pending = ((IUiDispatcher)dispatcher).InvokeAsync(() => calls++, cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public async Task InvokeAsync_CancellationDuringRunningMutation_WaitsUntilMutationExits()
    {
        var dispatcher = new WorkerDispatcher();
        using var cancellation = new CancellationTokenSource();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task pending = ((IUiDispatcher)dispatcher).InvokeAsync(() =>
        {
            entered.Set();
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(3)));
        }, cancellation.Token);
        try
        {
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(3)));
            cancellation.Cancel();
            Assert.IsFalse(pending.IsCompleted);
        }
        finally
        {
            release.Set();
            await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
            await dispatcher.Executed!;
        }
    }

    private sealed class WorkerDispatcher : IUiDispatcher
    {
        public Task? Executed { get; private set; }
        public void Invoke(Action action) => Executed = Task.Run(action);
    }

    private sealed class DeferredDispatcher : IUiDispatcher
    {
        public Action? Pending { get; private set; }
        public void Invoke(Action action) => Pending = action;
    }

    private sealed class RejectingDispatcher(Exception failure) : IUiDispatcher
    {
        public void Invoke(Action action) => throw failure;
    }
}

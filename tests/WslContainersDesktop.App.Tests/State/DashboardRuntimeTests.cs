using WslContainersDesktop.Application.Ports;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Dispatching;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class DashboardRuntimeTests
{
    [TestMethod]
    public async Task Refresh_ConcurrentCallsAndNextRefresh_SingleflightsThenAllowsNewQueryOnDispatcher()
    {
        var gate = new TaskCompletionSource<DashboardSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeDashboardService { GetSnapshotAsyncFunc = _ => gate.Task };
        var dispatcher = new RecordingDispatcher();
        var runtime = new DashboardRuntime(service, dispatcher);
        int changes = 0;
        bool outsideDispatcher = false;
        runtime.Store.Subscribe(() =>
        {
            changes++;
            outsideDispatcher |= !dispatcher.IsDispatching;
        });

        Task first = runtime.RefreshAsync();
        Task duplicate = runtime.RefreshAsync();
        Assert.AreEqual(1, service.GetSnapshotCallCount);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsStatsLoading);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsStatsEmpty);
        gate.SetResult(DashboardStateTests.Snapshot());
        await Task.WhenAll(first, duplicate);
        Assert.AreEqual(2, runtime.Store.GetSnapshot().RunningContainerCount);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsRefreshing);
        Assert.IsGreaterThan(0, changes);
        Assert.IsFalse(outsideDispatcher);
        service.GetSnapshotAsyncFunc = null;
        service.Snapshot = new();
        await runtime.RefreshAsync();
        Assert.AreEqual(2, service.GetSnapshotCallCount);
        Assert.AreEqual(0, runtime.Store.GetSnapshot().RunningContainerCount);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsStatsEmpty);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Refresh_UnexpectedFailureOrForeignCancellation_PropagatesAndClearsLoading(bool foreignCancellation)
    {
        Exception expected = foreignCancellation
            ? new OperationCanceledException(new CancellationToken(canceled: true))
            : new InvalidOperationException("dashboard failed");
        var service = new FakeDashboardService
        {
            GetSnapshotAsyncFunc = _ => Task.FromException<DashboardSnapshot>(expected),
        };
        var runtime = new DashboardRuntime(service);
        Exception? actual = null;

        try { await runtime.RefreshAsync(); }
        catch (Exception error) { actual = error; }

        Assert.AreSame(expected, actual);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsRefreshing);
        service.GetSnapshotAsyncFunc = null;
        service.Snapshot = DashboardStateTests.Snapshot();
        await runtime.RefreshAsync();
        Assert.AreEqual(2, runtime.Store.GetSnapshot().RunningContainerCount);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Shutdown_PendingResultOrRealFailure_JoinsWithoutPublicationAndRejectsNewWork(bool fails)
    {
        var gate = new TaskCompletionSource<DashboardSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestToken = default;
        var service = new FakeDashboardService
        {
            GetSnapshotAsyncFunc = token => { requestToken = token; return gate.Task; },
        };
        var runtime = new DashboardRuntime(service);
        Task work = runtime.RunFromUiAsync(runtime.RefreshAsync);
        DashboardState pending = runtime.Store.GetSnapshot();

        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsTrue(requestToken.IsCancellationRequested);
        Assert.IsFalse(shutdown.IsCompleted);
        var failure = new InvalidOperationException("late dashboard failure");
        if (fails) gate.SetException(failure);
        else gate.SetResult(DashboardStateTests.Snapshot());
        await work;
        if (fails)
        {
            Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
            Assert.AreSame(failure, actual);
        }
        else await shutdown;
        Assert.AreSame(pending, runtime.Store.GetSnapshot());
        Assert.ThrowsExactly<ObjectDisposedException>(() => runtime.RefreshAsync());
        await runtime.RunFromUiAsync(runtime.RefreshAsync);
    }

    [TestMethod]
    public async Task Shutdown_CooperativeCancellation_CancelsAndJoinsTheServiceRequest()
    {
        var service = new FakeDashboardService
        {
            GetSnapshotAsyncFunc = async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return DashboardStateTests.Snapshot();
            },
        };
        var runtime = new DashboardRuntime(service);
        Task work = runtime.RunFromUiAsync(runtime.RefreshAsync);
        Assert.AreEqual(1, service.GetSnapshotCallCount);

        await runtime.ShutdownAsync();
        await work;

        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsTrue(work.IsCompletedSuccessfully);
    }

    private sealed class RecordingDispatcher : IUiDispatcher
    {
        public bool IsDispatching { get; private set; }

        public void Invoke(Action action)
        {
            IsDispatching = true;
            try { action(); }
            finally { IsDispatching = false; }
        }
    }
}

using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Dispatching;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerListRuntimeTests
{
    private static Container Row(string id = "a", ContainerState state = ContainerState.Stopped) =>
        new(id, $"name-{id}", "ubuntu:latest", state, DateTimeOffset.UnixEpoch);

    [TestMethod]
    public async Task Refresh_ReverseCompletion_DiscardsOlderResultAndError()
    {
        var first = new TaskCompletionSource<IReadOnlyList<Container>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<IReadOnlyList<Container>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService();
        service.GetContainersResults.Enqueue(() => first.Task);
        service.GetContainersResults.Enqueue(() => second.Task);
        var runtime = new ContainerListRuntime(service);
        Task older = runtime.RefreshAsync();
        Task newer = runtime.RefreshAsync();
        Assert.AreEqual(2, service.GetContainersCallCount);
        second.SetResult([Row("new")]);
        await newer;
        first.SetException(new InvalidOperationException("obsolete"));
        await older;
        Assert.AreEqual("new", runtime.Store.GetSnapshot().Containers.Single().Id);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow(ContainerRowOperation.Starting)]
    [DataRow(ContainerRowOperation.Stopping)]
    [DataRow(ContainerRowOperation.Restarting)]
    [DataRow(ContainerRowOperation.Deleting)]
    public async Task Lifecycle_InFlight_BusyAndCrossOperationSingleFlightAreOwnedById(ContainerRowOperation operation)
    {
        Container original = Row(state: operation is ContainerRowOperation.Starting or ContainerRowOperation.Deleting
            ? ContainerState.Stopped : ContainerState.Running);
        Container updated = original with { State = operation == ContainerRowOperation.Stopping ? ContainerState.Stopped : ContainerState.Running };
        var gate = new TaskCompletionSource<Container>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService
        {
            StartAsyncGate = gate, StopAsyncGate = gate, RestartAsyncGate = gate, DeleteAsyncGate = deleted,
            StartResult = updated, StopResult = updated, RestartResult = updated,
            DefaultContainers = [updated],
        };
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([original]));
        Task work = Execute(runtime, operation);
        Assert.AreEqual(operation, runtime.Store.GetSnapshot().PendingOperations.GetValueOrDefault("a"));
        await runtime.RestartAsync("a");
        Assert.AreEqual(1, service.StartCalls.Count + service.StopCalls.Count + service.RestartCalls.Count + service.DeleteCalls.Count);
        gate.SetResult(updated);
        deleted.SetResult(true);
        await work;
        Assert.IsEmpty(runtime.Store.GetSnapshot().PendingOperations);
        if (operation == ContainerRowOperation.Deleting)
        {
            Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
            Assert.AreEqual(0, service.GetContainersCallCount);
        }
        else Assert.AreEqual(updated.State, runtime.Store.GetSnapshot().Containers.Single().State);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Start_MetadataRefreshCrossesOperation_OptimisticResultTargetsLiveRowAndSurvivesRecoveryFailure()
    {
        var gate = new TaskCompletionSource<Container>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService { StartAsyncGate = gate, StartResult = Row(state: ContainerState.Running) };
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([Row()]));
        Task start = runtime.StartAsync("a");
        Assert.HasCount(1, service.StartCalls);
        service.DefaultContainers = [Row() with { Name = "renamed" }];
        await runtime.RefreshAsync();
        Assert.AreEqual("renamed", runtime.Store.GetSnapshot().Containers.Single().Name);
        Assert.AreEqual(ContainerRowOperation.Starting, runtime.Store.GetSnapshot().PendingOperations["a"]);
        service.GetContainersResults.Enqueue(() => Task.FromException<IReadOnlyList<Container>>(new InvalidOperationException("sync failed")));
        gate.SetResult(Row(state: ContainerState.Running));
        await start;
        Assert.AreEqual("renamed", runtime.Store.GetSnapshot().Containers.Single().Name);
        Assert.AreEqual(ContainerState.Running, runtime.Store.GetSnapshot().Containers.Single().State);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(runtime.Store.GetSnapshot().PendingOperations);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_FailsAfterConcurrentQueryAndRecoveryFails_RestoresOriginalRowWithNoBusyState()
    {
        Container original = Row();
        var service = new FakeContainerManagementService
        {
            DeleteAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            DefaultContainers = [original],
        };
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([original]));
        Task deletion = runtime.DeleteAsync("a");
        Assert.HasCount(1, service.DeleteCalls);
        await runtime.RefreshAsync();
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        service.GetContainersResults.Enqueue(() => Task.FromException<IReadOnlyList<Container>>(new InvalidOperationException("sync failed")));
        service.DeleteException = new InvalidOperationException("delete failed");
        service.DeleteAsyncGate.SetResult(true);
        await deletion;
        Assert.AreSame(original, runtime.Store.GetSnapshot().Containers.Single());
        Assert.IsEmpty(runtime.Store.GetSnapshot().PendingOperations);
        Assert.AreEqual("delete failed", runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_FailsButRecoveryConfirmsMissing_DoesNotInventRestoredRow()
    {
        var service = new FakeContainerManagementService { DeleteException = new InvalidOperationException("delete failed") };
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([Row()]));
        await runtime.DeleteAsync("a");
        Assert.HasCount(1, service.DeleteCalls);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        Assert.AreEqual("delete failed", runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task DifferentIds_ConcurrentOperations_PreserveIndependentBusyAndConvergeAfterLastMutation()
    {
        var service = new FakeContainerManagementService
        {
            StartAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            StopAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            StartResult = Row("a", ContainerState.Running),
            StopResult = Row("b", ContainerState.Stopped),
            DefaultContainers = [Row("a", ContainerState.Running), Row("b", ContainerState.Stopped)],
        };
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([Row(), Row("b", ContainerState.Running)]));
        Task starting = runtime.StartAsync("a");
        Task stopping = runtime.StopAsync("b");
        Assert.HasCount(2, runtime.Store.GetSnapshot().PendingOperations);
        service.StopAsyncGate.SetResult(service.StopResult);
        await stopping;
        Assert.AreEqual(ContainerRowOperation.Starting, runtime.Store.GetSnapshot().PendingOperations.Single().Value);
        Assert.AreEqual(ContainerState.Stopped, runtime.Store.GetSnapshot().Containers.Single(row => row.Id == "b").State);
        service.StartAsyncGate.SetResult(service.StartResult);
        await starting;
        Assert.IsEmpty(runtime.Store.GetSnapshot().PendingOperations);
        Assert.AreEqual(ContainerState.Running, runtime.Store.GetSnapshot().Containers.Single(row => row.Id == "a").State);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_OlderQueryCompletesAfterSuccess_DoesNotResurrectDeletedRow()
    {
        var old = new TaskCompletionSource<IReadOnlyList<Container>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService();
        service.GetContainersResults.Enqueue(() => old.Task);
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([Row()]));
        Task query = runtime.RefreshAsync();
        Assert.AreEqual(1, service.GetContainersCallCount);
        await runtime.DeleteAsync("a");
        old.SetResult([Row()]);
        await query;
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Overlap_OtherOperationFailsThenSuccessCompletes_KeepsFailureThroughSettledReload()
    {
        var service = new FakeContainerManagementService
        {
            StartAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            DeleteException = new InvalidOperationException("other write failed"),
            StartResult = Row("a", ContainerState.Running),
            DefaultContainers = [Row("a", ContainerState.Running), Row("b")],
        };
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([Row("a"), Row("b")]));
        Task start = runtime.StartAsync("a");
        Assert.HasCount(1, service.StartCalls);
        await runtime.DeleteAsync("b");
        Assert.AreEqual("other write failed", runtime.Store.GetSnapshot().ErrorMessage);
        service.StartAsyncGate.SetResult(service.StartResult);
        await start;
        Assert.AreEqual("other write failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(runtime.Store.GetSnapshot().PendingOperations);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow("refresh")]
    [DataRow("start")]
    [DataRow("stop")]
    [DataRow("restart")]
    [DataRow("delete")]
    public async Task Shutdown_LateOriginalFailure_IsJoinedWithoutStatePublication(string operation)
    {
        var gate = new TaskCompletionSource<Container>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService
        {
            StartAsyncGate = gate, StopAsyncGate = gate, RestartAsyncGate = gate, DeleteAsyncGate = deletion,
        };
        var failure = new InvalidOperationException("late failure");
        service.GetContainersResults.Enqueue(async () => { await deletion.Task; throw failure; });
        var runtime = new ContainerListRuntime(service);
        runtime.Store.Dispatch(new ContainerListAction.Loaded([Row(state: operation is "stop" or "restart" ? ContainerState.Running : ContainerState.Stopped)]));
        Task work = runtime.RunFromUiAsync(() => operation switch
        {
            "start" => runtime.StartAsync("a"), "stop" => runtime.StopAsync("a"),
            "restart" => runtime.RestartAsync("a"), "delete" => runtime.DeleteAsync("a"), _ => runtime.RefreshAsync(),
        });
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsFalse(shutdown.IsCompleted);
        ContainerListState before = runtime.Store.GetSnapshot();
        service.StartException = failure;
        service.StopException = failure;
        service.RestartException = failure;
        service.DeleteException = failure;
        gate.SetResult(Row());
        deletion.SetResult(true);
        await work;
        Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }

    private static Task Execute(ContainerListRuntime runtime, ContainerRowOperation operation) => operation switch
    {
        ContainerRowOperation.Starting => runtime.StartAsync("a"),
        ContainerRowOperation.Stopping => runtime.StopAsync("a"),
        ContainerRowOperation.Restarting => runtime.RestartAsync("a"),
        _ => runtime.DeleteAsync("a"),
    };
}

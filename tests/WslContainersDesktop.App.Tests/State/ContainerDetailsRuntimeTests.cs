using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;
using static WslContainersDesktop_App_Tests.State.ContainerDetailsStateTests;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerDetailsRuntimeTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Open_ReverseCompletion_DiscardsOlderResultOrFailure(bool olderFails)
    {
        var first = new TaskCompletionSource<ContainerDetail>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<ContainerDetail>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService();
        service.GetContainerDetailResults.Enqueue(() => first.Task);
        service.GetContainerDetailResults.Enqueue(() => second.Task);
        var runtime = new ContainerDetailsRuntime(service);
        Task older = runtime.OpenAsync("a");
        Task newer = runtime.OpenAsync("b");
        Assert.HasCount(2, service.GetContainerDetailCalls);
        second.SetResult(Detail("b"));
        await newer;
        if (olderFails) first.SetException(new InvalidOperationException("obsolete"));
        else first.SetResult(Detail("a"));
        await older;
        Assert.AreEqual("b", runtime.Store.GetSnapshot().SelectedId);
        Assert.AreEqual("b", runtime.Store.GetSnapshot().Detail!.Id);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Close_DuringPendingRequest_RejectsLateDetailWithoutReopening()
    {
        var gate = new TaskCompletionSource<ContainerDetail>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService();
        service.GetContainerDetailResults.Enqueue(() => gate.Task);
        var runtime = new ContainerDetailsRuntime(service);
        Task opening = runtime.OpenAsync("a");
        Assert.HasCount(1, service.GetContainerDetailCalls);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsVisible);
        await runtime.CloseAsync();
        ContainerDetailsState closed = runtime.Store.GetSnapshot();
        gate.SetResult(Detail());
        await opening;
        Assert.AreSame(closed, runtime.Store.GetSnapshot());
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Open_FailureThenNewSelection_ShowsErrorAndRecoversForCurrentSelection()
    {
        var service = new FakeContainerManagementService { GetContainerDetailException = new InvalidOperationException("detail failed") };
        var runtime = new ContainerDetailsRuntime(service);
        await runtime.OpenAsync("a");
        Assert.AreEqual("detail failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsVisible);
        service.GetContainerDetailException = null;
        service.ContainerDetail = Detail("b");
        await runtime.OpenAsync("b");
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual("b", runtime.Store.GetSnapshot().Detail!.Id);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Shutdown_LateOriginalFailure_JoinsWithoutPublication()
    {
        var gate = new TaskCompletionSource<ContainerDetail>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService();
        service.GetContainerDetailResults.Enqueue(() => gate.Task);
        var runtime = new ContainerDetailsRuntime(service);
        Task work = runtime.RunFromUiAsync(() => runtime.OpenAsync("a"));
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsFalse(shutdown.IsCompleted);
        ContainerDetailsState before = runtime.Store.GetSnapshot();
        var failure = new InvalidOperationException("late failure");
        gate.SetException(failure);
        await work;
        Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }

    [TestMethod]
    public async Task Close_AfterNewOpenWhilePreviousCloseCompletionWaits_IsNotDropped()
    {
        var service = new FakeContainerManagementService { ContainerDetail = Detail("a") };
        var dispatcher = new DelayedCompletionDispatcher();
        var runtime = new ContainerDetailsRuntime(service, dispatcher);
        await runtime.OpenAsync("a");
        dispatcher.DelayNext = true;
        Task firstClose = runtime.CloseAsync();
        await runtime.OpenAsync("b");
        Assert.IsTrue(runtime.Store.GetSnapshot().IsVisible);
        await runtime.CloseAsync();
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        dispatcher.Completion.SetResult();
        await firstClose;
        await runtime.ShutdownAsync();
    }
}

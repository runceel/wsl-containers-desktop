using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ImagesRuntimeTests
{
    private static ContainerImage Image(string id = "image", string tag = "latest") =>
        new(id, "ubuntu", tag, 120, DateTimeOffset.UnixEpoch);

    [TestMethod]
    public async Task Refresh_ReverseCompletion_DiscardsOlderResultAndError()
    {
        var first = new TaskCompletionSource<IReadOnlyList<ContainerImage>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<IReadOnlyList<ContainerImage>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeImageManagementService();
        service.GetImagesResults.Enqueue(() => first.Task);
        service.GetImagesResults.Enqueue(() => second.Task);
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        Task older = runtime.RefreshAsync();
        Task newer = runtime.RefreshAsync();
        Assert.AreEqual(2, service.GetImagesCallCount);
        second.SetResult([Image("new")]);
        await newer;
        first.SetException(new InvalidOperationException("obsolete"));
        await older;
        Assert.AreEqual("new", runtime.Store.GetSnapshot().Images.Single().Id);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Pull_TrimSingleFlightAndLaterInput_PublishesListAndPreservesConcurrentEdit()
    {
        var service = new FakeImageManagementService
        {
            PullGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            PullResultImages = [Image()],
        };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("  ubuntu:latest  "));
        Task pulling = runtime.PullAsync();
        await runtime.PullAsync();
        Assert.HasCount(1, service.PullCalls);
        Assert.AreEqual("ubuntu:latest", service.PullCalls[0]);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsPulling);
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("next"));
        service.PullGate.SetResult(true);
        await pulling;
        Assert.HasCount(1, runtime.Store.GetSnapshot().Images);
        Assert.AreEqual("next", runtime.Store.GetSnapshot().PullReference);
        Assert.AreEqual("Pull completed.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsPulling);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Pull_ValidationWriteAndReloadFailures_PreserveInputAndCompletedPullSemantics()
    {
        var service = new FakeImageManagementService();
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.PullAsync();
        Assert.AreEqual("Image reference is required.", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.PullCalls);
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("ubuntu:latest"));
        service.PullException = new InvalidOperationException("pull failed");
        await runtime.PullAsync();
        Assert.AreEqual("pull failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual("ubuntu:latest", runtime.Store.GetSnapshot().PullReference);
        service.PullException = null;
        service.GetImagesException = new InvalidOperationException("list failed");
        await runtime.PullAsync();
        Assert.AreEqual("list failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual("Pull completed.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.AreEqual("", runtime.Store.GetSnapshot().PullReference);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsPulling);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_TagAliases_ShareResourceSingleFlightAndRetainSeparateRowIdentity()
    {
        var service = new FakeImageManagementService
        {
            DefaultImages = [Image(tag: "latest"), Image(tag: "stable")],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync(ImageIdentity.Key(Image(tag: "stable")));
        await runtime.DeleteAsync(ImageIdentity.Key(Image(tag: "latest")));
        Assert.HasCount(1, service.DeleteCalls);
        Assert.IsTrue(runtime.Store.GetSnapshot().BusyIds.Contains("image"));
        service.DeleteGate.SetResult(true);
        await deletion;
        Assert.HasCount(1, runtime.Store.GetSnapshot().Images);
        Assert.AreEqual("latest", runtime.Store.GetSnapshot().Images[0].Tag);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyIds);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Run_SingleFlightAndCapturedInputs_PreserveLaterEditsAndReportFailure()
    {
        var containers = new FakeContainerManagementService { RunGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var service = new FakeImageManagementService { DefaultImages = [Image()] };
        var runtime = new ImagesRuntime(service, containers);
        await runtime.RefreshAsync();
        var submitted = new ImageRunInputs(" web ", true, "8080:80", "FOO=bar", "echo hi");
        runtime.Store.Dispatch(new ImagesAction.RunInputsChanged(submitted));
        Task starting = runtime.RunAsync(ImageIdentity.Key(Image()));
        await runtime.RunAsync(ImageIdentity.Key(Image()));
        Assert.HasCount(1, containers.RunRequests);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsRunningImage);
        Assert.AreEqual("web", containers.RunRequests[0].ContainerName);
        runtime.Store.Dispatch(new ImagesAction.RunInputsChanged(submitted with { ContainerName = "next" }));
        containers.RunGate.SetResult(true);
        await starting;
        Assert.AreEqual("next", runtime.Store.GetSnapshot().RunInputs.ContainerName);
        Assert.AreEqual("Container started.", runtime.Store.GetSnapshot().StatusMessage);
        containers.RunException = new InvalidOperationException("start failed");
        await runtime.RunAsync(ImageIdentity.Key(Image()));
        Assert.AreEqual("start failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        Assert.AreEqual("next", runtime.Store.GetSnapshot().RunInputs.ContainerName);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsRunningImage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_QueryCrossesPendingDeletion_DoesNotResurrectDeletedImage()
    {
        var old = new TaskCompletionSource<IReadOnlyList<ContainerImage>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeImageManagementService
        {
            DefaultImages = [Image()],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.RefreshAsync();
        service.GetImagesResults.Enqueue(() => old.Task);
        Task query = runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync(ImageIdentity.Key(Image()));
        Assert.HasCount(1, service.DeleteCalls);
        service.DeleteGate.SetResult(true);
        await deletion;
        old.SetResult([Image()]);
        await query;
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Pull_OverlappingDelete_ConvergesAfterLastMutation()
    {
        var service = new FakeImageManagementService
        {
            DefaultImages = [Image("old")],
            PullResultImages = [Image("old"), Image("new")],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync(ImageIdentity.Key(Image("old")));
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("ubuntu:latest"));
        await runtime.PullAsync();
        Assert.HasCount(1, service.DeleteCalls);
        service.DefaultImages = [Image("new")];
        service.DeleteGate.SetResult(true);
        await deletion;
        Assert.HasCount(1, runtime.Store.GetSnapshot().Images);
        Assert.AreEqual("new", runtime.Store.GetSnapshot().Images[0].Id);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Pull_OverlappingDeleteFailure_SettledReloadDoesNotEraseMutationError()
    {
        var service = new FakeImageManagementService
        {
            DefaultImages = [Image("old")],
            PullResultImages = [Image("old"), Image("new")],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync(ImageIdentity.Key(Image("old")));
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("ubuntu:latest"));
        await runtime.PullAsync();
        service.DefaultImages = [Image("old"), Image("new")];
        service.DeleteException = new InvalidOperationException("delete failed");
        service.DeleteGate.SetResult(true);
        await deletion;
        Assert.HasCount(2, runtime.Store.GetSnapshot().Images);
        Assert.AreEqual("delete failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyIds);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow("pull")]
    [DataRow("delete")]
    [DataRow("run")]
    public async Task Overlap_OtherOperationFailsBeforeSuccess_DoesNotEraseItsError(string succeeding)
    {
        var service = new FakeImageManagementService
        {
            DefaultImages = [Image()],
            PullResultImages = [Image()],
            PullGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var containers = new FakeContainerManagementService
        {
            RunGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runtime = new ImagesRuntime(service, containers);
        await runtime.RefreshAsync();
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("ubuntu:latest"));
        string key = ImageIdentity.Key(Image());
        Task success = succeeding switch
        {
            "pull" => runtime.PullAsync(),
            "delete" => runtime.DeleteAsync(key),
            _ => runtime.RunAsync(key),
        };
        if (succeeding == "delete")
        {
            service.PullException = new InvalidOperationException("other write failed");
            Task failure = runtime.PullAsync();
            service.PullGate.SetResult(true);
            await failure;
        }
        else
        {
            service.DeleteException = new InvalidOperationException("other write failed");
            Task failure = runtime.DeleteAsync(key);
            service.DeleteGate.SetResult(true);
            await failure;
        }
        Assert.AreEqual("other write failed", runtime.Store.GetSnapshot().ErrorMessage);
        if (succeeding == "pull") service.PullGate.SetResult(true);
        else if (succeeding == "delete") service.DeleteGate.SetResult(true);
        else containers.RunGate.SetResult(true);
        await success;
        Assert.AreEqual("other write failed", runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task SettledReload_NewerRunFailureArrives_DoesNotRestoreOlderMutationError()
    {
        var service = new FakeImageManagementService
        {
            DefaultImages = [Image()],
            PullResultImages = [Image()],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var containers = new FakeContainerManagementService();
        var runtime = new ImagesRuntime(service, containers);
        await runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync(ImageIdentity.Key(Image()));
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("ubuntu:latest"));
        await runtime.PullAsync();
        var reload = new TaskCompletionSource<IReadOnlyList<ContainerImage>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GetImagesResults.Enqueue(() => { queried.SetResult(); return reload.Task; });
        service.DeleteException = new InvalidOperationException("older delete failure");
        service.DeleteGate.SetResult(true);
        await queried.Task;
        containers.RunException = new InvalidOperationException("newer run failure");
        await runtime.RunAsync(ImageIdentity.Key(Image()));
        Assert.AreEqual("newer run failure", runtime.Store.GetSnapshot().ErrorMessage);
        reload.SetResult([Image()]);
        await deletion;
        Assert.AreEqual("newer run failure", runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow("refresh")]
    [DataRow("pull")]
    [DataRow("delete")]
    [DataRow("run")]
    public async Task Shutdown_LateServiceFailure_IsJoinedAndReportedWithoutLatePublication(string operation)
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeImageManagementService { PullGate = gate, DeleteGate = gate };
        var containers = new FakeContainerManagementService { RunGate = gate };
        var runtime = new ImagesRuntime(service, containers);
        runtime.Store.Dispatch(new ImagesAction.Loaded([Image()]));
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("ubuntu:latest"));
        var failure = new InvalidOperationException("late failure");
        service.GetImagesResults.Enqueue(async () => { await gate.Task; throw failure; });
        Task work = runtime.RunFromUiAsync(() => operation switch
        {
            "pull" => runtime.PullAsync(),
            "delete" => runtime.DeleteAsync(ImageIdentity.Key(Image())),
            "run" => runtime.RunAsync(ImageIdentity.Key(Image())),
            _ => runtime.RefreshAsync(),
        });
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsFalse(shutdown.IsCompleted);
        ImagesState before = runtime.Store.GetSnapshot();
        service.PullException = failure;
        service.DeleteException = failure;
        containers.RunException = failure;
        gate.SetResult(true);
        await work;
        Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }
}

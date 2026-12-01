using WslContainersDesktop.Application.Exceptions;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class VolumesRuntimeTests
{
    private static ContainerVolume Volume(string name, params string[] references) =>
        new(name, "guest", DateTimeOffset.UnixEpoch, references);

    [TestMethod]
    public async Task Refresh_ReverseCompletion_DiscardsOlderResultAndFailure()
    {
        var service = new ControlledService();
        var runtime = new VolumesRuntime(service);
        Task first = runtime.RefreshAsync();
        Task second = runtime.RefreshAsync();
        Assert.HasCount(2, service.Queries);
        service.Queries[1].SetResult([Volume("latest")]);
        await second;
        service.Queries[0].SetException(new InvalidOperationException("obsolete"));
        await first;
        Assert.HasCount(1, runtime.Store.GetSnapshot().Volumes);
        Assert.AreEqual("latest", runtime.Store.GetSnapshot().Volumes[0].Name);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_RefreshesAcrossPendingMutation_DoNotResurrectOrLoseBusyIdentity()
    {
        var service = new ControlledService();
        var runtime = new VolumesRuntime(service);
        Task initial = runtime.RefreshAsync();
        Assert.HasCount(1, service.Queries);
        service.Queries[0].SetResult([Volume("data")]);
        await initial;
        Task beforeDelete = runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync("data");
        Task duringDelete = runtime.RefreshAsync();
        await runtime.DeleteAsync("data");
        Assert.HasCount(1, service.Deletes);
        Assert.IsTrue(runtime.Store.GetSnapshot().BusyNames.Contains("data"));
        service.Queries[2].SetResult([Volume("data", "new-reference")]);
        await duringDelete;
        Assert.IsTrue(runtime.Store.GetSnapshot().BusyNames.Contains("data"));
        service.Deletes[0].SetResult();
        await service.WaitForQueryCountAsync(4);
        service.Queries[3].SetResult([]);
        await deletion;
        service.Queries[1].SetResult([Volume("data")]);
        await beforeDelete;
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Create_TrimSingleFlightAndEmptyReload_UsesCreatedResultAndPreservesLaterInput()
    {
        var service = new FakeVolumeManagementService { CreateGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new VolumesRuntime(service);
        runtime.Store.Dispatch(new VolumesAction.InputChanged("  data  "));
        Task creation = runtime.CreateAsync();
        await runtime.CreateAsync();
        Assert.HasCount(1, service.CreateCalls);
        Assert.AreEqual("data", service.CreateCalls[0]);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsCreating);
        runtime.Store.Dispatch(new VolumesAction.InputChanged("next"));
        service.CreateGate.SetResult(true);
        await creation;
        Assert.HasCount(1, runtime.Store.GetSnapshot().Volumes);
        Assert.AreEqual("data", runtime.Store.GetSnapshot().Volumes[0].Name);
        Assert.AreEqual("next", runtime.Store.GetSnapshot().NewVolumeName);
        Assert.AreEqual("Volume created.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsCreating);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Create_ValidationWriteAndReloadFailures_KeepExplicitErrorAndCorrectInput()
    {
        var service = new FakeVolumeManagementService();
        var runtime = new VolumesRuntime(service);
        await runtime.CreateAsync();
        Assert.AreEqual("Volume name is required.", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.CreateCalls);
        runtime.Store.Dispatch(new VolumesAction.InputChanged("data"));
        service.CreateException = new InvalidOperationException("write failed");
        await runtime.CreateAsync();
        Assert.AreEqual("write failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual("data", runtime.Store.GetSnapshot().NewVolumeName);
        service.CreateException = null;
        service.GetVolumesException = new InvalidOperationException("reload failed");
        await runtime.CreateAsync();
        Assert.AreEqual("reload failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual("", runtime.Store.GetSnapshot().NewVolumeName);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsCreating);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_InUseAndServiceFailure_KeepRowsAndReleaseIdentityBusy()
    {
        var service = new FakeVolumeManagementService { DefaultVolumes = [Volume("data", "web")] };
        var runtime = new VolumesRuntime(service);
        await runtime.RefreshAsync();
        await runtime.DeleteAsync("data");
        Assert.AreEqual("Volume 'data' is in use by: web", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.DeleteCalls);
        service.DefaultVolumes = [Volume("data")];
        await runtime.RefreshAsync();
        service.DeleteException = new VolumeInUseException("data", ["worker"]);
        await runtime.DeleteAsync("data");
        Assert.AreEqual("Volume 'data' is in use by: worker", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.HasCount(1, runtime.Store.GetSnapshot().Volumes);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Shutdown_UncooperativeQuery_JoinsWithoutPublishingLateRows()
    {
        var service = new ControlledService();
        var runtime = new VolumesRuntime(service);
        Task query = runtime.RunFromUiAsync(runtime.RefreshAsync);
        Assert.HasCount(1, service.Queries);
        VolumesState before = runtime.Store.GetSnapshot();
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(service.LastToken.IsCancellationRequested);
        Assert.IsFalse(shutdown.IsCompleted);
        service.Queries[0].SetResult([Volume("late")]);
        await Task.WhenAll(query, shutdown);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
        await runtime.RunFromUiAsync(runtime.RefreshAsync);
        Assert.HasCount(1, service.Queries);
    }

    [TestMethod]
    [DataRow("refresh")]
    [DataRow("create")]
    [DataRow("delete")]
    public async Task Shutdown_LateServiceFailure_RemainsObservableOnOwner(string operation)
    {
        var service = new ControlledService();
        var runtime = new VolumesRuntime(service);
        runtime.Store.Dispatch(new VolumesAction.Loaded([VolumeRowState.FromVolume(Volume("data"))]));
        runtime.Store.Dispatch(new VolumesAction.InputChanged("next"));
        Task work = runtime.RunFromUiAsync(() => operation switch
        {
            "create" => runtime.CreateAsync(),
            "delete" => runtime.DeleteAsync("data"),
            _ => runtime.RefreshAsync(),
        });
        var failure = new InvalidOperationException("late service failure");
        Task shutdown = runtime.ShutdownAsync();
        switch (operation)
        {
            case "create": service.Creation.SetException(failure); break;
            case "delete": service.Deletes[0].SetException(failure); break;
            default: service.Queries[0].SetException(failure); break;
        }
        await work;
        Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Create_OverlappingDelete_ConvergesAfterLastMutationWithoutResurrection(bool emptyFinalList)
    {
        var service = new FakeVolumeManagementService
        {
            DefaultVolumes = [Volume("old")],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runtime = new VolumesRuntime(service);
        await runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync("old");
        runtime.Store.Dispatch(new VolumesAction.InputChanged("new"));
        service.DefaultVolumes = [Volume("old"), Volume("new")];
        await runtime.CreateAsync();
        service.DefaultVolumes = emptyFinalList ? [] : [Volume("new")];
        service.DeleteGate.SetResult(true);
        await deletion;

        Assert.HasCount(1, runtime.Store.GetSnapshot().Volumes);
        Assert.AreEqual("new", runtime.Store.GetSnapshot().Volumes[0].Name);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    private sealed class ControlledService : IVolumeManagementService
    {
        internal List<TaskCompletionSource<IReadOnlyList<ContainerVolume>>> Queries { get; } = [];
        internal List<TaskCompletionSource> Deletes { get; } = [];
        internal TaskCompletionSource<ContainerVolume> Creation { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken LastToken { get; private set; }
        internal async Task WaitForQueryCountAsync(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (Queries.Count < count) await Task.Delay(10, timeout.Token);
        }
        public Task<IReadOnlyList<ContainerVolume>> GetVolumesAsync(CancellationToken cancellationToken = default)
        {
            LastToken = cancellationToken;
            var completion = new TaskCompletionSource<IReadOnlyList<ContainerVolume>>(TaskCreationOptions.RunContinuationsAsynchronously);
            Queries.Add(completion);
            return completion.Task;
        }
        public Task<ContainerVolume> CreateAsync(string name, CancellationToken cancellationToken = default) =>
            Creation.Task;
        public Task DeleteAsync(string name, CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Deletes.Add(completion);
            return completion.Task;
        }
    }
}

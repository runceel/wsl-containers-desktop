using WslContainersDesktop.Application.Exceptions;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class NetworksRuntimeTests
{
    private static ContainerNetworkResource Network(string name, bool system = false, params string[] references) =>
        new(name, "bridge", DateTimeOffset.UnixEpoch, references, system);

    [TestMethod]
    public async Task Refresh_ReverseCompletion_DiscardsOlderResultAndFailure()
    {
        var service = new ControlledService();
        var runtime = new NetworksRuntime(service);
        Task first = runtime.RefreshAsync();
        Task second = runtime.RefreshAsync();
        Assert.HasCount(2, service.Queries);
        service.Queries[1].SetResult([Network("latest")]);
        await second;
        service.Queries[0].SetException(new InvalidOperationException("obsolete"));
        await first;
        Assert.AreEqual("latest", runtime.Store.GetSnapshot().Networks.Single().Name);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Create_TrimSingleFlightAndEmptyReload_UsesCreatedResultAndPreservesLaterInput()
    {
        var service = new FakeNetworkManagementService { CreateGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new NetworksRuntime(service);
        runtime.Store.Dispatch(new NetworksAction.InputChanged("  custom  "));
        Task creation = runtime.CreateAsync();
        await runtime.CreateAsync();
        Assert.HasCount(1, service.CreateCalls);
        Assert.AreEqual("custom", service.CreateCalls[0]);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsCreating);
        runtime.Store.Dispatch(new NetworksAction.InputChanged("next"));
        service.CreateGate.SetResult(true);
        await creation;
        Assert.AreEqual("custom", runtime.Store.GetSnapshot().Networks.Single().Name);
        Assert.AreEqual("next", runtime.Store.GetSnapshot().NewNetworkName);
        Assert.AreEqual("Network created.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsCreating);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Create_ValidationWriteAndReloadFailures_KeepExplicitErrorAndCorrectInput()
    {
        var service = new FakeNetworkManagementService();
        var runtime = new NetworksRuntime(service);
        await runtime.CreateAsync();
        Assert.AreEqual("Network name is required.", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.CreateCalls);
        runtime.Store.Dispatch(new NetworksAction.InputChanged("custom"));
        service.CreateException = new InvalidOperationException("write failed");
        await runtime.CreateAsync();
        Assert.AreEqual("write failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual("custom", runtime.Store.GetSnapshot().NewNetworkName);
        service.CreateException = null;
        service.GetNetworksException = new InvalidOperationException("reload failed");
        await runtime.CreateAsync();
        Assert.AreEqual("reload failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual("", runtime.Store.GetSnapshot().NewNetworkName);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsCreating);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_SystemAndInUseNetworks_StayProtectedAcrossClientAndServiceChecks()
    {
        var service = new FakeNetworkManagementService { DefaultNetworks = [Network("default", true), Network("custom", false, "web")] };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        await runtime.DeleteAsync("default");
        Assert.AreEqual("Network 'default' is a system network and cannot be deleted.", runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.DeleteAsync("custom");
        Assert.AreEqual("Network 'custom' is in use by: web", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.DeleteCalls);
        service.DefaultNetworks = [Network("custom")];
        await runtime.RefreshAsync();
        service.DeleteException = new NetworkInUseException("custom", ["worker"]);
        await runtime.DeleteAsync("custom");
        Assert.AreEqual("Network 'custom' is in use by: worker", runtime.Store.GetSnapshot().ErrorMessage);
        service.DeleteException = new SystemNetworkDeletionException("custom");
        await runtime.DeleteAsync("custom");
        Assert.AreEqual(service.DeleteException.Message, runtime.Store.GetSnapshot().ErrorMessage);
        Assert.HasCount(1, runtime.Store.GetSnapshot().Networks);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_QueriesBeforeAndDuringMutation_DoNotResurrectOrLoseBusyIdentity()
    {
        var service = new ControlledService();
        var runtime = new NetworksRuntime(service);
        Task initial = runtime.RefreshAsync();
        Assert.HasCount(1, service.Queries);
        service.Queries[0].SetResult([Network("custom")]);
        await initial;
        Task before = runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync("custom");
        Task during = runtime.RefreshAsync();
        await runtime.DeleteAsync("custom");
        Assert.HasCount(1, service.Deletes);
        service.Queries[2].SetResult([Network("custom", false, "new-reference")]);
        await during;
        Assert.IsTrue(runtime.Store.GetSnapshot().BusyNames.Contains("custom"));
        service.Deletes[0].SetResult();
        await service.WaitForQueryCountAsync(4);
        service.Queries[3].SetResult([]);
        await deletion;
        service.Queries[1].SetResult([Network("custom")]);
        await before;
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Create_OverlappingDelete_ConvergesAfterLastMutationWithoutResurrection(bool emptyFinalList)
    {
        var service = new FakeNetworkManagementService
        {
            DefaultNetworks = [Network("old")],
            DeleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        Task deletion = runtime.DeleteAsync("old");
        runtime.Store.Dispatch(new NetworksAction.InputChanged("new"));
        service.DefaultNetworks = [Network("old"), Network("new")];
        await runtime.CreateAsync();
        service.DefaultNetworks = emptyFinalList ? [] : [Network("new")];
        service.DeleteGate.SetResult(true);
        await deletion;
        Assert.HasCount(1, runtime.Store.GetSnapshot().Networks);
        Assert.AreEqual("new", runtime.Store.GetSnapshot().Networks.Single().Name);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Shutdown_UncooperativeQuery_JoinsWithoutPublishingLateRows()
    {
        var service = new ControlledService();
        var runtime = new NetworksRuntime(service);
        Task query = runtime.RunFromUiAsync(runtime.RefreshAsync);
        Assert.HasCount(1, service.Queries);
        NetworksState before = runtime.Store.GetSnapshot();
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(service.LastToken.IsCancellationRequested);
        Assert.IsFalse(shutdown.IsCompleted);
        service.Queries[0].SetResult([Network("late")]);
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
        var runtime = new NetworksRuntime(service);
        runtime.Store.Dispatch(new NetworksAction.Loaded([NetworkRowState.FromNetwork(Network("custom"))]));
        runtime.Store.Dispatch(new NetworksAction.InputChanged("next"));
        Task work = runtime.RunFromUiAsync(() => operation switch
        {
            "create" => runtime.CreateAsync(),
            "delete" => runtime.DeleteAsync("custom"),
            _ => runtime.RefreshAsync(),
        });
        var failure = new InvalidOperationException("late service failure");
        Task shutdown = runtime.ShutdownAsync();
        switch (operation)
        {
            case "create": service.Creation.SetException(failure); break;
            case "delete":
                Assert.HasCount(1, service.Deletes);
                service.Deletes[0].SetException(failure);
                break;
            default:
                Assert.HasCount(1, service.Queries);
                service.Queries[0].SetException(failure);
                break;
        }
        await work;
        Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
    }

    private sealed class ControlledService : INetworkManagementService
    {
        internal List<TaskCompletionSource<IReadOnlyList<ContainerNetworkResource>>> Queries { get; } = [];
        internal List<TaskCompletionSource> Deletes { get; } = [];
        internal TaskCompletionSource<ContainerNetworkResource> Creation { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken LastToken { get; private set; }
        internal async Task WaitForQueryCountAsync(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (Queries.Count < count) await Task.Delay(10, timeout.Token);
        }
        public Task<IReadOnlyList<ContainerNetworkResource>> GetNetworksAsync(CancellationToken cancellationToken = default)
        {
            LastToken = cancellationToken;
            var completion = new TaskCompletionSource<IReadOnlyList<ContainerNetworkResource>>(TaskCreationOptions.RunContinuationsAsynchronously);
            Queries.Add(completion);
            return completion.Task;
        }
        public Task<ContainerNetworkResource> CreateAsync(string name, CancellationToken cancellationToken = default) => Creation.Task;
        public Task DeleteAsync(string name, CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Deletes.Add(completion);
            return completion.Task;
        }
    }
}

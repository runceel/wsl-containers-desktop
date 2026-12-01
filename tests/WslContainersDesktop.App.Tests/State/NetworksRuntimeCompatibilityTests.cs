using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class NetworksRuntimeCompatibilityTests
{
    private static ContainerNetworkResource Network(string name, bool system = false, params string[] references) =>
        new(name, "bridge", DateTimeOffset.UnixEpoch, references, system);

    [TestMethod]
    [DataRow("empty", true, false)]
    [DataRow("system", false, true)]
    [DataRow("mixed", false, false)]
    public async Task Refresh_ServiceRows_PreserveEmptyAndSystemOnlyMessage(string kind, bool empty, bool systemOnly)
    {
        var service = new FakeNetworkManagementService
        {
            DefaultNetworks = kind switch
            {
                "system" => [Network("default", true)],
                "mixed" => [Network("default", true), Network("custom")],
                _ => [],
            },
        };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        Assert.AreEqual(empty, runtime.Store.GetSnapshot().IsEmpty);
        Assert.AreEqual(systemOnly, runtime.Store.GetSnapshot().IsNoUserNetworksInfoVisible);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Refresh_EquivalentAddRemoveAndUsageChanges_ReconcileUnchangedRowIdentity()
    {
        var service = new FakeNetworkManagementService { DefaultNetworks = [Network("a"), Network("b", false, "web")] };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        var before = runtime.Store.GetSnapshot().Networks;
        service.DefaultNetworks = [Network("a"), Network("b", false, "web")];
        await runtime.RefreshAsync();
        Assert.IsTrue(before == runtime.Store.GetSnapshot().Networks);
        service.DefaultNetworks = [Network("a"), Network("b", false, "web", "api"), Network("c")];
        await runtime.RefreshAsync();
        Assert.HasCount(3, runtime.Store.GetSnapshot().Networks);
        Assert.AreSame(before[0], runtime.Store.GetSnapshot().Networks[0]);
        Assert.AreNotSame(before[1], runtime.Store.GetSnapshot().Networks[1]);
        Assert.AreEqual("web, api", runtime.Store.GetSnapshot().Networks[1].UsageText);
        service.DefaultNetworks = [Network("a")];
        await runtime.RefreshAsync();
        Assert.HasCount(1, runtime.Store.GetSnapshot().Networks);
        Assert.AreSame(before[0], runtime.Store.GetSnapshot().Networks[0]);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Refresh_FailureThenRecovery_PreservesExistingRowsAndClearsErrorOnRecovery()
    {
        var service = new FakeNetworkManagementService { DefaultNetworks = [Network("custom")] };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        NetworkRowState row = runtime.Store.GetSnapshot().Networks.Single();
        service.GetNetworksException = new InvalidOperationException("refresh failed");
        await runtime.RefreshAsync();
        Assert.AreEqual("refresh failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreSame(row, runtime.Store.GetSnapshot().Networks.Single());
        service.GetNetworksException = null;
        await runtime.RefreshAsync();
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_FailureThenSuccess_RetainsRowUntilSuccessAndReleasesBusyIdentity()
    {
        var service = new FakeNetworkManagementService
        {
            DefaultNetworks = [Network("custom")],
            DeleteException = new InvalidOperationException("delete failed"),
        };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        NetworkRowState row = runtime.Store.GetSnapshot().Networks.Single();
        await runtime.DeleteAsync("custom");
        Assert.AreEqual("delete failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreSame(row, runtime.Store.GetSnapshot().Networks.Single());
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        service.DeleteException = null;
        await runtime.DeleteAsync("custom");
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        await runtime.ShutdownAsync();
    }
}

using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class VolumesRuntimeCompatibilityTests
{
    [TestMethod]
    public async Task Refresh_FailureAfterSuccess_PreservesRowsAndShowsServiceError()
    {
        var service = new FakeVolumeManagementService { DefaultVolumes = [Volume("data")] };
        var runtime = new VolumesRuntime(service);
        await runtime.RefreshAsync();
        VolumeRowState original = runtime.Store.GetSnapshot().Volumes[0];
        service.GetVolumesException = new InvalidOperationException("list failed");
        await runtime.RefreshAsync();
        Assert.AreSame(original, runtime.Store.GetSnapshot().Volumes[0]);
        Assert.AreEqual("list failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsLoading);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Refresh_EmptyAddRemoveAndEquivalentRows_PreservesUnchangedIdentities()
    {
        var service = new FakeVolumeManagementService();
        var runtime = new VolumesRuntime(service);
        await runtime.RefreshAsync();
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        service.DefaultVolumes = [Volume("a")];
        await runtime.RefreshAsync();
        VolumeRowState a = runtime.Store.GetSnapshot().Volumes[0];
        service.DefaultVolumes = [Volume("a"), Volume("b")];
        await runtime.RefreshAsync();
        Assert.AreSame(a, runtime.Store.GetSnapshot().Volumes[0]);
        Assert.HasCount(2, runtime.Store.GetSnapshot().Volumes);
        service.DefaultVolumes = [Volume("a")];
        await runtime.RefreshAsync();
        Assert.AreSame(a, runtime.Store.GetSnapshot().Volumes.Single());
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_ServiceFailure_RetainsExistingProjectionAndReleasesBusy()
    {
        var service = new FakeVolumeManagementService
        {
            DefaultVolumes = [Volume("data")],
            DeleteException = new InvalidOperationException("delete failed"),
        };
        var runtime = new VolumesRuntime(service);
        await runtime.RefreshAsync();
        VolumeRowState row = runtime.Store.GetSnapshot().Volumes.Single();
        await runtime.DeleteAsync("data");
        Assert.AreSame(row, runtime.Store.GetSnapshot().Volumes.Single());
        Assert.AreEqual("delete failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyNames);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public void Projection_BackendReferenceListChanges_DoesNotMutateSharedSnapshot()
    {
        var names = new List<string> { "web", "db" };
        VolumeRowState row = VolumeRowState.FromVolume(new("data", "guest", DateTimeOffset.UnixEpoch, names));
        names.Clear();
        Assert.AreEqual("data", row.Name);
        Assert.AreEqual("guest", row.Driver);
        Assert.AreEqual(DateTimeOffset.UnixEpoch, row.CreatedAt);
        Assert.AreEqual("web, db", row.UsageText);
        Assert.IsTrue(row.IsInUse);
        Assert.AreEqual("Unused", VolumeRowState.FromVolume(Volume("empty")).UsageText);
    }

    private static ContainerVolume Volume(string name) => new(name, "guest", DateTimeOffset.UnixEpoch, []);
}

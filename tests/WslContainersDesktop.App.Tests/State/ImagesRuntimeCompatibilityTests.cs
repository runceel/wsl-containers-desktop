using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ImagesRuntimeCompatibilityTests
{
    private static ContainerImage Image(string id, string tag = "latest") =>
        new(id, "ubuntu", tag, 120, DateTimeOffset.UnixEpoch);

    [TestMethod]
    public async Task Refresh_EquivalentAddRemoveAndRetag_ReconcilesLogicalRowsWithoutReplacingUnchangedRecords()
    {
        var service = new FakeImageManagementService { DefaultImages = [Image("a"), Image("b")] };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.RefreshAsync();
        var before = runtime.Store.GetSnapshot().Images;
        service.DefaultImages = [Image("a"), Image("b")];
        await runtime.RefreshAsync();
        Assert.IsTrue(before == runtime.Store.GetSnapshot().Images);
        service.DefaultImages = [Image("b", "stable"), Image("a"), Image("c")];
        await runtime.RefreshAsync();
        Assert.HasCount(3, runtime.Store.GetSnapshot().Images);
        Assert.AreSame(before[0], runtime.Store.GetSnapshot().Images[1]);
        Assert.AreNotSame(before[1], runtime.Store.GetSnapshot().Images[0]);
        Assert.AreEqual("ubuntu:stable", runtime.Store.GetSnapshot().Images[0].DisplayName);
        service.DefaultImages = [Image("a")];
        await runtime.RefreshAsync();
        Assert.AreSame(before[0], runtime.Store.GetSnapshot().Images.Single());
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Refresh_FailureThenRecovery_PreservesExistingRowsAndClearsErrorOnRecovery()
    {
        var service = new FakeImageManagementService { DefaultImages = [Image("a")] };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        await runtime.RefreshAsync();
        ContainerImage row = runtime.Store.GetSnapshot().Images.Single();
        service.GetImagesException = new InvalidOperationException("refresh failed");
        await runtime.RefreshAsync();
        Assert.AreEqual("refresh failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreSame(row, runtime.Store.GetSnapshot().Images.Single());
        service.GetImagesException = null;
        await runtime.RefreshAsync();
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsLoading);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Delete_FailureAfterSuccessfulPull_RetainsRowClearsStaleStatusAndReleasesBusyIdentity()
    {
        var service = new FakeImageManagementService
        {
            PullResultImages = [Image("a")],
            DeleteException = new InvalidOperationException("delete failed"),
        };
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged("ubuntu:latest"));
        await runtime.PullAsync();
        ContainerImage row = runtime.Store.GetSnapshot().Images.Single();
        Assert.AreEqual("Pull completed.", runtime.Store.GetSnapshot().StatusMessage);
        await runtime.DeleteAsync(ImageIdentity.Key(row));
        Assert.AreEqual("delete failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        Assert.AreSame(row, runtime.Store.GetSnapshot().Images.Single());
        Assert.IsEmpty(runtime.Store.GetSnapshot().BusyIds);
        service.DeleteException = null;
        await runtime.DeleteAsync(ImageIdentity.Key(row));
        Assert.IsTrue(runtime.Store.GetSnapshot().IsEmpty);
        Assert.IsNull(runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task ConfirmedOperation_RowRemovedBeforeDispatch_ShowsExplicitErrorWithoutCallingServices()
    {
        var service = new FakeImageManagementService();
        var containers = new FakeContainerManagementService();
        var runtime = new ImagesRuntime(service, containers);
        string missing = ImageIdentity.Key(Image("removed"));
        await runtime.DeleteAsync(missing);
        Assert.AreEqual("The selected image is no longer available.", runtime.Store.GetSnapshot().ErrorMessage);
        await runtime.RunAsync(missing);
        Assert.AreEqual("The selected image is no longer available.", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsEmpty(service.DeleteCalls);
        Assert.IsEmpty(containers.RunRequests);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("\r\n")]
    public async Task Pull_EmptyOrWhitespaceInput_RejectsWithoutServiceCall(string input)
    {
        var service = new FakeImageManagementService();
        var runtime = new ImagesRuntime(service, new FakeContainerManagementService());
        runtime.Store.Dispatch(new ImagesAction.PullInputChanged(input));
        await runtime.PullAsync();
        Assert.IsEmpty(service.PullCalls);
        Assert.AreEqual("Image reference is required.", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual(input, runtime.Store.GetSnapshot().PullReference);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsPulling);
        await runtime.ShutdownAsync();
    }
}

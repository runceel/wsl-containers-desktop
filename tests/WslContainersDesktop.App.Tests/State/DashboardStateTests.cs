using WslContainersDesktop.Application.Ports;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class DashboardStateTests
{
    [TestMethod]
    [DataRow("containers")]
    [DataRow("images")]
    [DataRow("volumes")]
    [DataRow("networks")]
    [DataRow("stats")]
    public void FromSnapshot_PartialFailure_KeepsHealthySectionsAndSuppressesOnlyFailedValues(string section)
    {
        DashboardSnapshot source = Snapshot();
        var failure = new InvalidOperationException($"{section} failed");
        switch (section)
        {
            case "containers": source.Containers.Exception = failure; break;
            case "images": source.Images.Exception = failure; break;
            case "volumes": source.Volumes.Exception = failure; break;
            case "networks": source.Networks.Exception = failure; break;
            case "stats": source.Stats.Exception = failure; break;
        }

        DashboardState state = DashboardState.FromSnapshot(source);

        Assert.AreEqual(section == "containers" ? null : (int?)2, state.RunningContainerCount);
        Assert.AreEqual(section == "containers" ? null : (int?)1, state.StoppedContainerCount);
        Assert.AreEqual(section == "images" ? null : (int?)1, state.ImageCount);
        Assert.AreEqual(section == "volumes" ? null : (int?)1, state.VolumeCount);
        Assert.AreEqual(section == "networks" ? null : (int?)2, state.NetworkCount);
        Assert.AreEqual(section == "containers" ? failure.Message : null, state.ContainerCountErrorMessage);
        Assert.AreEqual(section == "images" ? failure.Message : null, state.ImageCountErrorMessage);
        Assert.AreEqual(section == "volumes" ? failure.Message : null, state.VolumeCountErrorMessage);
        Assert.AreEqual(section == "networks" ? failure.Message : null, state.NetworkCountErrorMessage);
        Assert.AreEqual(section == "stats" ? failure.Message : null, state.StatsErrorMessage);
        Assert.HasCount(section == "stats" ? 0 : 1, state.ContainerStats);
        Assert.IsFalse(state.IsStatsEmpty);
    }

    [TestMethod]
    public void FromSnapshot_MutableServiceResultChanges_DoesNotChangeAcceptedCountsRowsOrError()
    {
        DashboardSnapshot source = Snapshot();
        var rows = new List<ContainerResourceUsage>(source.Stats.Value);
        source.Stats.Value = rows;
        var failure = new InvalidOperationException("images failed");
        source.Images.Exception = failure;
        DashboardState state = DashboardState.FromSnapshot(source);

        rows[0] = rows[0] with { Name = "changed", CpuPercentage = 99 };
        rows.Add(new("c4", "late", 4, 4, 8));
        source.Containers.Value = [];
        source.Images.Exception = null;
        source.Stats = new();

        Assert.AreEqual(2, state.RunningContainerCount);
        Assert.AreEqual("images failed", state.ImageCountErrorMessage);
        Assert.IsNull(state.ImageCount);
        Assert.HasCount(1, state.ContainerStats);
        Assert.AreEqual("web", state.ContainerStats[0].Name);
        Assert.AreEqual(12.5, state.ContainerStats[0].CpuPercentage);
    }

    [TestMethod]
    public void Reduce_RefreshAfterError_ClearsOldValuesWithoutFlashingEmptyUntilCompletion()
    {
        DashboardSnapshot source = Snapshot();
        source.Images.Exception = new InvalidOperationException("old image error");
        var store = new StateStore<DashboardState, DashboardAction>(
            DashboardState.FromSnapshot(source), DashboardReducer.Reduce);

        store.Dispatch(new DashboardAction.LoadStarted());
        DashboardState loading = store.GetSnapshot();
        Assert.IsTrue(loading.IsRefreshing);
        Assert.IsTrue(loading.IsStatsLoading);
        Assert.IsFalse(loading.IsStatsEmpty);
        Assert.IsNull(loading.RunningContainerCount);
        Assert.IsNull(loading.StoppedContainerCount);
        Assert.IsNull(loading.ImageCount);
        Assert.IsNull(loading.VolumeCount);
        Assert.IsNull(loading.NetworkCount);
        Assert.IsNull(loading.ImageCountErrorMessage);
        Assert.IsNull(loading.StatsErrorMessage);
        Assert.IsEmpty(loading.ContainerStats);
        store.Dispatch(new DashboardAction.Loaded(DashboardState.FromSnapshot(new())));
        Assert.IsTrue(store.GetSnapshot().IsRefreshing);
        Assert.IsFalse(store.GetSnapshot().IsStatsEmpty);
        store.Dispatch(new DashboardAction.LoadFinished());
        Assert.IsFalse(store.GetSnapshot().IsRefreshing);
        Assert.IsTrue(store.GetSnapshot().IsStatsEmpty);
        Assert.AreEqual(0, store.GetSnapshot().RunningContainerCount);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FromSnapshot_NullValuesOrSections_RetainsExistingSuccessfulEmptySemantics(bool missingSections)
    {
        DashboardSnapshot source = new();
        if (missingSections)
        {
            source.Containers = null!;
            source.Images = null!;
            source.Volumes = null!;
            source.Networks = null!;
            source.Stats = null!;
        }

        DashboardState state = DashboardState.FromSnapshot(source);

        Assert.AreEqual(0, state.RunningContainerCount);
        Assert.AreEqual(0, state.StoppedContainerCount);
        Assert.AreEqual(0, state.ImageCount);
        Assert.AreEqual(0, state.VolumeCount);
        Assert.AreEqual(0, state.NetworkCount);
        Assert.IsTrue(state.IsStatsEmpty);
        Assert.AreEqual(state, DashboardState.FromSnapshot(null));
    }

    internal static DashboardSnapshot Snapshot() => new()
    {
        Containers = new()
        {
            Value = new Container[]
            {
                new("c1", "web", "img", ContainerState.Running, DateTimeOffset.UnixEpoch),
                new("c2", "api", "img", ContainerState.Running, DateTimeOffset.UnixEpoch),
                new("c3", "db", "img", ContainerState.Stopped, DateTimeOffset.UnixEpoch),
            },
        },
        Images = new() { Value = new ContainerImage[] { new("i1", "repo", "tag", 1, DateTimeOffset.UnixEpoch) } },
        Volumes = new() { Value = new ContainerVolume[] { new("v1", "local", DateTimeOffset.UnixEpoch, Array.Empty<string>()) } },
        Networks = new()
        {
            Value = new ContainerNetworkResource[]
            {
                new("system", "bridge", DateTimeOffset.UnixEpoch, Array.Empty<string>(), true),
                new("n1", "bridge", DateTimeOffset.UnixEpoch, Array.Empty<string>(), false),
            },
        },
        Stats = new() { Value = new ContainerResourceUsage[] { new("c1", "web", 12.5, 1024, 4096) } },
    };
}

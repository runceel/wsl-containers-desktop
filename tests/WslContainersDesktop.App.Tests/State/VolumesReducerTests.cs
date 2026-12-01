using System.Collections.Immutable;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class VolumesReducerTests
{
    [TestMethod]
    public void Reduce_LoadedEquivalentRows_ReusesUnchangedProjectionsAcrossRemovalAndUsageEdit()
    {
        var a = new VolumeRowState("a", "guest", DateTimeOffset.UnixEpoch, ["web"]);
        var b = new VolumeRowState("b", "guest", DateTimeOffset.UnixEpoch, []);
        var c = new VolumeRowState("c", "guest", DateTimeOffset.UnixEpoch, []);
        var state = new VolumesState { Volumes = [a, b, c] };
        state = VolumesReducer.Reduce(state, new VolumesAction.Loaded(
            [new("a", "guest", DateTimeOffset.UnixEpoch, ["web"]), new("b", "guest", DateTimeOffset.UnixEpoch, ["db"])]));
        Assert.AreSame(a, state.Volumes[0]);
        Assert.AreNotSame(b, state.Volumes[1]);
        Assert.AreEqual("db", state.Volumes[1].UsageText);
        Assert.HasCount(2, state.Volumes);
    }

    [TestMethod]
    public void Reduce_LoadedDuringDelete_RetainsIdentityBusyAcrossUpdatedRowProjection()
    {
        var state = new VolumesState();
        state = VolumesReducer.Reduce(state, new VolumesAction.DeleteStarted("data"));
        var row = new VolumeRowState("data", "new-driver", DateTimeOffset.UnixEpoch, ["web"]);

        state = VolumesReducer.Reduce(state, new VolumesAction.Loaded([row]));

        Assert.HasCount(1, state.Volumes);
        Assert.AreEqual(row, state.Volumes.Single());
        Assert.IsTrue(state.BusyNames.Contains("data"));
        Assert.AreEqual("web", row.UsageText);
        Assert.IsTrue(row.IsInUse);
    }

    [TestMethod]
    public void Reduce_CreateAndFailure_PreservesNewInputAndClearsFalseSuccess()
    {
        var state = new VolumesState { NewVolumeName = "submitted" };
        state = VolumesReducer.Reduce(state, new VolumesAction.CreateStarted());
        Assert.IsFalse(state.CanCreate);
        Assert.AreEqual("Creating volume...", state.StatusMessage);
        state = VolumesReducer.Reduce(state, new VolumesAction.InputChanged("next"));
        state = VolumesReducer.Reduce(state, new VolumesAction.Created("submitted"));
        Assert.AreEqual("next", state.NewVolumeName);
        state = VolumesReducer.Reduce(state, new VolumesAction.Failed("refresh failed"));
        state = VolumesReducer.Reduce(state, new VolumesAction.CreateFinished());
        Assert.IsNull(state.StatusMessage);
        Assert.AreEqual("refresh failed", state.ErrorMessage);
        Assert.IsTrue(state.CanCreate);
    }

    [TestMethod]
    public void Reduce_Deleted_RemovesOnlyTargetAndItsBusyIdentity()
    {
        var state = new VolumesState
        {
            Volumes = [new("a", "guest", DateTimeOffset.UnixEpoch, []), new("b", "guest", DateTimeOffset.UnixEpoch, [])],
            BusyNames = ImmutableHashSet.Create("a", "b"),
        };

        state = VolumesReducer.Reduce(state, new VolumesAction.Deleted("a"));

        Assert.HasCount(1, state.Volumes);
        Assert.AreEqual("b", state.Volumes.Single().Name);
        Assert.IsFalse(state.BusyNames.Contains("a"));
        Assert.IsTrue(state.BusyNames.Contains("b"));
    }
}

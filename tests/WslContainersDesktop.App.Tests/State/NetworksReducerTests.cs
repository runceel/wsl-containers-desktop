using System.Collections.Immutable;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class NetworksReducerTests
{
    [TestMethod]
    public void Reduce_LoadedEquivalentRows_ReusesUnchangedProjectionsAndReflectsSystemOnlyState()
    {
        var system = new NetworkRowState("default", "bridge", DateTimeOffset.UnixEpoch, ["web"], true);
        var user = new NetworkRowState("custom", "bridge", DateTimeOffset.UnixEpoch, [], false);
        var state = new NetworksState { Networks = [system, user] };

        state = NetworksReducer.Reduce(state, new NetworksAction.Loaded(
            [new("default", "bridge", DateTimeOffset.UnixEpoch, ["web"], true)]));

        Assert.HasCount(1, state.Networks);
        Assert.AreSame(system, state.Networks[0]);
        Assert.IsTrue(state.IsNoUserNetworksInfoVisible);
        state = NetworksReducer.Reduce(state, new NetworksAction.Loaded([]));
        Assert.IsTrue(state.IsEmpty);
        Assert.IsFalse(state.IsNoUserNetworksInfoVisible);
    }

    [TestMethod]
    public void Reduce_RefreshDuringDelete_UpdatesProjectionWithoutLosingBusyIdentity()
    {
        var state = new NetworksState();
        state = NetworksReducer.Reduce(state, new NetworksAction.DeleteStarted("custom"));
        state = NetworksReducer.Reduce(state, new NetworksAction.Loaded(
            [new("custom", "new-driver", DateTimeOffset.UnixEpoch, ["db"], false)]));

        Assert.IsTrue(state.BusyNames.Contains("custom"));
        Assert.AreEqual("db", state.Networks.Single().UsageText);
        Assert.IsTrue(state.Networks.Single().IsInUse);
        Assert.IsFalse(state.IsNoUserNetworksInfoVisible);
        state = NetworksReducer.Reduce(state, new NetworksAction.Deleted("custom"));
        Assert.IsTrue(state.IsEmpty);
        Assert.IsEmpty(state.BusyNames);
    }

    [TestMethod]
    public void Reduce_CreateAndFailure_PreservesLaterInputAndClearsFalseSuccess()
    {
        var state = new NetworksState { NewNetworkName = "submitted" };
        state = NetworksReducer.Reduce(state, new NetworksAction.CreateStarted());
        Assert.IsFalse(state.CanCreate);
        Assert.AreEqual("Creating network...", state.StatusMessage);
        state = NetworksReducer.Reduce(state, new NetworksAction.InputChanged("next"));
        state = NetworksReducer.Reduce(state, new NetworksAction.Created("submitted"));
        Assert.AreEqual("next", state.NewNetworkName);
        Assert.AreEqual("Network created.", state.StatusMessage);
        state = NetworksReducer.Reduce(state, new NetworksAction.Failed("reload failed"));
        state = NetworksReducer.Reduce(state, new NetworksAction.CreateFinished());
        Assert.IsNull(state.StatusMessage);
        Assert.AreEqual("reload failed", state.ErrorMessage);
        Assert.IsTrue(state.CanCreate);
    }

    [TestMethod]
    public void FromNetwork_MutableServiceReferences_AreCopiedIntoImmutableProjection()
    {
        var containers = new List<string> { "web" };
        var row = NetworkRowState.FromNetwork(new ContainerNetworkResource(
            "custom", "bridge", DateTimeOffset.UnixEpoch, containers, false));
        containers.Add("db");

        Assert.AreEqual("custom", row.Name);
        Assert.AreEqual("bridge", row.Driver);
        Assert.AreEqual(DateTimeOffset.UnixEpoch, row.CreatedAt);
        Assert.AreEqual("web", row.UsageText);
        Assert.HasCount(1, row.ConnectedContainerNames);
        Assert.AreEqual("User-created", row.TypeText);
    }
}

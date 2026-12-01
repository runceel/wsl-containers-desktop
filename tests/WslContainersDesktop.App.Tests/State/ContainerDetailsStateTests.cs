using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerDetailsStateTests
{
    internal static ContainerDetail Detail(string id = "a") =>
        new(id, "alpha", "demo:v1", ContainerState.Stopped, DateTimeOffset.UnixEpoch, null, null,
            [], [], [], [], new(null, null, null, null));

    [TestMethod]
    public void Opening_PreviousSelection_ClearsOldDataAndErrorWithoutHidingPanel()
    {
        var state = new ContainerDetailsState { Detail = Detail(), Lines = ["old"], ErrorMessage = "old error" };
        state = ContainerDetailsReducer.Reduce(state, new ContainerDetailsAction.Opening("b"));
        Assert.IsTrue(state.IsVisible);
        Assert.AreEqual("b", state.SelectedId);
        Assert.IsNull(state.Detail);
        Assert.IsEmpty(state.Lines);
        Assert.IsNull(state.ErrorMessage);
    }

    [TestMethod]
    public void Loaded_EmptySections_PreservesExistingFormattedOrderAndCloseKeepsAcceptedData()
    {
        var state = ContainerDetailsReducer.Reduce(new(), new ContainerDetailsAction.Opening("a"));
        state = ContainerDetailsReducer.Reduce(state, new ContainerDetailsAction.Loaded(Detail()));
        CollectionAssert.AreEqual(new[]
        {
            "ID: a", "Name: alpha", "Image: demo:v1", "State: Stopped", "Created: 1970-01-01 00:00:00Z",
            "Command: (none)", "Entrypoint: (none)", "Exit code: (none)", "Started: (none)", "Finished: (none)",
            "Ports:", "  (none)", "Environment:", "  (none)", "Mounts:", "  (none)", "Networks:", "  (none)",
        }, state.Lines.ToArray());
        var accepted = state;
        state = ContainerDetailsReducer.Reduce(state, new ContainerDetailsAction.Closed());
        Assert.IsFalse(state.IsVisible);
        Assert.AreSame(accepted.Detail, state.Detail);
        Assert.IsTrue(accepted.Lines == state.Lines);
    }

    [TestMethod]
    public void Loaded_MutableNestedLists_AreCopiedAndFormattedWithoutRetainingServiceAliases()
    {
        var ports = new List<ContainerPortMapping> { new(null, 8080, 80, "tcp"), new(null, null, 53, "udp") };
        var environment = new List<ContainerEnvironmentVariable> { new("FOO", "bar") };
        var mounts = new List<ContainerMount> { new("bind", "/host", "/data", true) };
        var networks = new List<ContainerNetwork> { new("bridge", null) };
        ContainerDetail detail = Detail() with
        {
            Ports = ports, Environment = environment, Mounts = mounts, Networks = networks,
            RunState = new(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddMinutes(1), 7, null),
        };
        var state = ContainerDetailsReducer.Reduce(new(), new ContainerDetailsAction.Loaded(detail));
        Assert.IsNotNull(state.Detail);
        ports.Clear(); environment.Clear(); mounts.Clear(); networks.Clear();
        Assert.HasCount(2, state.Detail.Ports);
        Assert.HasCount(1, state.Detail.Environment);
        Assert.HasCount(1, state.Detail.Mounts);
        Assert.HasCount(1, state.Detail.Networks);
        foreach (string line in new[] { "  0.0.0.0:8080 -> 80/tcp", "  (not published) -> 53/udp",
            "  FOO=bar", "  bind: /host -> /data (ro)", "  bridge: (no IP)", "Exit code: 7",
            "Started: 1970-01-01 00:00:00Z", "Finished: 1970-01-01 00:01:00Z" })
            Assert.Contains(line, state.Lines);
    }
}

using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ImagesReducerTests
{
    private static ContainerImage Image(string tag) => new("same-id", "ubuntu", tag, 120, DateTimeOffset.UnixEpoch);

    [TestMethod]
    public void Key_SharedImageIdWithDifferentTags_SeparatesLogicalRowsButIgnoresMetadata()
    {
        ContainerImage latest = Image("latest");
        Assert.AreNotEqual(ImageIdentity.Key(latest), ImageIdentity.Key(Image("stable")));
        Assert.AreEqual(ImageIdentity.Key(latest), ImageIdentity.Key(latest with { SizeBytes = 999, CreatedAt = DateTimeOffset.Now }));
    }

    [TestMethod]
    public void Reduce_LoadedRows_ReusesEquivalentRecordsAndUpdatesMetadataWithoutLosingBusyId()
    {
        ContainerImage latest = Image("latest");
        ContainerImage stable = Image("stable");
        var state = new ImagesState { Images = [latest, stable] };
        state = ImagesReducer.Reduce(state, new ImagesAction.DeleteStarted(latest.Id));
        state = ImagesReducer.Reduce(state, new ImagesAction.Loaded(
            [Image("latest"), Image("stable") with { SizeBytes = 999 }]));
        Assert.IsTrue(state.BusyIds.Contains("same-id"));
        Assert.AreSame(latest, state.Images[0]);
        Assert.AreNotSame(stable, state.Images[1]);
        Assert.AreEqual(999, state.Images[1].SizeBytes);
    }

    [TestMethod]
    public void Reduce_Pulled_ClearsOnlySubmittedReferenceAndKeepsLaterInput()
    {
        var state = new ImagesState { PullReference = "submitted" };
        state = ImagesReducer.Reduce(state, new ImagesAction.PullStarted());
        Assert.IsTrue(state.IsPulling);
        Assert.AreEqual("Pulling image...", state.StatusMessage);
        state = ImagesReducer.Reduce(state, new ImagesAction.PullInputChanged("next"));
        state = ImagesReducer.Reduce(state, new ImagesAction.Pulled("submitted"));
        state = ImagesReducer.Reduce(state, new ImagesAction.PullFinished());
        Assert.AreEqual("next", state.PullReference);
        Assert.AreEqual("Pull completed.", state.StatusMessage);
        Assert.IsFalse(state.IsPulling);
        state = ImagesReducer.Reduce(state, new ImagesAction.Pulled("next"));
        Assert.AreEqual("", state.PullReference);
    }

    [TestMethod]
    public void Reduce_Ran_ClearsOnlySubmittedRunInputsAndPreservesConcurrentEdits()
    {
        var submitted = new ImageRunInputs("web", true, "8080:80", "FOO=bar", "echo hi");
        var state = new ImagesState { RunInputs = submitted };
        state = ImagesReducer.Reduce(state, new ImagesAction.RunStarted());
        Assert.IsTrue(state.IsRunningImage);
        state = ImagesReducer.Reduce(state, new ImagesAction.RunInputsChanged(submitted with { ContainerName = "next" }));
        state = ImagesReducer.Reduce(state, new ImagesAction.Ran(submitted));
        Assert.AreEqual("next", state.RunInputs.ContainerName);
        Assert.AreEqual("Container started.", state.StatusMessage);
        state = ImagesReducer.Reduce(state, new ImagesAction.Ran(state.RunInputs));
        state = ImagesReducer.Reduce(state, new ImagesAction.RunFinished());
        Assert.AreEqual(new ImageRunInputs(), state.RunInputs);
        Assert.IsFalse(state.IsRunningImage);
    }

    [TestMethod]
    public void Reduce_Deleted_RemovesSelectedTagWhileResourceBusyEndsIndependently()
    {
        var state = new ImagesState { Images = [Image("latest"), Image("stable")] };
        state = ImagesReducer.Reduce(state, new ImagesAction.DeleteStarted("same-id"));
        state = ImagesReducer.Reduce(state, new ImagesAction.Deleted(ImageIdentity.Key(Image("stable"))));
        Assert.HasCount(1, state.Images);
        Assert.AreEqual("latest", state.Images[0].Tag);
        Assert.IsTrue(state.BusyIds.Contains("same-id"));
        state = ImagesReducer.Reduce(state, new ImagesAction.DeleteFinished("same-id"));
        Assert.IsEmpty(state.BusyIds);
    }

    [TestMethod]
    public void Reduce_Failed_ReportsFailureWithoutReclassifyingAnAlreadyCompletedPull()
    {
        var state = new ImagesState { StatusMessage = "Pull completed." };
        state = ImagesReducer.Reduce(state, new ImagesAction.Failed("list failed", ClearStatus: false));
        Assert.AreEqual("list failed", state.ErrorMessage);
        Assert.AreEqual("Pull completed.", state.StatusMessage);
        state = ImagesReducer.Reduce(state, new ImagesAction.Failed("pull failed"));
        Assert.IsNull(state.StatusMessage);
    }

    [TestMethod]
    [DataRow("ubuntu", "latest", "ubuntu:latest")]
    [DataRow("", "", "same-id")]
    [DataRow("ubuntu", "", "same-id")]
    [DataRow("<none>", "latest", "same-id")]
    [DataRow("ubuntu", "<none>", "same-id")]
    public void ToRequest_TaggedOrUntaggedImage_PreservesExistingFallbackAndNormalizesAllInputs(
        string repository, string tag, string expectedReference)
    {
        var inputs = new ImageRunInputs(" web ", true, " 8080:80\r\r 8443:443 \r\n",
            " FOO=bar\rBAR=baz\n \n", " echo hi ");
        var request = inputs.ToRequest(Image(tag) with { Repository = repository });
        Assert.AreEqual(expectedReference, request.ImageReference);
        Assert.AreEqual("web", request.ContainerName);
        Assert.IsTrue(request.RemoveWhenStopped);
        CollectionAssert.AreEqual(new[] { "8080:80", "8443:443" }, request.PortMappings.ToArray());
        CollectionAssert.AreEqual(new[] { "FOO=bar", "BAR=baz" }, request.EnvironmentVariables.ToArray());
        Assert.AreEqual("echo hi", request.Command);
    }
}

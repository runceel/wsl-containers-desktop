using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerShellStateTests
{
    [TestMethod]
    public void Opening_NewSelection_ClearsOldOutputAndStatusButKeepsUnsubmittedInput()
    {
        var state = new ContainerShellState
        {
            SelectedId = "old", Output = [new(5, "old output")], NextSequence = 6, CommandText = "new command",
            IsConnected = true, IsSending = true, IsError = true, StatusMessage = "old error",
        };
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.Opening("new"));
        Assert.AreEqual("new", state.SelectedId);
        Assert.IsTrue(state.IsVisible);
        Assert.IsFalse(state.IsConnected);
        Assert.IsFalse(state.IsSending);
        Assert.IsFalse(state.IsError);
        Assert.IsNull(state.StatusMessage);
        Assert.IsEmpty(state.Output);
        Assert.AreEqual("new command", state.CommandText);
        Assert.AreEqual(6L, state.NextSequence);
    }

    [TestMethod]
    [DataRow("echo first", "echo first", "")]
    [DataRow("echo first", "echo next", "echo next")]
    [DataRow("echo first\r\n", "echo first\r\n", "")]
    public void SendFinished_ConcurrentEdits_ClearsOnlySuccessfullySubmittedExactInput(string submitted, string current, string expected)
    {
        var state = new ContainerShellState { CommandText = submitted };
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.SendStarted());
        Assert.IsTrue(state.IsSending);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.InputChanged(current));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.SendFinished(submitted));
        Assert.AreEqual(expected, state.CommandText);
        Assert.IsFalse(state.IsSending);
    }

    [TestMethod]
    public void SendFinished_Failure_PreservesInputAndConcurrentReaderFailure()
    {
        var state = new ContainerShellState { CommandText = "  echo hi\r\n", IsConnected = true, IsSending = true };
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.StatusChanged(false, "reader failed", true));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.SendFinished());
        Assert.AreEqual("  echo hi\r\n", state.CommandText);
        Assert.IsFalse(state.IsSending);
        Assert.IsFalse(state.IsConnected);
        Assert.IsTrue(state.IsError);
        Assert.AreEqual("reader failed", state.StatusMessage);
    }

    [TestMethod]
    public void Appended_OutputEvictionAndHide_RetainNewestChunksAndStableSurvivingIdentity()
    {
        var state = new ContainerShellState { Capacity = 2, IsVisible = true, IsConnected = true };
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.Appended(["same", "same"]));
        Assert.HasCount(2, state.Output);
        ContainerOutputLine retained = state.Output[1];
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.Appended(["new"]));
        Assert.AreSame(retained, state.Output[0]);
        Assert.AreNotEqual(state.Output[0].Sequence, state.Output[1].Sequence);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.VisibilityChanged(false));
        Assert.IsFalse(state.IsVisible);
        Assert.IsTrue(state.IsConnected);
        CollectionAssert.AreEqual(new[] { "same", "new" }, state.Output.Select(chunk => chunk.Text).ToArray());
    }
}

using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerShellStateTests
{
    [TestMethod]
    public void RestoreDraft_AfterSendingRecalledCommand_PreservesUnsubmittedOriginalDraft()
    {
        var state = new ContainerShellState { SelectedId = "a", CommandText = "unfinished original" };
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("a", "echo recalled", 0));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RecallCommand("a", "echo recalled"));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.SendFinished("echo recalled"));
        Assert.AreEqual(string.Empty, state.CommandText);
        Assert.AreEqual("unfinished original", state.RecallDraft);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RestoreDraft("a"));
        Assert.AreEqual("unfinished original", state.CommandText);
        Assert.IsNull(state.RecallDraft);
    }

    [TestMethod]
    public void History_ContainerSwitchAndRecall_IsolatesCommandsAndRestoresOriginalDraft()
    {
        var state = new ContainerShellState { SelectedId = "a", CommandText = "unfinished" };
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("a", "echo a", 0));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("b", "echo b", 0));
        CollectionAssert.AreEqual(new[] { "echo a" }, state.CommandHistory.ToArray());
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RecallCommand("b", "echo b"));
        Assert.AreEqual("unfinished", state.CommandText);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RecallCommand("a", "echo a"));
        Assert.AreEqual("echo a", state.CommandText);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.InputChanged("edited recalled command"));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RecallCommand("a", "echo a"));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RestoreDraft("a"));
        Assert.AreEqual("unfinished", state.CommandText);
        Assert.IsNull(state.RecallDraft);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.Opening("b"));
        CollectionAssert.AreEqual(new[] { "echo b" }, state.CommandHistory.ToArray());
    }

    [TestMethod]
    public void History_CapacityAndConsecutiveDuplicates_EvictsOldestCommandsAndLeastRecentlyUsedContainer()
    {
        var state = new ContainerShellState { SelectedId = "a" };
        for (int i = 0; i < 55; i++)
            state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("a", $"echo {i}", 0));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("a", "echo 54", 0));
        Assert.HasCount(50, state.CommandHistory);
        Assert.AreEqual("echo 5", state.CommandHistory[0]);
        Assert.AreEqual("echo 54", state.CommandHistory[^1]);
        for (int i = 0; i < 19; i++)
            state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent($"id-{i}", "test", 0));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.Opening("a"));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("last", "test", 0));
        Assert.HasCount(20, state.Histories);
        Assert.IsFalse(state.Histories.Any(history => history.Id == "id-0"));
        Assert.HasCount(50, state.CommandHistory);
    }

    [TestMethod]
    public void ClearHistory_PendingSendsAndStaleMenu_DoNotResurrectClearedCommands()
    {
        var state = new ContainerShellState { SelectedId = "a", CommandText = "draft" };
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("a", "secret", 0));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("b", "other", 0));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RecallCommand("a", "secret"));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.ClearHistory("a"));
        Assert.IsEmpty(state.CommandHistory);
        Assert.IsNull(state.RecallDraft);
        Assert.AreEqual("secret", state.CommandText);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.CommandSent("a", "late", 0));
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.RecallCommand("a", "secret"));
        Assert.IsEmpty(state.CommandHistory);
        Assert.AreEqual("secret", state.CommandText);
        Assert.HasCount(1, state.Histories);
        state = ContainerShellReducer.Reduce(state, new ContainerShellAction.ClearAllHistory());
        Assert.IsEmpty(state.Histories);
    }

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

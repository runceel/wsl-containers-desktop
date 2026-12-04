using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerShellTerminalTests
{
    [TestMethod]
    public async Task RendererFailure_BlockedParser_ClosesExecAndDoesNotClaimReconnect()
    {
        var port = new FakeContainerExecSession();
        var service = new FakeContainerManagementService { ExecSession = port };
        var runtime = new ContainerShellRuntime(service, terminalMode: true);
        try
        {
            await runtime.OpenAsync("a");
            await runtime.ReportTerminalErrorAsync("Renderer failed; restart the app.");
            Assert.AreEqual(1, port.CloseCount, "A failed renderer must release the exec even while parse ACK is blocked.");
            await runtime.OpenAsync("a");
            Assert.IsFalse(runtime.Store.GetSnapshot().IsConnected);
            Assert.IsTrue(runtime.Store.GetSnapshot().IsError);
            Assert.AreEqual("Renderer failed; restart the app.", runtime.Store.GetSnapshot().StatusMessage);
            Assert.HasCount(1, service.OpenExecSessionCalls);
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task Output_UnacknowledgedFrame_AppliesBackpressureAndShutdownStillJoins()
    {
        var port = new FakeContainerExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = port }, terminalMode: true);
        await runtime.OpenAsync("a");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        TerminalOutputFrame reset = await runtime.TerminalOutput.ReadAsync(timeout.Token);
        await port.Output.Writer.WriteAsync("first");
        await port.Output.Writer.WriteAsync("second");
        Assert.IsFalse(runtime.TerminalOutput.TryRead(out _), "No output may bypass the reset parse ACK.");
        reset.Acknowledge();
        TerminalOutputFrame first = await runtime.TerminalOutput.ReadAsync(timeout.Token);
        Assert.AreEqual("first", first.Text);
        Assert.IsFalse(runtime.TerminalOutput.TryRead(out _), "No second frame may bypass the first parse ACK.");
        await runtime.ShutdownAsync().WaitAsync(timeout.Token);
        Assert.AreEqual(1, port.CloseCount);
    }

    [TestMethod]
    public async Task Input_AfterTargetSwitch_RejectsOldRendererWithoutSendingToNewContainer()
    {
        var first = new FakeContainerExecSession();
        var second = new FakeContainerExecSession();
        var service = new FakeContainerManagementService();
        service.OpenExecSessionResults.Enqueue(first);
        service.OpenExecSessionResults.Enqueue(second);
        var runtime = new ContainerShellRuntime(service, terminalMode: true);
        try
        {
            await runtime.OpenAsync("a");
            long oldSession = runtime.TerminalSessionId;
            await runtime.OpenAsync("b");
            await runtime.WriteTerminalInputAsync(oldSession, "must not send\r");
            Assert.IsEmpty(first.Sent);
            Assert.IsEmpty(second.Sent);
            await runtime.WriteTerminalInputAsync(runtime.TerminalSessionId, "\u0003");
            CollectionAssert.AreEqual(new[] { "\u0003" }, second.Sent);
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task Input_RawControls_ReachOnlyCapturedLiveSessionWithoutApplicationHistory()
    {
        var port = new FakeContainerExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = port }, terminalMode: true);
        try
        {
            await runtime.OpenAsync("a");
            string input = " \u001b[A\t\u0003\u0004\r";
            await runtime.WriteTerminalInputAsync(runtime.TerminalSessionId, input);
            CollectionAssert.AreEqual(new[] { input }, port.Sent);
            Assert.IsEmpty(runtime.Store.GetSnapshot().Histories.SelectMany(history => history.Commands));
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task Output_NewSession_BeginsWithAcknowledgedResetInsteadOfLossyLog()
    {
        var port = new FakeContainerExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = port }, terminalMode: true);
        try
        {
            await runtime.OpenAsync("a");
            Assert.IsTrue(runtime.TerminalOutput.TryRead(out TerminalOutputFrame? reset));
            Assert.AreEqual(string.Empty, reset.Text);
            reset.Acknowledge();
            await port.Output.Writer.WriteAsync("\u001b[31mred\r");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            TerminalOutputFrame frame = await runtime.TerminalOutput.ReadAsync(timeout.Token);
            Assert.AreEqual("\u001b[31mred\r", frame.Text);
            frame.Acknowledge();
            Assert.IsEmpty(runtime.Store.GetSnapshot().Output);
        }
        finally { await runtime.ShutdownAsync(); }
    }
}

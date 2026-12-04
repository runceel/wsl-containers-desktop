using WslContainersDesktop.Application.Ports;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;
using ExecSession = WslContainersDesktop_App_Tests.Fakes.FakeContainerExecSession;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class ContainerShellRuntimeTests
{
    [TestMethod]
    public async Task Send_Transcript_PrecedesFastOutputOnceAndPreservesNewDraft()
    {
        var session = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        try
        {
            await runtime.OpenAsync("a");
            await session.Output.Writer.WriteAsync("earlier output");
            await WaitForAsync(runtime, state => state.Output.Length == 1);
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged("  pwd  \r\n"));
            Task sending = runtime.SendAsync();
            await session.Output.Writer.WriteAsync("/home/app");
            await WaitForAsync(runtime, state => state.Output.LastOrDefault()?.Text == "/home/app");
            CollectionAssert.AreEqual(new[] { "earlier output", "  pwd  ", "/home/app" },
                runtime.Store.GetSnapshot().Output.Select(line => line.Text).ToArray());
            Assert.AreEqual(ContainerOutputKind.CommandSending, runtime.Store.GetSnapshot().Output[1].Kind);
            long sequence = runtime.Store.GetSnapshot().Output[1].Sequence;
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged("next draft"));
            await runtime.SendAsync();
            session.SendGate.SetResult();
            await sending;
            Assert.HasCount(1, session.Sent);
            Assert.AreEqual("next draft", runtime.Store.GetSnapshot().CommandText);
            Assert.AreEqual(ContainerOutputKind.Command, runtime.Store.GetSnapshot().Output[1].Kind);
            Assert.AreEqual(sequence, runtime.Store.GetSnapshot().Output[1].Sequence);
            Assert.AreEqual(1L, runtime.Store.GetSnapshot().TailRequestRevision,
                "Output, completion, and a duplicate busy send must not create additional tail requests.");
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged("true"));
            await runtime.SendAsync();
            Assert.AreEqual(new ContainerOutputLine(sequence + 2, "true", ContainerOutputKind.Command),
                runtime.Store.GetSnapshot().Output[^1], "A command with no output still has one transcript entry.");
            runtime.Store.Dispatch(new ContainerShellAction.ClearHistory("a"));
            Assert.AreEqual(2, runtime.Store.GetSnapshot().Output.Count(line => line.Kind == ContainerOutputKind.Command));
            Assert.AreEqual(2L, runtime.Store.GetSnapshot().TailRequestRevision);
        }
        finally { session.SendGate.TrySetResult(); await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task Send_TranscriptFailure_IsNotShownAsDeliveredAndKeepsInput()
    {
        var session = new ExecSession { SendException = new IOException("write failed") };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        try
        {
            await runtime.OpenAsync("a");
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged("retry me"));
            await runtime.SendAsync();
            Assert.HasCount(1, runtime.Store.GetSnapshot().Output);
            Assert.AreEqual(ContainerOutputKind.CommandFailed, runtime.Store.GetSnapshot().Output.Single().Kind);
            Assert.AreEqual("retry me", runtime.Store.GetSnapshot().Output.Single().Text);
            Assert.AreEqual("write failed", runtime.Store.GetSnapshot().StatusMessage);
            Assert.IsTrue(runtime.Store.GetSnapshot().IsError);
            Assert.AreEqual("retry me", runtime.Store.GetSnapshot().CommandText);
            Assert.IsEmpty(runtime.Store.GetSnapshot().CommandHistory);
            Assert.AreEqual(1L, runtime.Store.GetSnapshot().TailRequestRevision,
                "An attempted write still reveals its failed-command row.");
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task Send_RejectedOrTerminalInput_DoesNotCreateSimpleTranscript()
    {
        var session = new ExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        var terminal = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = new ExecSession() }, terminalMode: true);
        try
        {
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged("not connected"));
            await runtime.SendAsync();
            Assert.IsEmpty(runtime.Store.GetSnapshot().Output);
            await runtime.OpenAsync("a");
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged(" \r\n"));
            await runtime.SendAsync();
            Assert.IsEmpty(session.Sent);
            Assert.IsEmpty(runtime.Store.GetSnapshot().Output);
            await terminal.OpenAsync("a");
            await terminal.WriteTerminalInputAsync(terminal.TerminalSessionId, "pwd\r");
            terminal.Store.Dispatch(new ContainerShellAction.InputChanged("echo legacy caller"));
            await terminal.SendAsync();
            Assert.IsEmpty(terminal.Store.GetSnapshot().Output);
            Assert.AreEqual(0L, runtime.Store.GetSnapshot().TailRequestRevision);
            Assert.AreEqual(0L, terminal.Store.GetSnapshot().TailRequestRevision);
        }
        finally { await Task.WhenAll(runtime.ShutdownAsync(), terminal.ShutdownAsync()); }
    }

    [TestMethod]
    public async Task Send_TranscriptEvictedWhilePending_DoesNotResurrectOnCompletion()
    {
        var session = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session }, capacity: 1);
        try
        {
            await runtime.OpenAsync("a");
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged("pwd"));
            Task sending = runtime.SendAsync();
            await session.Output.Writer.WriteAsync("/home/app");
            await WaitForAsync(runtime, state => state.Output.LastOrDefault()?.Text == "/home/app");
            session.SendGate.SetResult();
            await sending;
            Assert.HasCount(1, runtime.Store.GetSnapshot().Output);
            Assert.AreEqual(ContainerOutputKind.Standard, runtime.Store.GetSnapshot().Output.Single().Kind);
            Assert.AreEqual("/home/app", runtime.Store.GetSnapshot().Output.Single().Text);
        }
        finally { session.SendGate.TrySetResult(); await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Transcript_BoundedAndSessionOnly_HideRetainsButDisconnectRemovesCommands(bool naturalExit)
    {
        var session = new ExecSession();
        var service = new FakeContainerManagementService { ExecSession = session };
        var runtime = new ContainerShellRuntime(service, capacity: 2);
        try
        {
            await runtime.OpenAsync("a");
            foreach (string command in new[] { "first", "second", "third" })
            {
                runtime.Store.Dispatch(new ContainerShellAction.InputChanged(command));
                await runtime.SendAsync();
            }
            CollectionAssert.AreEqual(new[] { "second", "third" },
                runtime.Store.GetSnapshot().Output.Select(line => line.Text).ToArray());
            await runtime.HideAsync();
            await runtime.OpenAsync("a");
            Assert.HasCount(2, runtime.Store.GetSnapshot().Output);
            if (naturalExit)
            {
                session.Output.Writer.Complete();
                await WaitForAsync(runtime, state => !state.IsConnected);
            }
            else await runtime.CloseAsync();
            Assert.IsEmpty(runtime.Store.GetSnapshot().Output);
            service.ExecSession = new ExecSession();
            await runtime.OpenAsync("a");
            Assert.IsEmpty(runtime.Store.GetSnapshot().Output);
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task RequestOpen_ApprovedSwitchFails_DoesNotClaimOldSessionIsStillConnected()
    {
        var alpha = new WslContainersDesktop.Domain.Container("a", "alpha", "demo",
            WslContainersDesktop.Domain.ContainerState.Running, DateTimeOffset.UnixEpoch);
        var beta = alpha with { Id = "b", Name = "beta" };
        var first = new ExecSession();
        var service = new FakeContainerManagementService { DefaultContainers = [alpha, beta], ExecSession = first };
        var runtime = new ContainerShellRuntime(service);
        try
        {
            await runtime.RequestOpenAsync(alpha, (_, _) => Task.FromResult(true));
            service.OpenExecSessionException = new IOException("new connection failed");
            Assert.IsTrue(await runtime.RequestOpenAsync(beta, (_, _) => Task.FromResult(true)));
            Assert.AreEqual(1, first.CloseCount);
            Assert.AreEqual("b", runtime.Store.GetSnapshot().SelectedId);
            Assert.AreEqual("beta", runtime.Store.GetSnapshot().SelectedName);
            Assert.IsFalse(runtime.Store.GetSnapshot().IsConnected);
            Assert.IsTrue(runtime.Store.GetSnapshot().IsError);
            Assert.AreEqual("new connection failed", runtime.Store.GetSnapshot().StatusMessage);
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task RequestOpen_TargetStopsDuringConfirmation_PreservesExistingConnection()
    {
        var alpha = new WslContainersDesktop.Domain.Container("a", "alpha", "demo",
            WslContainersDesktop.Domain.ContainerState.Running, DateTimeOffset.UnixEpoch);
        var beta = alpha with { Id = "b", Name = "beta" };
        var port = new ExecSession();
        var service = new FakeContainerManagementService { DefaultContainers = [alpha, beta], ExecSession = port };
        var runtime = new ContainerShellRuntime(service);
        try
        {
            await runtime.RequestOpenAsync(alpha, (_, _) => Task.FromResult(true));
            bool accepted = await runtime.RequestOpenAsync(beta, (_, _) =>
            {
                service.DefaultContainers = [alpha, beta with { State = WslContainersDesktop.Domain.ContainerState.Stopped }];
                return Task.FromResult(true);
            });
            Assert.IsFalse(accepted);
            Assert.AreEqual(0, port.CloseCount);
            Assert.AreEqual("a", runtime.Store.GetSnapshot().SelectedId);
            Assert.IsTrue(runtime.Store.GetSnapshot().IsConnected);
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task RequestOpen_CloseDuringConfirmation_RejectsLateAcceptance()
    {
        var alpha = new WslContainersDesktop.Domain.Container("a", "alpha", "demo",
            WslContainersDesktop.Domain.ContainerState.Running, DateTimeOffset.UnixEpoch);
        var beta = alpha with { Id = "b", Name = "beta" };
        var service = new FakeContainerManagementService { DefaultContainers = [alpha, beta], ExecSession = new ExecSession() };
        var runtime = new ContainerShellRuntime(service);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await runtime.RequestOpenAsync(alpha, (_, _) => Task.FromResult(true));
            Task<bool> opening = runtime.RequestOpenAsync(beta, (_, _) => { prompted.SetResult(); return answer.Task; });
            await prompted.Task;
            await runtime.CloseAsync();
            answer.SetResult(true);
            Assert.IsFalse(await opening);
            Assert.HasCount(1, service.OpenExecSessionCalls);
            Assert.IsFalse(runtime.Store.GetSnapshot().IsConnected);
        }
        finally { answer.TrySetResult(false); await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task RequestOpen_ExplicitSwitch_CancelPreservesSessionDraftAndOutput()
    {
        var first = new ExecSession();
        var second = new ExecSession();
        var alpha = new WslContainersDesktop.Domain.Container("aaaaaaaaaaaa1234", "alpha", "demo",
            WslContainersDesktop.Domain.ContainerState.Running, DateTimeOffset.UnixEpoch);
        var beta = alpha with { Id = "bbbbbbbbbbbb1234", Name = "beta" };
        var service = new FakeContainerManagementService { DefaultContainers = [alpha, beta] };
        service.OpenExecSessionResults.Enqueue(first);
        service.OpenExecSessionResults.Enqueue(second);
        var runtime = new ContainerShellRuntime(service);
        try
        {
            Assert.IsTrue(await runtime.RequestOpenAsync(alpha, (_, _) => throw new AssertFailedException("No switch yet.")));
            runtime.Store.Dispatch(new ContainerShellAction.InputChanged("unfinished"));
            await first.Output.Writer.WriteAsync("keep output");
            await WaitForAsync(runtime, state => state.Output.Length > 0);
            ContainerShellState before = runtime.Store.GetSnapshot();
            int confirmations = 0;
            Assert.IsFalse(await runtime.RequestOpenAsync(beta, (current, next) =>
            {
                confirmations++;
                Assert.AreEqual(alpha.Id, current.SelectedId);
                Assert.AreEqual(beta.Id, next.Id);
                return Task.FromResult(false);
            }));
            Assert.AreSame(before, runtime.Store.GetSnapshot());
            Assert.AreEqual(0, first.CloseCount);
            Assert.HasCount(1, service.OpenExecSessionCalls);
            Assert.IsTrue(await runtime.RequestOpenAsync(alpha, (_, _) => throw new AssertFailedException("Same target.")));
            Assert.AreEqual("unfinished", runtime.Store.GetSnapshot().CommandText);
            Assert.AreEqual("keep output", runtime.Store.GetSnapshot().Output[0].Text);
            Assert.IsTrue(await runtime.RequestOpenAsync(beta, (_, _) => Task.FromResult(true)));
            Assert.AreEqual(1, confirmations);
            Assert.AreEqual(1, first.CloseCount);
            Assert.AreEqual(beta.Id, runtime.Store.GetSnapshot().SelectedId);
            Assert.HasCount(2, service.OpenExecSessionCalls);
        }
        finally { await runtime.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task RequestOpen_StoppedTarget_DoesNotDisconnectCurrentModeOrOtherRuntime()
    {
        var alpha = new WslContainersDesktop.Domain.Container("a", "alpha", "demo",
            WslContainersDesktop.Domain.ContainerState.Running, DateTimeOffset.UnixEpoch);
        var beta = alpha with { Id = "b", State = WslContainersDesktop.Domain.ContainerState.Stopped };
        var simplePort = new ExecSession();
        var terminalPort = new ExecSession();
        var service = new FakeContainerManagementService { DefaultContainers = [alpha, beta] };
        service.OpenExecSessionResults.Enqueue(simplePort);
        service.OpenExecSessionResults.Enqueue(terminalPort);
        var simple = new ContainerShellRuntime(service);
        var terminal = new ContainerShellRuntime(service, terminalMode: true);
        try
        {
            Assert.IsTrue(await simple.RequestOpenAsync(alpha, (_, _) => Task.FromResult(true)));
            Assert.IsTrue(await terminal.RequestOpenAsync(alpha, (_, _) => Task.FromResult(true)));
            Assert.IsFalse(await terminal.RequestOpenAsync(beta, (_, _) => throw new AssertFailedException("Stopped target.")));
            Assert.AreEqual("a", terminal.Store.GetSnapshot().SelectedId);
            Assert.IsTrue(terminal.Store.GetSnapshot().IsConnected);
            Assert.IsTrue(terminal.Store.GetSnapshot().IsError);
            Assert.AreEqual(0, terminalPort.CloseCount);
            await simple.HideAsync();
            await simple.CloseAsync();
            Assert.AreEqual(1, simplePort.CloseCount);
            Assert.AreEqual(0, terminalPort.CloseCount);
            Assert.IsTrue(terminal.Store.GetSnapshot().IsConnected);
        }
        finally { await Task.WhenAll(simple.ShutdownAsync(), terminal.ShutdownAsync()); }
        Assert.AreEqual(1, terminalPort.CloseCount);
    }

    [TestMethod]
    public async Task History_TargetSwitchDuringSend_RecordsOnlyForCapturedContainer()
    {
        var first = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var second = new ExecSession();
        var service = new FakeContainerManagementService();
        service.OpenExecSessionResults.Enqueue(first);
        service.OpenExecSessionResults.Enqueue(second);
        service.OpenExecSessionResults.Enqueue(new ExecSession());
        var runtime = new ContainerShellRuntime(service);
        await runtime.OpenAsync("a");
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("echo only a"));
        Task sending = runtime.SendAsync();
        Task switching = runtime.OpenAsync("b");
        Assert.AreEqual("b", runtime.Store.GetSnapshot().SelectedId);
        first.SendGate.SetResult();
        await Task.WhenAll(sending, switching);
        Assert.IsEmpty(runtime.Store.GetSnapshot().CommandHistory);
        await runtime.OpenAsync("a");
        CollectionAssert.AreEqual(new[] { "echo only a" }, runtime.Store.GetSnapshot().CommandHistory.ToArray());
        await runtime.ShutdownAsync();
        Assert.IsEmpty(runtime.Store.GetSnapshot().Histories);
    }

    [TestMethod]
    public async Task History_ClearWhileSending_DoesNotRepopulateOnLateSuccess()
    {
        var session = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("clear before completion"));
        Task sending = runtime.SendAsync();
        runtime.Store.Dispatch(new ContainerShellAction.ClearHistory("a"));
        session.SendGate.SetResult();
        await sending;
        Assert.IsEmpty(runtime.Store.GetSnapshot().CommandHistory);
        Assert.AreEqual(string.Empty, runtime.Store.GetSnapshot().CommandText);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Open_LiveSameIdAndHide_ReusesReaderButDifferentIdClosesOldSession()
    {
        var first = new ExecSession();
        var second = new ExecSession();
        var service = new FakeContainerManagementService();
        service.OpenExecSessionResults.Enqueue(first);
        service.OpenExecSessionResults.Enqueue(second);
        var runtime = new ContainerShellRuntime(service);
        await runtime.OpenAsync("a");
        Assert.IsTrue(runtime.Store.GetSnapshot().IsConnected);
        await runtime.HideAsync();
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        Assert.AreEqual(0, first.CloseCount);
        await runtime.OpenAsync("a");
        Assert.HasCount(1, service.OpenExecSessionCalls);
        Assert.AreEqual(1, first.ReadCount);
        await runtime.OpenAsync("b");
        Assert.AreEqual(1, first.CloseCount);
        Assert.AreEqual("b", runtime.Store.GetSnapshot().SelectedId);
        await second.Output.Writer.WriteAsync("new output");
        await WaitForAsync(runtime, state => state.Output.LastOrDefault()?.Text == "new output");
        await runtime.ShutdownAsync();
        Assert.AreEqual(1, second.CloseCount);
    }

    [TestMethod]
    public async Task Open_KnownStopped_ShowsExistingStatusWithoutOpeningExec()
    {
        var service = new FakeContainerManagementService();
        var runtime = new ContainerShellRuntime(service);
        await runtime.OpenAsync("a", ContainerDetailsStateTests.Detail());
        Assert.IsTrue(runtime.Store.GetSnapshot().IsError);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsConnected);
        Assert.AreEqual("This container is stopped. Start it before opening a shell.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsEmpty(service.OpenExecSessionCalls);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Send_PendingCommand_TrimsOnlyCrLfAndPreservesConcurrentEditsWithSingleFlight()
    {
        var session = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("  echo hi  \r\n"));
        Task sending = runtime.SendAsync();
        Assert.IsTrue(runtime.Store.GetSnapshot().IsSending);
        CollectionAssert.AreEqual(new[] { "  echo hi  " }, session.Sent.ToArray());
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("next edit"));
        await runtime.SendAsync();
        Assert.HasCount(1, session.Sent);
        session.SendGate.SetResult();
        await sending;
        Assert.IsFalse(runtime.Store.GetSnapshot().IsSending);
        Assert.AreEqual("next edit", runtime.Store.GetSnapshot().CommandText);
        CollectionAssert.AreEqual(new[] { "  echo hi  " }, runtime.Store.GetSnapshot().CommandHistory.ToArray());
        await runtime.ShutdownAsync();
        Assert.IsEmpty(runtime.Store.GetSnapshot().Histories);
    }

    [TestMethod]
    public async Task Send_FailureThenSuccess_KeepsFailedInputAndClearsOnlySuccessfulSubmission()
    {
        var session = new ExecSession { SendException = new InvalidOperationException("send failed") };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("echo hi\r\n"));
        await runtime.SendAsync();
        Assert.AreEqual("send failed", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsError);
        Assert.AreEqual("echo hi\r\n", runtime.Store.GetSnapshot().CommandText);
        Assert.IsEmpty(runtime.Store.GetSnapshot().CommandHistory);
        session.SendException = null;
        await runtime.SendAsync();
        Assert.AreEqual(string.Empty, runtime.Store.GetSnapshot().CommandText);
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged(" \r\n"));
        await runtime.SendAsync();
        Assert.HasCount(2, session.Sent);
        CollectionAssert.AreEqual(new[] { "echo hi" }, runtime.Store.GetSnapshot().CommandHistory.ToArray());
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Close_InFlightSend_WaitsForItBeforeCompletingAndHidesPanel()
    {
        var session = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("command"));
        Task sending = runtime.SendAsync();
        Assert.HasCount(1, session.Sent);
        Task closing = runtime.CloseAsync();
        Assert.IsFalse(closing.IsCompleted);
        session.SendGate.SetResult();
        await sending;
        await closing;
        Assert.AreEqual(1, session.CloseCount);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsConnected);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Shutdown_PendingExecOpen_JoinsAndClosesLateSessionOrPreservesOriginalFailure(bool fails)
    {
        var gate = new TaskCompletionSource<IContainerExecSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeContainerManagementService();
        service.OpenExecSessionAsyncResults.Enqueue(() => gate.Task);
        var runtime = new ContainerShellRuntime(service);
        Task opening = runtime.RunFromUiAsync(() => runtime.OpenAsync("a"));
        Assert.HasCount(1, service.OpenExecSessionCalls);
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsFalse(shutdown.IsCompleted);
        ContainerShellState before = runtime.Store.GetSnapshot();
        var session = new ExecSession();
        var failure = new InvalidOperationException("late open failed");
        if (fails) gate.SetException(failure);
        else gate.SetResult(session);
        await opening;
        if (fails)
        {
            Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
            Assert.AreSame(failure, actual);
        }
        else
        {
            await shutdown;
            Assert.AreEqual(1, session.CloseCount);
            Assert.AreEqual(0, session.ReadCount);
        }
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }

    [TestMethod]
    public async Task Shutdown_LateReaderFailure_ClosesSessionAndPreservesOriginalFailure()
    {
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new ExecSession { OutputOverride = LateOutput(gate.Task) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        Assert.AreEqual(1, session.ReadCount);
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsTrue(runtime.IsShuttingDown);
        Assert.IsFalse(shutdown.IsCompleted);
        ContainerShellState before = runtime.Store.GetSnapshot();
        var failure = new InvalidOperationException("late output failed");
        gate.SetException(failure);
        Exception actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.AreEqual(1, session.CloseCount);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }

    [TestMethod]
    public async Task Output_Burst_EvictsOldestAndMarksNaturalDisconnect()
    {
        var session = new ExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session }, capacity: 2);
        await runtime.OpenAsync("a");
        Assert.IsTrue(runtime.Store.GetSnapshot().IsConnected);
        for (int i = 0; i < 10; i++) await session.Output.Writer.WriteAsync($"chunk-{i}");
        session.Output.Writer.Complete();
        await WaitForAsync(runtime, state => !state.IsConnected);
        CollectionAssert.AreEqual(new[] { "chunk-8", "chunk-9" }, runtime.Store.GetSnapshot().Output.Select(item => item.Text).ToArray());
        Assert.AreEqual("Shell disconnected.", runtime.Store.GetSnapshot().StatusMessage);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Close_OlderUiCompletionAfterReuse_DoesNotDisconnectReusedReader()
    {
        var session = new ExecSession();
        var dispatcher = new DelayedCompletionDispatcher();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session }, dispatcher);
        await runtime.OpenAsync("a");
        Assert.AreEqual(1, session.ReadCount);
        dispatcher.DelayNext = true;
        Task closing = runtime.CloseAsync();
        await runtime.OpenAsync("a");
        dispatcher.Completion.SetResult();
        await closing;
        Assert.AreEqual(0, session.CloseCount);
        await session.Output.Writer.WriteAsync("still live");
        await WaitForAsync(runtime, state => state.Output.LastOrDefault()?.Text == "still live");
        Assert.IsTrue(runtime.Store.GetSnapshot().IsConnected);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsVisible);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Shutdown_LateSendFailure_JoinsAndPreservesOrdinaryOrForeignCancellationError(bool foreignCancellation)
    {
        var session = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("command"));
        Task sending = runtime.RunFromUiAsync(runtime.SendAsync);
        Assert.HasCount(1, session.Sent);
        Task shutdown = runtime.ShutdownAsync();
        Assert.IsFalse(shutdown.IsCompleted);
        ContainerShellState before = runtime.Store.GetSnapshot();
        Exception failure = foreignCancellation ? new OperationCanceledException(new CancellationToken(true))
            : new InvalidOperationException("late send failed");
        session.SendGate.SetException(failure);
        await sending;
        Exception? actual = null;
        try { await shutdown; } catch (Exception error) { actual = error; }
        Assert.AreSame(failure, actual);
        Assert.AreEqual(1, session.CloseCount);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }

    [TestMethod]
    public async Task Shutdown_ReaderAndCloseBothFail_ReportsEachOriginalFailureOnce()
    {
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closeFailure = new InvalidOperationException("close failed");
        var readerFailure = new InvalidOperationException("reader failed");
        var session = new ExecSession { OutputOverride = LateOutput(gate.Task), CloseException = closeFailure };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        Assert.AreEqual(1, session.ReadCount);
        Task shutdown = runtime.ShutdownAsync();
        gate.SetException(readerFailure);
        AggregateException actual = await Assert.ThrowsExactlyAsync<AggregateException>(() => shutdown);
        var failures = actual.Flatten().InnerExceptions;
        Assert.HasCount(2, failures);
        Assert.Contains(closeFailure, failures);
        Assert.Contains(readerFailure, failures);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Open_SameIdUiCompletionWaitsForSendResult_PreservesSuccessfulClearOrNewFailure(bool fails)
    {
        var session = new ExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var dispatcher = new DelayedCompletionDispatcher();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session }, dispatcher);
        await runtime.OpenAsync("a");
        runtime.Store.Dispatch(new ContainerShellAction.InputChanged("echo once"));
        Task sending = runtime.SendAsync();
        Assert.HasCount(1, session.Sent);
        dispatcher.DelayNext = true;
        Task reopening = runtime.OpenAsync("a");
        if (fails) session.SendGate.SetException(new InvalidOperationException("send failed during open"));
        else session.SendGate.SetResult();
        await sending;
        dispatcher.Completion.SetResult();
        await reopening;
        Assert.AreEqual(fails ? "echo once" : string.Empty, runtime.Store.GetSnapshot().CommandText);
        Assert.AreEqual(fails, runtime.Store.GetSnapshot().IsError);
        if (fails) Assert.AreEqual("send failed during open", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsSending);
        await runtime.ShutdownAsync();
    }

    [TestMethod]
    public async Task Close_PortCloseFails_ReportsDisconnectedErrorInsteadOfKeepingConnectedUi()
    {
        var session = new ExecSession { CloseException = new InvalidOperationException("close failed") };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        Assert.IsTrue(runtime.Store.GetSnapshot().IsConnected);
        Exception? escaped = null;
        try { await runtime.CloseAsync(); } catch (Exception error) { escaped = error; }
        Assert.IsFalse(runtime.Store.GetSnapshot().IsConnected);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsError);
        Assert.AreEqual("close failed", runtime.Store.GetSnapshot().StatusMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsVisible);
        Assert.IsNull(escaped);
        await runtime.ShutdownAsync();
    }

    private static async IAsyncEnumerable<string> LateOutput(Task<string> value) { yield return await value; }

    private static async Task WaitForAsync(ContainerShellRuntime runtime, Func<ContainerShellState, bool> predicate)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check() { if (predicate(runtime.Store.GetSnapshot())) completion.TrySetResult(); }
        Action unsubscribe = runtime.Store.Subscribe(Check);
        try { Check(); await completion.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { unsubscribe(); }
    }

}

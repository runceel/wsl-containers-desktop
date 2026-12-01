using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;

namespace WslContainersDesktop_App_Tests.State;

[TestClass]
public sealed class SettingsRuntimeTests
{
    [TestMethod]
    public async Task SaveAsync_ValidInputs_ReloadsNormalizedLimitsAndAnnouncesManualRestart()
    {
        var service = MetService();
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        runtime.Store.Dispatch(new SettingsAction.MemoryInputChanged("08192"));
        runtime.Store.Dispatch(new SettingsAction.ProcessorInputChanged("04"));

        await runtime.SaveAsync();

        Assert.HasCount(1, service.SaveCalls);
        Assert.AreEqual(new WslResourceLimits(8192, 4), service.SaveCalls[0]);
        SettingsState state = runtime.Store.GetSnapshot();
        Assert.AreEqual("8192", state.MemoryMegabytesInput);
        Assert.AreEqual("4", state.ProcessorCountInput);
        Assert.AreEqual("Resource limits saved. Restart WSL (run 'wsl --shutdown') to apply the changes.", state.StatusMessage);
        Assert.IsNull(state.ErrorMessage);
        Assert.IsFalse(state.IsSaving);
    }

    [TestMethod]
    public async Task SaveAsync_ReadFailed_RejectsWritesAndKeepsReadError()
    {
        var service = MetService();
        service.GetLimitsException = new InvalidOperationException("cannot read .wslconfig");
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        runtime.Store.Dispatch(new SettingsAction.MemoryInputChanged("4096"));

        await runtime.SaveAsync();
        await runtime.ResetAsync();

        Assert.IsEmpty(service.SaveCalls);
        Assert.AreEqual(0, service.ResetCalls);
        Assert.AreEqual("cannot read .wslconfig", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsFalse(runtime.Store.GetSnapshot().CanEditResourceLimits);
    }

    [TestMethod]
    public async Task SaveAsync_WhilePending_RejectsDuplicateSaveResetAndRefresh()
    {
        var service = MetService();
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.Store.Dispatch(new SettingsAction.MemoryInputChanged("4096"));
        int reads = service.GetStatusCalls;

        Task pending = runtime.SaveAsync();
        try
        {
            Assert.IsTrue(runtime.Store.GetSnapshot().IsSaving);
            await runtime.SaveAsync();
            await runtime.ResetAsync();
            await runtime.RefreshAsync();
            Assert.HasCount(1, service.SaveCalls);
            Assert.AreEqual(0, service.ResetCalls);
            Assert.AreEqual(reads, service.GetStatusCalls);
        }
        finally
        {
            service.SaveGate.SetResult(true);
            await pending;
        }

        Assert.IsTrue(runtime.Store.GetSnapshot().CanEditResourceLimits);
    }

    [DataTestMethod]
    [DataRow("0")]
    [DataRow("-1")]
    [DataRow("3.5")]
    [DataRow("abc")]
    public async Task SaveAsync_InvalidInput_ReportsErrorWithoutWrite(string input)
    {
        var service = MetService();
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        runtime.Store.Dispatch(new SettingsAction.MemoryInputChanged(input));

        await runtime.SaveAsync();

        Assert.IsEmpty(service.SaveCalls);
        Assert.AreEqual("Enter a positive whole number, or leave the field blank to use the WSL default.",
            runtime.Store.GetSnapshot().ErrorMessage);
        Assert.AreEqual(input, runtime.Store.GetSnapshot().MemoryMegabytesInput);
    }

    [TestMethod]
    public async Task ResetAsync_ConfirmedRequest_ReloadsDefaultsAndAnnouncesManualRestart()
    {
        var service = MetService();
        service.Limits = new(4096, 2);
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();

        await runtime.ResetAsync();

        Assert.AreEqual(1, service.ResetCalls);
        SettingsState state = runtime.Store.GetSnapshot();
        Assert.AreEqual(string.Empty, state.MemoryMegabytesInput);
        Assert.AreEqual(string.Empty, state.ProcessorCountInput);
        Assert.AreEqual("Resource limits reset to WSL defaults. Restart WSL (run 'wsl --shutdown') to apply the changes.", state.StatusMessage);
    }

    [TestMethod]
    public async Task SaveAsync_PostWriteReloadFails_DisablesFurtherWritesUntilRefreshSucceeds()
    {
        var service = MetService();
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        runtime.Store.Dispatch(new SettingsAction.MemoryInputChanged("4096"));
        service.GetLimitsException = new InvalidOperationException("reload failed");

        await runtime.SaveAsync();
        await runtime.SaveAsync();
        await runtime.ResetAsync();

        Assert.HasCount(1, service.SaveCalls);
        Assert.AreEqual(0, service.ResetCalls);
        Assert.IsFalse(runtime.Store.GetSnapshot().CanEditResourceLimits);
        Assert.AreEqual("reload failed", runtime.Store.GetSnapshot().ErrorMessage);
        Assert.IsNull(runtime.Store.GetSnapshot().StatusMessage);
        service.GetLimitsException = null;
        await runtime.RefreshAsync();
        Assert.IsTrue(runtime.Store.GetSnapshot().CanEditResourceLimits);
        Assert.AreEqual("4096", runtime.Store.GetSnapshot().MemoryMegabytesInput);
    }

    [TestMethod]
    public async Task RefreshAsync_StartListenerThrows_ReleasesOperationAndAllowsRecovery()
    {
        var service = MetService();
        var runtime = new SettingsRuntime(service);
        bool throwOnce = true;
        Action unsubscribe = runtime.Store.Subscribe(() =>
        {
            if (throwOnce)
            {
                throwOnce = false;
                throw new InvalidOperationException("listener failed");
            }
        });

        try
        {
            await runtime.RefreshAsync();
        }
        catch (InvalidOperationException)
        {
            // The pre-fix notification failure must not obscure the permanent busy regression.
        }
        finally
        {
            unsubscribe();
        }

        await runtime.RefreshAsync();

        Assert.IsFalse(runtime.Store.GetSnapshot().IsLoading);
        Assert.IsTrue(runtime.Store.GetSnapshot().CanEditResourceLimits);
        Assert.AreEqual(1, service.GetStatusCalls);
    }

    [TestMethod]
    public async Task ShutdownAsync_PendingSave_CancelsOwnedOperationAndRejectsNewWork()
    {
        var service = MetService();
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pending = runtime.SaveAsync();
        try
        {
            Task shutdown = runtime.ShutdownAsync();
            Assert.IsTrue(service.SaveCancellationToken.IsCancellationRequested);
            await shutdown.WaitAsync(TimeSpan.FromSeconds(3));
            await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => runtime.RefreshAsync());
            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => runtime.SaveAsync());
            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => runtime.ResetAsync());
        }
        finally
        {
            service.SaveGate.TrySetResult(true);
            try { await pending; } catch (OperationCanceledException) { }
        }
    }

    [TestMethod]
    public async Task ShutdownAsync_ServiceIgnoresCancellation_WaitsWithoutPublishingLateResults()
    {
        var service = MetService();
        service.IgnoreSaveCancellation = true;
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pending = runtime.SaveAsync();
        SettingsState beforeShutdown = runtime.Store.GetSnapshot();
        int reads = service.GetLimitsCalls;
        try
        {
            Task shutdown = runtime.ShutdownAsync();
            Assert.AreSame(shutdown, runtime.ShutdownAsync());
            Assert.IsFalse(shutdown.IsCompleted);
            service.SaveGate.SetResult(true);
            await shutdown.WaitAsync(TimeSpan.FromSeconds(3));
            await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
            Assert.AreSame(beforeShutdown, runtime.Store.GetSnapshot());
            Assert.AreEqual(reads, service.GetLimitsCalls);
        }
        finally
        {
            service.SaveGate.TrySetResult(true);
            try { await pending; } catch (OperationCanceledException) { }
        }
    }

    [TestMethod]
    public async Task ShutdownAsync_LateServiceFailure_ReportsFailureWithoutPublishingToClosedSession()
    {
        var service = MetService();
        service.IgnoreSaveCancellation = true;
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pending = runtime.SaveAsync();
        SettingsState beforeShutdown = runtime.Store.GetSnapshot();
        var failure = new InvalidOperationException("late write failed");
        Task shutdown = runtime.ShutdownAsync();
        service.SaveException = failure;
        service.SaveGate.SetResult(true);

        InvalidOperationException actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown);
        Assert.AreSame(failure, actual);
        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pending));
        Assert.AreSame(beforeShutdown, runtime.Store.GetSnapshot());
    }

    [TestMethod]
    public async Task RunFromUiAsync_AfterShutdown_DoesNotThrowOrPublishState()
    {
        var runtime = new SettingsRuntime(MetService());
        await runtime.RefreshAsync();
        await runtime.ShutdownAsync();
        SettingsState before = runtime.Store.GetSnapshot();
        Exception? observed = null;
        try { await runtime.RunFromUiAsync(runtime.SaveAsync); } catch (Exception error) { observed = error; }

        Assert.IsNull(observed);
        Assert.AreSame(before, runtime.Store.GetSnapshot());
    }

    [TestMethod]
    public async Task RunFromUiAsync_OwnedCancellation_DoesNotEscapeHandler()
    {
        var service = MetService();
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task uiAction = runtime.RunFromUiAsync(runtime.SaveAsync);
        await runtime.ShutdownAsync();
        Exception? observed = null;
        try { await uiAction; } catch (Exception error) { observed = error; }

        Assert.IsNull(observed);
    }

    [TestMethod]
    public async Task RunFromUiAsync_LateOwnedFailure_IsReportedByShutdownNotUnhandledHandler()
    {
        var service = MetService();
        service.IgnoreSaveCancellation = true;
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task uiAction = runtime.RunFromUiAsync(runtime.SaveAsync);
        Task shutdown = runtime.ShutdownAsync();
        var failure = new InvalidOperationException("late failure");
        service.SaveException = failure;
        service.SaveGate.SetResult(true);
        Exception? observed = null;
        try { await uiAction; } catch (Exception error) { observed = error; }
        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => shutdown));
        Assert.IsNull(observed);
    }

    [TestMethod]
    public async Task RunFromUiAsync_UnownedFailureAfterShutdown_IsNotMasked()
    {
        var runtime = new SettingsRuntime(MetService());
        await runtime.ShutdownAsync();
        var failure = new InvalidOperationException("unowned failure");

        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => runtime.RunFromUiAsync(() => Task.FromException(failure))));
    }

    [TestMethod]
    public async Task ShutdownAsync_CancellationCallbackAndOperationFail_ReportsBothFailures()
    {
        var service = MetService();
        service.IgnoreSaveCancellation = true;
        var runtime = new SettingsRuntime(service);
        await runtime.RefreshAsync();
        service.SaveGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pending = runtime.SaveAsync();
        var callbackFailure = new InvalidOperationException("cancellation callback failed");
        var operationFailure = new InvalidOperationException("late write failed");
        using CancellationTokenRegistration registration = service.SaveCancellationToken.Register(() => throw callbackFailure);
        Task shutdown = runtime.ShutdownAsync();
        service.SaveException = operationFailure;
        service.SaveGate.SetResult(true);

        AggregateException actual = await Assert.ThrowsExactlyAsync<AggregateException>(() => shutdown);
        Assert.HasCount(2, actual.Flatten().InnerExceptions);
        CollectionAssert.Contains(actual.Flatten().InnerExceptions.ToArray(), callbackFailure);
        CollectionAssert.Contains(actual.Flatten().InnerExceptions.ToArray(), operationFailure);
        Assert.AreSame(operationFailure, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pending));
    }

    private static FakeSettingsService MetService() => new()
    {
        Status = new("2.9.3", true, true),
    };
}

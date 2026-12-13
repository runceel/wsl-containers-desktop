using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Windows;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Windows;

[TestClass]
[DoNotParallelize]
public sealed class ApplicationWindowLifetimeTests
{
    [UITestMethod]
    public Task FinalClose_HiddenTerminal_JoinsBothIndependentShellModesBeforeNativeClose() => RunOnUIThreadAsync(async () =>
    {
        var simplePort = new FakeContainerExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var terminalPort = new FakeContainerExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var simple = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = simplePort });
        var terminal = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = terminalPort }, terminalMode: true);
        await simple.OpenAsync("simple");
        await terminal.OpenAsync("terminal");
        simple.Store.Dispatch(new ContainerShellAction.InputChanged("pending simple"));
        Task simpleSend = simple.RunFromUiAsync(simple.SendAsync);
        Task terminalSend = terminal.RunFromUiAsync(() => terminal.WriteTerminalInputAsync(terminal.TerminalSessionId, "pending terminal"));
        Window main = CreateWindow(), hidden = CreateWindow();
        bool mainClosed = false, terminalClosed = false;
        main.Closed += (_, _) => mainClosed = true;
        hidden.Closed += (_, _) => terminalClosed = true;
        var lifetime = new ApplicationWindowLifetime(() => Task.WhenAll(simple.ShutdownAsync(), terminal.ShutdownAsync()),
            (_, error) => Task.FromException(error), (_, error) => throw error);
        lifetime.Register(main, () => { });
        lifetime.Register(hidden, () => { }, retainOnClose: true);
        try
        {
            await lifetime.RequestCloseAsync(hidden);
            Task closing = lifetime.RequestCloseAsync(main);
            Assert.IsFalse(closing.IsCompleted);
            simplePort.SendGate.SetResult();
            await simpleSend;
            Assert.IsFalse(closing.IsCompleted, "The terminal mode still owns pending raw input.");
            Assert.IsFalse(mainClosed || terminalClosed);
            terminalPort.SendGate.SetResult();
            await Task.WhenAll(closing, terminalSend);
            Assert.IsTrue(mainClosed && terminalClosed);
            Assert.AreEqual(1, simplePort.CloseCount);
            Assert.AreEqual(1, terminalPort.CloseCount);
        }
        finally
        {
            simplePort.SendGate.TrySetResult();
            terminalPort.SendGate.TrySetResult();
            await Task.WhenAll(simple.ShutdownAsync(), terminal.ShutdownAsync());
            if (!mainClosed) main.AppWindow.Destroy();
            if (!terminalClosed) hidden.AppWindow.Destroy();
        }
    });

    [UITestMethod]
    public Task Show_HiddenTerminal_CountsAsVisibleUntilItsOwnFinalClose() => RunOnUIThreadAsync(async () =>
    {
        Window main = CreateWindow(), terminal = CreateWindow();
        int stops = 0;
        bool mainClosed = false, terminalClosed = false;
        var lifetime = new ApplicationWindowLifetime(() => { stops++; return Task.CompletedTask; },
            (_, error) => Task.FromException(error), (_, error) => throw error);
        main.Closed += (_, _) => mainClosed = true;
        terminal.Closed += (_, _) => terminalClosed = true;
        lifetime.Register(main, () => { });
        lifetime.Register(terminal, () => { }, retainOnClose: true);
        try
        {
            await lifetime.RequestCloseAsync(terminal);
            lifetime.Show(terminal);
            Assert.IsTrue(terminal.AppWindow.IsVisible, "Reopening must show the retained native Window.");
            await lifetime.RequestCloseAsync(main);
            Assert.IsTrue(mainClosed);
            Assert.IsFalse(terminalClosed);
            Assert.AreEqual(0, stops, "A reopened terminal is a visible application window.");
            await lifetime.RequestCloseAsync(terminal);
            Assert.IsTrue(terminalClosed);
            Assert.AreEqual(1, stops);
        }
        finally
        {
            if (!mainClosed) main.AppWindow.Destroy();
            if (!terminalClosed) terminal.AppWindow.Destroy();
        }
    });

    [UITestMethod]
    public Task Close_RetainedTerminal_HidesUntilLastWindowJoinsAndClosesBoth() => RunOnUIThreadAsync(async () =>
    {
        Window main = CreateWindow(), terminal = CreateWindow();
        bool mainClosed = false, terminalClosed = false;
        int released = 0, stops = 0;
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lifetime = new ApplicationWindowLifetime(() => { stops++; return joined.Task; },
            (_, error) => Task.FromException(error), (_, error) => throw error);
        main.Closed += (_, _) => mainClosed = true;
        terminal.Closed += (_, _) => terminalClosed = true;
        lifetime.Register(main, () => released++);
        lifetime.Register(terminal, () => released++, retainOnClose: true);
        try
        {
            await lifetime.RequestCloseAsync(terminal);
            Assert.IsFalse(terminalClosed, "Closing a retained terminal must preserve its Window and parser.");
            Assert.AreEqual(0, released);
            Assert.AreEqual(0, stops);
            Task closing = lifetime.RequestCloseAsync(main);
            Assert.IsTrue(lifetime.IsShuttingDown);
            Assert.IsFalse(mainClosed || terminalClosed, "Native windows must survive until shared work joins.");
            Assert.AreEqual(2, released);
            joined.SetResult();
            await closing;
            Assert.IsTrue(mainClosed && terminalClosed, "A hidden terminal must not keep the process alive.");
            Assert.AreEqual(1, stops);
        }
        finally
        {
            joined.TrySetResult();
            if (!mainClosed) main.AppWindow.Destroy();
            if (!terminalClosed) terminal.AppWindow.Destroy();
        }
    });

    [UITestMethod]
    public Task NativeClose_MainThenPopout_KeepsOwnersAliveUntilLastWindowAndJoinsBeforeFinalClose() =>
        RunOnUIThreadAsync(async () =>
    {
        var result = new TaskCompletionSource<DashboardSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeDashboardService { GetSnapshotAsyncFunc = _ => result.Task };
        var runtime = new DashboardRuntime(service);
        Task work = runtime.RunFromUiAsync(runtime.RefreshAsync);
        var order = new List<string>();
        var lifetime = new ApplicationWindowLifetime(() =>
        {
            order.Add("shutdown");
            return runtime.ShutdownAsync();
        }, (_, error) => Task.FromException(error), (_, error) => throw error);
        Window main = CreateWindow();
        Window popout = CreateWindow();
        bool mainClosed = false, popoutClosed = false;
        main.Closed += (_, _) => mainClosed = true;
        popout.Closed += (_, _) =>
        {
            popoutClosed = true;
            order.Add("closed");
        };
        lifetime.Register(main, () => order.Add("release-main"));
        lifetime.Register(popout, () => order.Add("release-popout"));
        try
        {
            await UntilAsync(() => ((FrameworkElement)popout.Content).XamlRoot is not null);
            Assert.IsTrue(PostMessageW(WinRT.Interop.WindowNative.GetWindowHandle(main), 0x0010, 0, 0));
            await UntilAsync(() => mainClosed);
            Assert.IsFalse(runtime.IsShuttingDown);
            Assert.IsFalse(lifetime.IsShuttingDown);
            Assert.HasCount(0, order.Where(item => item == "shutdown").ToArray());
            Assert.IsTrue(PostMessageW(WinRT.Interop.WindowNative.GetWindowHandle(popout), 0x0010, 0, 0));
            await UntilAsync(() => popoutClosed || runtime.IsShuttingDown);
            Assert.IsFalse(popoutClosed, "The last native window must stay alive while owned work is joining.");
            Assert.IsTrue(lifetime.IsShuttingDown);
            Assert.IsNotNull(((FrameworkElement)popout.Content).XamlRoot);
            Task closing = lifetime.RequestCloseAsync(popout);
            Assert.AreSame(closing, lifetime.RequestCloseAsync(popout));
            Assert.IsFalse(closing.IsCompleted);
            CollectionAssert.AreEqual(new[] { "release-main", "release-popout", "shutdown" }, order);
            result.SetResult(State.DashboardStateTests.Snapshot());
            await closing;
            await work;
            Assert.IsTrue(popoutClosed);
            Assert.IsNull(lifetime.ShutdownFailure);
            CollectionAssert.AreEqual(new[] { "release-main", "release-popout", "shutdown", "closed" }, order);
        }
        finally
        {
            result.TrySetResult(State.DashboardStateTests.Snapshot());
            await runtime.ShutdownAsync();
            await work;
            if (!mainClosed) main.Close();
            if (!popoutClosed) popout.Close();
        }
    });

    [UITestMethod]
    public Task ShutdownFailure_ReportsBeforeCloseAndRepeatedRequestsShareAcknowledgment() => RunOnUIThreadAsync(async () =>
    {
        var failure = new IOException("late owner failure");
        var acknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? reported = null;
        Window window = CreateWindow();
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        int releases = 0, stops = 0;
        var lifetime = new ApplicationWindowLifetime(() =>
        {
            stops++;
            return Task.FromException(failure);
        }, (owner, error) =>
        {
            Assert.AreSame(window, owner);
            reported = error;
            return acknowledged.Task;
        }, (_, error) => throw error);
        lifetime.Register(window, () => releases++);
        try
        {
            Task closing = lifetime.RequestCloseAsync(window);
            await UntilAsync(() => reported is not null);
            Assert.AreSame(failure, reported);
            Assert.AreSame(failure, lifetime.ShutdownFailure);
            Assert.IsFalse(closed);
            Assert.IsFalse(closing.IsCompleted);
            Assert.AreSame(closing, lifetime.RequestCloseAsync(window));
            Assert.AreEqual(1, releases);
            Assert.AreEqual(1, stops);
            Assert.ThrowsExactly<ObjectDisposedException>(() => lifetime.Register(window, () => { }));
            acknowledged.SetResult();
            await closing;
            Assert.IsTrue(closed);
        }
        finally
        {
            acknowledged.TrySetResult();
            if (!closed) window.Close();
        }
    });

    private static Window CreateWindow()
    {
        var window = new Window { Content = new Grid() };
        window.Activate();
        window.AppWindow.Hide();
        return window;
    }

    [UITestMethod]
    public Task Shutdown_SeveralOwnersFail_ReportsEveryJoinedFailure() => RunOnUIThreadAsync(async () =>
    {
        var first = new IOException("reader failed");
        var second = new InvalidOperationException("exec failed");
        Exception? reported = null;
        var lifetime = new ApplicationWindowLifetime(() => Task.WhenAll(Task.FromException(first), Task.FromException(second)),
            (_, failure) =>
            {
                reported = failure;
                return Task.CompletedTask;
            }, (_, error) => throw error);
        Window window = CreateWindow();
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        lifetime.Register(window, () => { });
        try
        {
            await lifetime.RequestCloseAsync(window);
            Assert.IsTrue(closed);
            Assert.IsInstanceOfType<AggregateException>(reported);
            CollectionAssert.AreEquivalent(new Exception[] { first, second }, ((AggregateException)reported).InnerExceptions.ToArray());
            Assert.AreSame(reported, lifetime.ShutdownFailure);
        }
        finally { if (!closed) window.Close(); }
    });

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);

    [UITestMethod]
    public Task FailureReporter_Throws_FallbackAcknowledgesBothFailuresBeforeFinalClose() => RunOnUIThreadAsync(async () =>
    {
        var original = new IOException("late owner failure");
        var reporting = new InvalidOperationException("dialog unavailable");
        Window window = CreateWindow();
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        Exception? fallback = null;
        var lifetime = new ApplicationWindowLifetime(() => Task.FromException(original),
            (_, _) => Task.FromException(reporting), (owner, failure) =>
            {
                Assert.AreSame(window, owner);
                Assert.IsFalse(closed);
                fallback = failure;
            });
        lifetime.Register(window, () => { });
        try
        {
            Task closing = lifetime.RequestCloseAsync(window);
            _ = closing.Exception;
            Assert.IsFalse(closing.IsFaulted, "A failed ContentDialog must not leave the close gate permanently faulted.");
            await closing;
            Assert.IsTrue(closed);
            Assert.IsInstanceOfType<AggregateException>(fallback);
            CollectionAssert.AreEquivalent(new Exception[] { original, reporting }, ((AggregateException)fallback).InnerExceptions.ToArray());
            Assert.AreSame(fallback, lifetime.ShutdownFailure);
        }
        finally { if (!closed) window.Close(); }
    });

    [UITestMethod]
    public Task FallbackReporter_Throws_PreservesFailuresAndAllowsExplicitRetry() => RunOnUIThreadAsync(async () =>
    {
        var original = new IOException("late owner failure");
        var reporting = new InvalidOperationException("dialog unavailable");
        var native = new System.ComponentModel.Win32Exception("native notification unavailable");
        Window window = CreateWindow();
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        int attempts = 0;
        var lifetime = new ApplicationWindowLifetime(() => Task.FromException(original),
            (_, _) => Task.FromException(reporting), (_, _) =>
            {
                if (++attempts == 1) throw native;
            });
        lifetime.Register(window, () => { });
        try
        {
            AggregateException failure = await Assert.ThrowsExactlyAsync<AggregateException>(() => lifetime.RequestCloseAsync(window));
            CollectionAssert.AreEquivalent(new Exception[] { original, reporting, native }, failure.InnerExceptions.ToArray());
            Assert.AreSame(failure, lifetime.ShutdownFailure);
            Assert.IsFalse(closed);
            Assert.IsTrue(lifetime.IsShuttingDown);
            await lifetime.RequestCloseAsync(window);
            Assert.IsTrue(closed);
            Assert.AreEqual(2, attempts);
        }
        finally { if (!closed) window.AppWindow.Destroy(); }
    });

    [UITestMethod]
    public Task NativeClose_BothReportersFail_ObservesFailureAndAllowsAnotherClose() => RunOnUIThreadAsync(async () =>
    {
        var original = new IOException("late owner failure");
        var reporting = new InvalidOperationException("dialog unavailable");
        var native = new System.ComponentModel.Win32Exception("native notification unavailable");
        Window window = CreateWindow();
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        int attempts = 0;
        var lifetime = new ApplicationWindowLifetime(() => Task.FromException(original),
            (_, _) => Task.FromException(reporting), (_, _) =>
            {
                if (++attempts == 1) throw native;
            });
        lifetime.Register(window, () => { });
        try
        {
            nint handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            Assert.IsTrue(PostMessageW(handle, 0x0010, 0, 0));
            await UntilAsync(() => attempts == 1);
            Assert.IsFalse(closed);
            Assert.IsInstanceOfType<AggregateException>(lifetime.ShutdownFailure);
            CollectionAssert.AreEquivalent(new Exception[] { original, reporting, native },
                ((AggregateException)lifetime.ShutdownFailure).InnerExceptions.ToArray());
            Assert.IsTrue(PostMessageW(handle, 0x0010, 0, 0));
            await UntilAsync(() => closed);
            Assert.AreEqual(2, attempts);
        }
        finally { if (!closed) window.AppWindow.Destroy(); }
    });
}

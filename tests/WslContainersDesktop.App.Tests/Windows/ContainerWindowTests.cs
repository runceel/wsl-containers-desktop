using System.Threading.Channels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Windows;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Windows;

[TestClass]
[DoNotParallelize]
public sealed class ContainerWindowTests
{
    [UITestMethod]
    public Task TerminalTitle_TargetChanges_UpdatesNativeTitleAndTitlebarAndDetachesOnRelease() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService(), terminalMode: true);
        using var resources = new ThemeResourceFixture();
        var window = new ShellWindow(runtime, key => key == "TerminalModeName" ? "Terminal" : key);
        try
        {
            runtime.Store.Dispatch(new ContainerShellAction.Opening("1234567890123456", "alpha"));
            Assert.AreEqual("alpha (123456789012) — Terminal — Hakonexa", window.Title);
            Assert.AreEqual(window.Title, Descendants(window.Content).OfType<TitleBar>().Single().Title);
            runtime.Store.Dispatch(new ContainerShellAction.Opening("short", "beta"));
            Assert.AreEqual("beta (short) — Terminal — Hakonexa", window.Title);
            window.ReleaseUi();
            runtime.Store.Dispatch(new ContainerShellAction.TargetNamed("detached"));
            Assert.AreEqual("beta (short) — Terminal — Hakonexa", window.Title);
        }
        finally { window.Close(); await runtime.ShutdownAsync(); }
    });

    public TestContext TestContext { get; set; } = null!;
    [UITestMethod]
    public Task LogsWindow_CloseAndReopen_PreservesReaderOutputTitlebarAndLoadedDpiResize() => RunOnUIThreadAsync(async () =>
    {
        var channel = Channel.CreateUnbounded<string>();
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [new Container("a", "alpha", "demo:v1", ContainerState.Running, DateTimeOffset.UnixEpoch)],
            DefaultLogs = ["existing"],
            FollowLogsChannel = channel,
        };
        var runtime = new ContainerLogsRuntime(service);
        await runtime.OpenAsync("a");
        using var resources = new ThemeResourceFixture();
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Window window = CreateWindow(() => new LogsWindow(runtime, key => $"localized:{key}"));
                bool closed = false;
                window.Closed += (_, _) => closed = true;
                window.Activate();
                try
                {
                    await UntilAsync(() => Find<Button>(window.Content, "LogsWindow_BtnCloseLogs") is not null);
                    window.AppWindow.Hide();
                    AssertWindow(window, "LogsWindow");
                    ListView output = Find<ListView>(window.Content, "LogsWindow_LstLogs")!;
                    Assert.AreEqual(ItemsUpdatingScrollMode.KeepLastItemInView,
                        ((ItemsStackPanel)output.ItemsPanelRoot).ItemsUpdatingScrollMode);
                    Assert.AreEqual("existing", Descendants(output).OfType<TextBlock>().First(text => text.Text == "existing").Text);
                    Invoke(Find<Button>(window.Content, "LogsWindow_BtnCloseLogs")!);
                    await UntilAsync(() => closed);
                    Assert.IsFalse(runtime.IsShuttingDown);
                    Assert.AreEqual(0, service.FollowCancellationCount);
                }
                finally { if (!closed) window.Close(); }
            }
            Assert.HasCount(1, service.FollowContainerLogsCalls);
        }
        finally { await runtime.ShutdownAsync(); }
        Assert.AreEqual(1, service.FollowCancellationCount);
    });

    [UITestMethod]
    public Task ShellWindow_CloseAndReopen_PreservesExecAndInputButDetachesClosedHost() => RunOnUIThreadAsync(async () =>
    {
        var session = new FakeContainerExecSession();
        var service = new FakeContainerManagementService { ExecSession = session };
        var runtime = new ContainerShellRuntime(service);
        await runtime.OpenAsync("a");
        using var resources = new ThemeResourceFixture();
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Window window = CreateWindow(() => new ShellWindow(runtime, key => $"localized:{key}"));
                bool closed = false;
                window.Closed += (_, _) => closed = true;
                window.Activate();
                try
                {
                    await UntilAsync(() => Find<TextBox>(window.Content, "ShellWindow_TxtShellCommand") is not null);
                    window.AppWindow.Hide();
                    AssertWindow(window, "ShellWindow");
                    TextBox input = Find<TextBox>(window.Content, "ShellWindow_TxtShellCommand")!;
                    if (attempt == 1) Assert.AreEqual("unsent", input.Text);
                    input.Text = "unsent";
                    Assert.AreEqual("unsent", runtime.Store.GetSnapshot().CommandText);
                    Invoke(Find<Button>(await OpenShellActionsAsync(window.Content), "ShellWindow_BtnCloseShell")!);
                    await UntilAsync(() => closed);
                    input.Text = "detached";
                    Assert.AreEqual("unsent", runtime.Store.GetSnapshot().CommandText);
                    Assert.IsTrue(runtime.Store.GetSnapshot().IsConnected);
                    Assert.AreEqual(0, session.CloseCount);
                }
                finally { if (!closed) window.Close(); }
            }
            Assert.HasCount(1, service.OpenExecSessionCalls);
        }
        finally { await runtime.ShutdownAsync(); }
        Assert.AreEqual(1, session.CloseCount);
    });

    private static void AssertWindow(Window window, string name)
    {
        Assert.AreEqual($"localized:{name}.Title", window.Title);
        Assert.IsTrue(window.ExtendsContentIntoTitleBar);
        Assert.AreEqual(TitleBarHeightOption.Tall, window.AppWindow.TitleBar.PreferredHeightOption);
        TitleBar bar = Descendants(window.Content).OfType<TitleBar>().Single();
        Assert.IsFalse(bar.IsPaneToggleButtonVisible);
        Assert.IsFalse(bar.IsBackButtonVisible);
        Assert.IsInstanceOfType<ImageIconSource>(bar.IconSource);
        var root = (Grid)window.Content;
        Assert.AreEqual(48, root.RowDefinitions[0].Height.Value);
        double scale = root.XamlRoot.RasterizationScale;
        Assert.AreEqual((int)(1000 * scale), window.AppWindow.Size.Width);
        Assert.AreEqual((int)(700 * scale), window.AppWindow.Size.Height);
    }

    [UITestMethod]
    public Task PopoutCloseButtons_LastWindow_JoinsAllOwnersWithoutWaitingOnItsOwnClickHandler() => RunOnUIThreadAsync(async () =>
    {
        var result = new TaskCompletionSource<WslContainersDesktop.Application.Ports.DashboardSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var dashboard = new DashboardRuntime(new FakeDashboardService { GetSnapshotAsyncFunc = _ => result.Task });
        Task work = dashboard.RunFromUiAsync(dashboard.RefreshAsync);
        var exec = new FakeContainerExecSession();
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [new Container("a", "alpha", "demo:v1", ContainerState.Running, DateTimeOffset.UnixEpoch)],
            DefaultLogs = ["existing"],
            FollowLogsChannel = Channel.CreateUnbounded<string>(),
            ExecSession = exec,
        };
        var logs = new ContainerLogsRuntime(service);
        var shell = new ContainerShellRuntime(service);
        await logs.OpenAsync("a");
        await shell.OpenAsync("a");
        var lifetime = new ApplicationWindowLifetime(
            () => Task.WhenAll(dashboard.ShutdownAsync(), logs.ShutdownAsync(), shell.ShutdownAsync()),
            (_, failure) => Task.FromException(failure), (_, failure) => throw failure);
        using var resources = new ThemeResourceFixture();
        var logsWindow = new LogsWindow(logs, key => key, lifetime.RequestCloseAsync);
        var shellWindow = new ShellWindow(shell, key => key, lifetime.RequestCloseAsync);
        bool logsClosed = false, shellClosed = false;
        logsWindow.Closed += (_, _) => logsClosed = true;
        shellWindow.Closed += (_, _) => shellClosed = true;
        lifetime.Register(logsWindow, logsWindow.ReleaseUi);
        lifetime.Register(shellWindow, shellWindow.ReleaseUi);
        logsWindow.Activate();
        logsWindow.AppWindow.Hide();
        shellWindow.Activate();
        shellWindow.AppWindow.Hide();
        try
        {
            await UntilAsync(() => Find<Button>(logsWindow.Content, "LogsWindow_BtnCloseLogs") is not null &&
                Find<Button>(shellWindow.Content, "ShellWindow_BtnShellActions") is not null);
            Invoke(Find<Button>(logsWindow.Content, "LogsWindow_BtnCloseLogs")!);
            await UntilAsync(() => logsClosed);
            Assert.IsFalse(logs.IsShuttingDown);
            Assert.IsFalse(shell.IsShuttingDown);
            Assert.AreEqual(0, service.FollowCancellationCount);
            Assert.AreEqual(0, exec.CloseCount);
            Invoke(Find<Button>(await OpenShellActionsAsync(shellWindow.Content), "ShellWindow_BtnCloseShell")!);
            await UntilAsync(() => lifetime.IsShuttingDown);
            Assert.IsFalse(shellClosed);
            Task closing = lifetime.RequestCloseAsync(shellWindow);
            Assert.IsFalse(closing.IsCompleted);
            result.SetResult(WslContainersDesktop_App_Tests.State.DashboardStateTests.Snapshot());
            await closing;
            await work;
            Assert.IsTrue(shellClosed);
            Assert.AreEqual(1, service.FollowCancellationCount);
            Assert.AreEqual(1, exec.CloseCount);
            Assert.IsNull(lifetime.ShutdownFailure);
        }
        finally
        {
            result.TrySetResult(WslContainersDesktop_App_Tests.State.DashboardStateTests.Snapshot());
            await Task.WhenAll(dashboard.ShutdownAsync(), logs.ShutdownAsync(), shell.ShutdownAsync());
            await work;
            if (!logsClosed) logsWindow.Close();
            if (!shellClosed) shellWindow.Close();
        }
    });

    private static async Task<DependencyObject> OpenShellActionsAsync(DependencyObject root)
    {
        Button button = Find<Button>(root, "ShellWindow_BtnShellActions")!;
        var flyout = (Flyout)button.Flyout;
        Invoke(button);
        await UntilAsync(() => flyout.IsOpen);
        await UntilAsync(() => Find<Button>(flyout.Content, "ShellWindow_BtnCloseShell") is not null);
        return flyout.Content;
    }

    private Window CreateWindow(Func<Window> create)
    {
        try { return create(); }
        catch (Microsoft.UI.Xaml.Markup.XamlParseException error)
        {
            TestContext.WriteLine($"XAML HRESULT: {error.HResult:X8}");
            foreach (System.Collections.DictionaryEntry entry in error.Data)
                TestContext.WriteLine($"{entry.Key}: {entry.Value}");
            throw;
        }
    }

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);
    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
}

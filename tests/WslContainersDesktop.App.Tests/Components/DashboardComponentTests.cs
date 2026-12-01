using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop.Application.Ports;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.Navigation;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.State;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class DashboardComponentTests
{
    [UITestMethod]
    public Task Render_CountCardsAndStats_PreserveResourcesGeometryAndTypedDeepActions() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeDashboardService { Snapshot = DashboardStateTests.Snapshot() };
        var runtime = new DashboardRuntime(service);
        await runtime.RefreshAsync();
        var navigation = new NavigationSession();
        var containers = new FakeContainerManagementService
        {
            ContainerDetail = ContainerDetailsStateTests.Detail("c1"),
            DefaultContainers = new[]
            {
                new WslContainersDesktop.Domain.Container("c1", "web", "img",
                    WslContainersDesktop.Domain.ContainerState.Stopped, DateTimeOffset.UnixEpoch),
            },
            DefaultLogs = ["line"],
        };
        var details = new ContainerDetailsRuntime(containers);
        var logs = new ContainerLogsRuntime(containers);
        using var fixture = new Fixture(runtime, navigation, details, logs);
        await UntilAsync(() => Descendants(fixture.Host).OfType<Grid>().Any());
        Assert.IsNotNull(Find<Button>(fixture.Host, "BtnDashboardRunningContainers"));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDashboardStatsDetails_c1") is not null);
        foreach ((string id, NavigationPageKey key) in new[]
        {
            ("BtnDashboardRunningContainers", NavigationPageKey.Containers),
            ("BtnDashboardStoppedContainers", NavigationPageKey.Containers),
            ("BtnDashboardImages", NavigationPageKey.Images),
            ("BtnDashboardVolumes", NavigationPageKey.Volumes),
            ("BtnDashboardNetworks", NavigationPageKey.Networks),
        })
        {
            Invoke(Find<Button>(fixture.Host, id)!);
            Assert.AreEqual(key, navigation.Store.GetSnapshot().CurrentPageKey);
        }
        Assert.IsTrue(Descendants(fixture.Host).OfType<TextBlock>().Any(text => text.Text == "localized:LblDashboardRunningContainers.Text"));
        ListView list = Find<ListView>(fixture.Host, "LstDashboardStats")!;
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreSame(Application.Current.Resources["TableListViewItemStyle"], list.ItemContainerStyle);
        Assert.IsTrue(Descendants(list).OfType<TextBlock>().Any(text => text.Text == "12.5 %"));
        Assert.IsTrue(Descendants(list).OfType<TextBlock>().Any(text => text.Text == "1.0 KiB / 4.0 KiB"));
        Grid row = Descendants(list).OfType<Grid>().Single(grid => TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Row
            && TableLayoutBehavior.GetLayout(grid) is not null);
        Assert.AreSame(fixture.Layout, TableLayoutBehavior.GetLayout(row));
        Grid outer = (Grid)VisualTreeHelper.GetParent(row);
        Assert.AreEqual(new Thickness(8), outer.Padding);
        Assert.AreEqual(192, outer.ColumnDefinitions[1].Width.Value);
        Grid header = Descendants(fixture.Host).OfType<Grid>().Single(grid => TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Header
            && TableLayoutBehavior.GetLayout(grid) is not null);
        Assert.AreEqual(new Thickness(8, 4, 8, 4), ((Grid)VisualTreeHelper.GetParent(header)).Padding);
        Assert.AreEqual(5, header.ColumnDefinitions.Count);
        Assert.AreEqual(8, header.ColumnDefinitions[1].Width.Value);
        Assert.AreEqual("localized:SpltDashboardStatsNameCpu.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            AutomationProperties.GetName(Find<TableColumnSplitter>(fixture.Host, "SpltDashboardStatsNameCpu")!));
        Border[] surfaces = Descendants(fixture.Host).OfType<Border>()
            .Where(border => border.Style == Application.Current.Resources["WslContainersSurfaceStyle"]).ToArray();
        Assert.HasCount(2, surfaces);
        foreach (Border surface in surfaces)
            Assert.AreSame(Application.Current.Resources["LayerFillColorDefaultBrush"], surface.Background);

        Invoke(Find<Button>(fixture.Host, "BtnDashboardStatsDetails_c1")!);
        await UntilAsync(() => details.Store.GetSnapshot().Detail is not null);
        Assert.AreEqual(NavigationPageKey.Containers, navigation.Store.GetSnapshot().CurrentPageKey);
        Assert.AreEqual("c1", details.Store.GetSnapshot().SelectedId);
        navigation.NavigateTo(NavigationPageKey.Dashboard);
        Invoke(Find<Button>(fixture.Host, "BtnDashboardStatsLogs_c1")!);
        await UntilAsync(() => containers.GetContainerLogsCalls.Count == 1);
        Assert.AreEqual("c1", containers.GetContainerLogsCalls[0]);
        Assert.AreEqual(NavigationPageKey.Containers, navigation.Store.GetSnapshot().CurrentPageKey);
        fixture.Dispose();
        Assert.IsFalse(runtime.IsShuttingDown);
        Assert.IsFalse(logs.IsShuttingDown);
        await runtime.ShutdownAsync();
        await details.ShutdownAsync();
        await logs.ShutdownAsync();
    });

    [UITestMethod]
    public Task Refresh_LoadingThenSameIdentityUpdate_PreservesKeyedSourceAndDoesNotFlashEmpty() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeDashboardService { Snapshot = DashboardStateTests.Snapshot() };
        var runtime = new DashboardRuntime(service);
        await runtime.RefreshAsync();
        var containers = new FakeContainerManagementService();
        var details = new ContainerDetailsRuntime(containers);
        var logs = new ContainerLogsRuntime(containers);
        using var fixture = new Fixture(runtime, new(), details, logs);
        await UntilAsync(() => Descendants(fixture.Host).OfType<Grid>().Any());
        Assert.IsNotNull(Find<Button>(fixture.Host, "BtnRefreshDashboard"));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDashboardStatsDetails_c1") is not null);
        ListView list = Find<ListView>(fixture.Host, "LstDashboardStats")!;
        object source = list.ItemsSource;
        Button action = Find<Button>(fixture.Host, "BtnDashboardStatsDetails_c1")!;
        var gate = new TaskCompletionSource<DashboardSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GetSnapshotAsyncFunc = _ => gate.Task;
        Invoke(Find<Button>(fixture.Host, "BtnRefreshDashboard")!);
        await UntilAsync(() => service.GetSnapshotCallCount == 2 && !Find<Button>(fixture.Host, "BtnRefreshDashboard")!.IsEnabled);
        Assert.AreEqual(Visibility.Visible, Find<StackPanel>(fixture.Host, "PanelDashboardStatsLoading")!.Visibility);
        Assert.AreEqual(Visibility.Collapsed, Find<TextBlock>(fixture.Host, "TxtDashboardStatsEmptyState")!.Visibility);
        Assert.AreSame(source, list.ItemsSource);
        Assert.AreEqual(1, list.Items.Count);
        DashboardSnapshot updated = DashboardStateTests.Snapshot();
        updated.Stats.Value = new[] { updated.Stats.Value[0] with { Name = "renamed", CpuPercentage = 32.5 } };
        gate.SetResult(updated);
        await UntilAsync(() => Descendants(list).OfType<TextBlock>().Any(text => text.Text == "32.5 %"));
        Assert.IsTrue(Descendants(list).OfType<TextBlock>().Any(text => text.Text == "renamed"));
        Assert.AreSame(source, list.ItemsSource);
        Assert.AreSame(action, Find<Button>(fixture.Host, "BtnDashboardStatsDetails_c1"));
        Grid row = Descendants(list).OfType<Grid>().Single(grid => TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Row
            && TableLayoutBehavior.GetLayout(grid) is not null);
        Assert.AreEqual(new Thickness(8), ((Grid)VisualTreeHelper.GetParent(row)).Padding);
        await runtime.ShutdownAsync();
        await details.ShutdownAsync();
        await logs.ShutdownAsync();
    });

    [UITestMethod]
    public Task Page_LoadedAndDisposed_RefreshesSharedOwnerAndDetachesWithoutStoppingIt() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeDashboardService { Snapshot = DashboardStateTests.Snapshot() };
        var runtime = new DashboardRuntime(service);
        var containers = new FakeContainerManagementService();
        var details = new ContainerDetailsRuntime(containers);
        var logs = new ContainerLogsRuntime(containers);
        using var fixture = new Fixture(runtime, new(), details, logs, usePage: true);
        await UntilAsync(() => Descendants(fixture.Page!).OfType<Grid>().Any());
        Assert.IsNotNull(Find<Button>(fixture.Page!, "BtnRefreshDashboard"));
        await UntilAsync(() => service.GetSnapshotCallCount == 1 && Find<Button>(fixture.Page!, "BtnDashboardStatsDetails_c1") is not null);
        ProgressRing indicator = Find<ProgressRing>(fixture.Page!, "PrgDashboardRefreshing")!;
        fixture.Page!.Dispose();
        Assert.IsFalse(runtime.IsShuttingDown);
        var gate = new TaskCompletionSource<DashboardSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GetSnapshotAsyncFunc = _ => gate.Task;
        Task work = runtime.RefreshAsync();
        Assert.IsTrue(runtime.Store.GetSnapshot().IsRefreshing);
        await Task.Delay(30);
        Assert.IsFalse(indicator.IsActive);
        gate.SetResult(new());
        await work;
        Assert.AreEqual(2, service.GetSnapshotCallCount);
        await runtime.ShutdownAsync();
        await details.ShutdownAsync();
        await logs.ShutdownAsync();
    });

    [UITestMethod]
    public Task Render_PartialFailureThenRecovery_ShowsBothContainerErrorsAndSuccessfulEmptyState() => RunOnUIThreadAsync(async () =>
    {
        DashboardSnapshot snapshot = DashboardStateTests.Snapshot();
        snapshot.Containers.Exception = new InvalidOperationException("containers failed");
        snapshot.Stats.Exception = new InvalidOperationException("stats failed");
        var service = new FakeDashboardService { Snapshot = snapshot };
        var runtime = new DashboardRuntime(service);
        await runtime.RefreshAsync();
        var containers = new FakeContainerManagementService();
        var details = new ContainerDetailsRuntime(containers);
        var logs = new ContainerLogsRuntime(containers);
        using var fixture = new Fixture(runtime, new(), details, logs);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDashboardRunningContainers") is not null);
        foreach (string id in new[] { "BtnDashboardRunningContainers", "BtnDashboardStoppedContainers" })
        {
            TextBlock[] text = Descendants(Find<Button>(fixture.Host, id)!).OfType<TextBlock>().ToArray();
            Assert.IsTrue(text.Any(value => value.Text == "\u2014"));
            TextBlock error = text.Single(value => value.Text == "containers failed");
            Assert.AreEqual(Visibility.Visible, error.Visibility);
            Assert.AreSame(Application.Current.Resources["SystemFillColorCriticalBrush"], error.Foreground);
        }
        Assert.IsTrue(Descendants(Find<Button>(fixture.Host, "BtnDashboardImages")!).OfType<TextBlock>()
            .Any(text => text.Text == "1"));
        InfoBar statsError = Find<InfoBar>(fixture.Host, "InfoBarDashboardStatsError")!;
        Assert.IsTrue(statsError.IsOpen);
        Assert.AreEqual("stats failed", statsError.Message);
        Assert.AreEqual(Visibility.Collapsed, Find<TextBlock>(fixture.Host, "TxtDashboardStatsEmptyState")!.Visibility);
        service.Snapshot = new();
        await runtime.RefreshAsync();
        await UntilAsync(() => !statsError.IsOpen
            && Find<TextBlock>(fixture.Host, "TxtDashboardStatsEmptyState")?.Visibility == Visibility.Visible);
        foreach (string id in new[] { "BtnDashboardRunningContainers", "BtnDashboardStoppedContainers" })
        {
            TextBlock[] text = Descendants(Find<Button>(fixture.Host, id)!).OfType<TextBlock>().ToArray();
            Assert.IsTrue(text.Any(value => value.Text == "0"));
            Assert.IsFalse(text.Any(value => value.Text == "containers failed" && value.Visibility == Visibility.Visible));
        }
        await runtime.ShutdownAsync();
        await details.ShutdownAsync();
        await logs.ShutdownAsync();
    });

    [UITestMethod]
    public Task Invoke_ContainerOwnersAlreadyStopped_ObservesTerminalRejectionWithoutStartingWork() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeDashboardService { Snapshot = DashboardStateTests.Snapshot() };
        var runtime = new DashboardRuntime(service);
        await runtime.RefreshAsync();
        var containers = new FakeContainerManagementService();
        var details = new ContainerDetailsRuntime(containers);
        var logs = new ContainerLogsRuntime(containers);
        await details.ShutdownAsync();
        await logs.ShutdownAsync();
        var navigation = new NavigationSession();
        using var fixture = new Fixture(runtime, navigation, details, logs);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDashboardStatsDetails_c1") is not null);

        Invoke(Find<Button>(fixture.Host, "BtnDashboardStatsDetails_c1")!);
        Assert.AreEqual(NavigationPageKey.Containers, navigation.Store.GetSnapshot().CurrentPageKey);
        navigation.NavigateTo(NavigationPageKey.Dashboard);
        Invoke(Find<Button>(fixture.Host, "BtnDashboardStatsLogs_c1")!);
        Assert.AreEqual(NavigationPageKey.Containers, navigation.Store.GetSnapshot().CurrentPageKey);
        await Task.Delay(30);

        Assert.IsEmpty(containers.GetContainerDetailCalls);
        Assert.IsEmpty(containers.GetContainerLogsCalls);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Page_EmptyStats_FillsAvailableSpaceWithoutOverlappingTheVisibleHeader() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new DashboardRuntime(new FakeDashboardService { Snapshot = new() });
        var containers = new FakeContainerManagementService();
        var details = new ContainerDetailsRuntime(containers);
        var logs = new ContainerLogsRuntime(containers);
        using var fixture = new Fixture(runtime, new(), details, logs, usePage: true);
        try
        {
            await UntilAsync(() => Find<TextBlock>(fixture.Page!, "TxtDashboardStatsEmptyState")?.Visibility == Visibility.Visible);
            fixture.Page!.UpdateLayout();
            TextBlock empty = Find<TextBlock>(fixture.Page, "TxtDashboardStatsEmptyState")!;
            Grid header = Descendants(fixture.Page).OfType<Grid>()
                .Single(grid => TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Header && TableLayoutBehavior.GetLayout(grid) is not null);
            var headerContainer = (FrameworkElement)VisualTreeHelper.GetParent(header);
            double emptyTop = empty.TransformToVisual(fixture.Page).TransformPoint(new()).Y;
            double headerBottom = headerContainer.TransformToVisual(fixture.Page).TransformPoint(new()).Y + headerContainer.ActualHeight;
            Assert.AreEqual(Visibility.Visible, header.Visibility);
            Assert.IsGreaterThan(0, headerContainer.ActualHeight);
            Assert.IsGreaterThanOrEqualTo(headerBottom, emptyTop, "The empty message must be below the table header, not drawn over it.");
        }
        finally
        {
            await Task.WhenAll(runtime.ShutdownAsync(), details.ShutdownAsync(), logs.ShutdownAsync());
        }
    });

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);

    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private sealed class Fixture : IDisposable
    {
        private readonly ThemeResourceFixture _resources = new();
        private readonly Window _window;
        private bool _disposed;
        internal ReactorHostControl Host { get; } = new();
        internal TableColumnLayout Layout { get; } = TableColumnLayoutCatalog.Create(TableLayoutPreset.DashboardStats);
        internal DashboardScreenHost? Page { get; }

        internal Fixture(DashboardRuntime runtime, NavigationSession navigation,
            ContainerDetailsRuntime details, ContainerLogsRuntime logs, bool usePage = false)
        {
            if (usePage)
                Page = new DashboardScreenHost(runtime, navigation, details, logs, Layout, key => $"localized:{key}");
            else
                Host.Mount(new DashboardComponent(runtime, navigation, details, logs, Layout, key => $"localized:{key}"));
            _window = new Window { Content = Page is null ? Host : Page };
            _window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(1400, 900));
            _window.Activate();
            _window.AppWindow.Hide();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Host.Dispose();
            Page?.Dispose();
            _window.Close();
            _resources.Dispose();
        }
    }
}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.Navigation;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using WslContainersDesktop_App.Windows;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static Microsoft.UI.Reactor.Factories;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ShellComponentTests
{
    [UITestMethod]
    public Task Composition_AllRoutes_MountDistinctReactorHostsWithSharedOwnersAndDeferredPackageVersion() =>
        RunOnUIThreadAsync(async () =>
    {
        var navigation = new NavigationSession();
        var containers = new FakeContainerManagementService();
        var dashboard = new DashboardRuntime(new FakeDashboardService());
        var list = new ContainerListRuntime(containers);
        var details = new ContainerDetailsRuntime(containers);
        var logs = new ContainerLogsRuntime(containers);
        var shell = new ContainerShellRuntime(containers);
        var images = new ImagesRuntime(new FakeImageManagementService(), containers);
        var volumes = new VolumesRuntime(new FakeVolumeManagementService());
        var networks = new NetworksRuntime(new FakeNetworkManagementService());
        var settings = new SettingsRuntime(new FakeSettingsService());
        using ServiceProvider services = new ServiceCollection()
            .AddSingleton(new ApplicationWindowLifetime(() => Task.CompletedTask,
                (_, error) => Task.FromException(error), (_, error) => throw error))
            .AddSingleton(navigation).AddSingleton(dashboard).AddSingleton(list).AddSingleton(details)
            .AddSingleton(logs).AddSingleton(shell).AddKeyedSingleton<ContainerShellRuntime>("terminal", shell)
            .AddSingleton(images).AddSingleton(volumes)
            .AddSingleton(networks).AddSingleton(settings).AddSingleton<ContainerAuxiliaryWindowManager>()
            .BuildServiceProvider();
        var layouts = new Microsoft.UI.Xaml.ResourceDictionary();
        TableColumnLayoutCatalog.RegisterResources(layouts);
        int versionReads = 0;
        try
        {
            var component = WslContainersDesktop_App.App.CreateShellComponent(services, layouts, key => key, () =>
            {
                versionReads++;
                return "1.2.3.4";
            });
            Assert.AreEqual(0, versionReads);
            using var fixture = new ReactorComponentFixture(component);
            foreach ((NavigationPageKey key, Type type) in new[]
            {
                (NavigationPageKey.Dashboard, typeof(DashboardScreenHost)),
                (NavigationPageKey.Containers, typeof(ContainersScreenHost)),
                (NavigationPageKey.Images, typeof(ImagesScreenHost)),
                (NavigationPageKey.Volumes, typeof(VolumesScreenHost)),
                (NavigationPageKey.Networks, typeof(NetworksScreenHost)),
                (NavigationPageKey.Settings, typeof(SettingsScreenHost)),
            })
            {
                navigation.NavigateTo(key);
                await UntilAsync(() => Descendants(fixture.Host).Any(control => control.GetType() == type));
                Assert.HasCount(0, Descendants(fixture.Host).OfType<Microsoft.UI.Xaml.Controls.Page>().ToArray());
                var screen = (ContentControl)Descendants(fixture.Host).Single(control => control.GetType() == type);
                var content = (Microsoft.UI.Xaml.FrameworkElement)screen.Content;
                await UntilAsync(() => screen.ActualHeight > 0 && content.ActualHeight > 0);
                screen.UpdateLayout();
                Assert.AreEqual(screen.ActualWidth, content.ActualWidth, 0.5, $"{key} content must fill the native host width.");
                Assert.AreEqual(screen.ActualHeight, content.ActualHeight, 0.5, $"{key} content must fill the native host height.");
                if (key != NavigationPageKey.Settings) Assert.AreEqual(0, versionReads);
                Func<Task>? refresh = key switch
                {
                    NavigationPageKey.Containers => list.RefreshAsync,
                    NavigationPageKey.Images => images.RefreshAsync,
                    NavigationPageKey.Volumes => volumes.RefreshAsync,
                    NavigationPageKey.Networks => networks.RefreshAsync,
                    _ => null,
                };
                if (refresh is not null)
                {
                    await refresh();
                    await Task.Delay(60);
                    var host = (ContentControl)Descendants(fixture.Host).Single(control => control.GetType() == type);
                    Grid root = Descendants(host).OfType<Grid>()
                        .First(grid => grid.RowDefinitions.Count >= 3 && grid.ColumnDefinitions.Count == 1);
                    Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(24, 16, 24, 16), root.Padding, $"{key} after refresh");
                }
            }
            await UntilAsync(() => Descendants(fixture.Host).OfType<TextBlock>().Any(text => text.Text == "1.2.3.4"));
            Assert.AreEqual(1, versionReads);
            fixture.Dispose();
            Assert.IsFalse(dashboard.IsShuttingDown);
            Assert.IsFalse(list.IsShuttingDown);
            Assert.IsFalse(details.IsShuttingDown);
            Assert.IsFalse(logs.IsShuttingDown);
            Assert.IsFalse(shell.IsShuttingDown);
            Assert.IsFalse(images.IsShuttingDown);
            Assert.IsFalse(volumes.IsShuttingDown);
            Assert.IsFalse(networks.IsShuttingDown);
            Assert.IsFalse(settings.IsShuttingDown);
        }
        finally
        {
            await Task.WhenAll(dashboard.ShutdownAsync(), list.ShutdownAsync(), details.ShutdownAsync(),
                logs.ShutdownAsync(), shell.ShutdownAsync(), images.ShutdownAsync(), volumes.ShutdownAsync(),
                networks.ShutdownAsync(), settings.ShutdownAsync());
        }
    });

    [UITestMethod]
    public Task Routes_NativeInteropOwners_AreCreatedOnMountRetainedAcrossPaneChangesAndDisposedOnReplacement() =>
        RunOnUIThreadAsync(async () =>
    {
        var navigation = new NavigationSession();
        var hosts = new List<ProbeHost>();
        Dictionary<NavigationPageKey, Func<Element>> routes = Enum.GetValues<NavigationPageKey>().ToDictionary(key => key,
            key => (Func<Element>)(() => Component<ScreenHostComponent<ProbeHost>, ScreenHostProps<ProbeHost>>(new(() =>
            {
                var host = new ProbeHost(key);
                hosts.Add(host);
                return host;
            }))));
        Assert.HasCount(0, hosts);
        using var fixture = new ReactorComponentFixture(new ShellComponent(navigation, routes, key => key));
        await UntilAsync(() => hosts.Count == 1 && hosts[0].XamlRoot is not null);
        Assert.AreEqual(NavigationPageKey.Dashboard, hosts[0].Key);
        Assert.IsNotNull(hosts[0].XamlRoot);
        navigation.SetPaneOpen(false);
        await Task.Delay(60);
        Assert.HasCount(1, hosts);
        Assert.AreEqual(0, hosts[0].DisposeCount);
        navigation.NavigateTo(NavigationPageKey.Images);
        await UntilAsync(() => hosts.Count == 2 && hosts[0].DisposeCount == 1);
        Assert.AreEqual(NavigationPageKey.Images, hosts[1].Key);
        Assert.AreEqual(0, hosts[1].DisposeCount);
        fixture.Dispose();
        Assert.AreEqual(1, hosts[0].DisposeCount);
        Assert.AreEqual(1, hosts[1].DisposeCount);
    });

    [UITestMethod]
    public Task Selection_AllSixRoutes_PreservesLabelsIconsIdsAndTypedDeepNavigation() => RunOnUIThreadAsync(async () =>
    {
        var navigation = new NavigationSession();
        var mounted = new List<NavigationPageKey>();
        var disposed = new List<NavigationPageKey>();
        using var fixture = CreateFixture(navigation, mounted, disposed);
        await UntilAsync(() => Descendants(fixture.Host).OfType<NavigationView>().Any());
        NavigationView view = Descendants(fixture.Host).OfType<NavigationView>().Single();
        Assert.HasCount(6, view.MenuItems);
        Assert.IsFalse(view.IsSettingsVisible);
        Assert.IsFalse(view.IsPaneToggleButtonVisible);
        Assert.AreEqual(NavigationViewBackButtonVisible.Collapsed, view.IsBackButtonVisible);
        Assert.AreEqual(NavigationViewPaneDisplayMode.Auto, view.PaneDisplayMode);
        NavigationPageKey[] keys = Enum.GetValues<NavigationPageKey>();
        string[] glyphs = ["\uE80A", "\uE80F", "\uE8B1", "\uE8B7", "\uE774", "\uE713"];
        for (int index = 0; index < keys.Length; index++)
        {
            NavigationPageKey key = keys[index];
            var item = (NavigationViewItem)view.MenuItems[index];
            Assert.AreEqual($"NavItem{key}", AutomationProperties.GetAutomationId(item));
            Assert.AreEqual($"localized:NavItem{key}.Content", item.Content);
            Assert.IsInstanceOfType<FontIcon>(item.Icon);
            Assert.AreEqual(glyphs[index], ((FontIcon)item.Icon).Glyph);
            view.SelectedItem = item;
            await UntilAsync(() => navigation.Store.GetSnapshot().CurrentPageKey == key &&
                Descendants(fixture.Host).OfType<TextBlock>().Any(text => text.Text == $"screen:{key}"));
        }
        navigation.NavigateTo(NavigationPageKey.Containers);
        await UntilAsync(() => ReferenceEquals(view.SelectedItem, view.MenuItems[1]));
        Assert.AreEqual("screen:Containers", Descendants(view).OfType<TextBlock>()
            .Single(text => text.Text.StartsWith("screen:", StringComparison.Ordinal)).Text);
        Assert.HasCount(0, Descendants(view).OfType<Frame>().ToArray());
    });

    [UITestMethod]
    public Task PaneAndSameRouteChanges_KeepMountedScreenAndUnmountReleasesSubscriptions() => RunOnUIThreadAsync(async () =>
    {
        var navigation = new NavigationSession();
        var mounted = new List<NavigationPageKey>();
        var disposed = new List<NavigationPageKey>();
        using var fixture = CreateFixture(navigation, mounted, disposed);
        await UntilAsync(() => Descendants(fixture.Host).OfType<NavigationView>().Any());
        NavigationView view = Descendants(fixture.Host).OfType<NavigationView>().Single();
        await UntilAsync(() => mounted.Count == 1);
        TextBlock original = Descendants(view).OfType<TextBlock>().Single(text => text.Text == "screen:Dashboard");
        navigation.SetPaneOpen(false);
        await UntilAsync(() => !view.IsPaneOpen);
        navigation.SetPaneOpen(true);
        await UntilAsync(() => view.IsPaneOpen);
        view.IsPaneOpen = false;
        await UntilAsync(() => !navigation.Store.GetSnapshot().IsPaneOpen);
        navigation.NavigateTo(NavigationPageKey.Dashboard);
        await Task.Delay(60);
        Assert.HasCount(1, mounted);
        Assert.HasCount(0, disposed);
        Assert.AreSame(original, Descendants(view).OfType<TextBlock>().Single(text => text.Text == "screen:Dashboard"));
        navigation.NavigateTo(NavigationPageKey.Settings);
        await UntilAsync(() => mounted.Count == 2 && disposed.Count == 1);
        Assert.AreEqual(NavigationPageKey.Dashboard, disposed[0]);
        fixture.Dispose();
        Assert.HasCount(2, disposed);
        Assert.AreEqual(NavigationPageKey.Settings, disposed[1]);
        navigation.NavigateTo(NavigationPageKey.Images);
        navigation.SetPaneOpen(true);
        await Task.Delay(60);
        Assert.HasCount(2, mounted);
        Assert.HasCount(2, disposed);
    });

    private static ReactorComponentFixture CreateFixture(NavigationSession navigation,
        List<NavigationPageKey> mounted, List<NavigationPageKey> disposed) =>
        new(new ShellComponent(navigation,
            Enum.GetValues<NavigationPageKey>().ToDictionary(key => key,
                key => (Func<Element>)(() => Component<ProbeScreen, ProbeProps>(new(key, mounted, disposed)))),
            key => $"localized:{key}"));

    public sealed record ProbeProps(NavigationPageKey Key, List<NavigationPageKey> Mounted, List<NavigationPageKey> Disposed);

    public sealed class ProbeHost(NavigationPageKey key) : ContentControl, IDisposable
    {
        public NavigationPageKey Key { get; } = key;
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    public sealed class ProbeScreen : Component<ProbeProps>
    {
        public override Element Render()
        {
            ProbeProps props = Props;
            UseEffect(() =>
            {
                props.Mounted.Add(props.Key);
                return () => props.Disposed.Add(props.Key);
            }, this);
            return TextBlock($"screen:{props.Key}");
        }
    }
}

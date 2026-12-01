using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class NetworksComponentTests
{
    [UITestMethod]
    public Task Render_TypedRows_PreserveLocalizedControlsAndSystemAndInUseProtection() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeNetworkManagementService
        {
            DefaultNetworks = [Network("custom"), Network("default", true), Network("used", false, "web")],
        };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteNetwork_custom") is not null);
        Assert.AreEqual("localized:BtnDeleteNetwork.Content", Find<Button>(fixture.Host, "BtnDeleteNetwork_custom")!.Content);
        Assert.IsFalse(Find<Button>(fixture.Host, "BtnDeleteNetwork_default")!.IsEnabled);
        Assert.IsFalse(Find<Button>(fixture.Host, "BtnDeleteNetwork_used")!.IsEnabled);
        TextBox input = Find<TextBox>(fixture.Host, "TxtNewNetworkName")!;
        Assert.AreEqual("localized:TxtNewNetworkName.Header", input.Header);
        Assert.AreEqual("localized:TxtNewNetworkName.PlaceholderText", input.PlaceholderText);
        ListView list = Find<ListView>(fixture.Host, "LstNetworks")!;
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreEqual(3, list.Items.Count);
        service.DefaultNetworks = [Network("custom", true), Network("used", false, "web")];
        await runtime.RefreshAsync();
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteNetwork_custom") is { IsEnabled: false });
        Assert.AreSame(list, Find<ListView>(fixture.Host, "LstNetworks"));
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Create_ImmediateInputThenInvoke_UsesVisibleTrimmedValueAndBusyState() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeNetworkManagementService { CreateGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new NetworksRuntime(service);
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false));
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtNewNetworkName") is not null);
        TextBox input = Find<TextBox>(fixture.Host, "TxtNewNetworkName")!;
        Button create = Find<Button>(fixture.Host, "BtnCreateNetwork")!;
        input.Text = "  custom  ";
        input.Text = "different";
        input.Text = "  custom  ";
        Invoke(create);
        await UntilAsync(() => service.CreateCalls.Count == 1 && !create.IsEnabled && !input.IsEnabled);
        Assert.AreEqual("custom", service.CreateCalls[0]);
        service.CreateGate.SetResult(true);
        await UntilAsync(() => create.IsEnabled && input.Text == "" && Find<ListView>(fixture.Host, "LstNetworks")?.Items.Count == 1);
        Assert.AreEqual("Network created.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.AreSame(input, Find<TextBox>(fixture.Host, "TxtNewNetworkName"));
        fixture.Dispose();
        NetworksState detached = runtime.Store.GetSnapshot();
        input.Text = "detached";
        Assert.AreSame(detached, runtime.Store.GetSnapshot());
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Delete_ConfirmationCancelThenAccept_DispatchesStableIdentityOnlyAfterAcceptance() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeNetworkManagementService { DefaultNetworks = [Network("custom")] };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        bool accept = false;
        var confirmations = new List<string>();
        using var fixture = new Fixture(runtime, name =>
        {
            confirmations.Add(name);
            return Task.FromResult(accept);
        });
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteNetwork_custom") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnDeleteNetwork_custom")!);
        await UntilAsync(() => confirmations.Count == 1);
        Assert.IsEmpty(service.DeleteCalls);
        accept = true;
        Invoke(Find<Button>(fixture.Host, "BtnDeleteNetwork_custom")!);
        await UntilAsync(() => service.DeleteCalls.Count == 1 && runtime.Store.GetSnapshot().IsEmpty);
        Assert.AreEqual("custom", service.DeleteCalls[0]);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Page_NativeConfirmation_CloseCancelsWithCloseDefault() => TestNativeConfirmationAsync(accept: false);

    [UITestMethod]
    public Task Page_NativeConfirmation_PrimaryDeletesWithCloseDefault() => TestNativeConfirmationAsync(accept: true);

    private static Task TestNativeConfirmationAsync(bool accept) => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeNetworkManagementService { DefaultNetworks = [Network("custom")] };
        var runtime = new NetworksRuntime(service);
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false), usePage: true);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteNetwork_custom") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnDeleteNetwork_custom")!);
        await UntilAsync(() => FindDialog(fixture.Page!) is not null);
        ContentDialog dialog = FindDialog(fixture.Page!)!;
        Assert.AreEqual(ContentDialogButton.Close, dialog.DefaultButton);
        Assert.AreEqual("localized:DeleteNetworkConfirmationDialog_Title", dialog.Title);
        string buttonName = accept ? "PrimaryButton" : "CloseButton";
        await UntilAsync(() => Descendants(dialog).OfType<Button>().Any(button => button.Name == buttonName && button.IsEnabled));
        Invoke(Descendants(dialog).OfType<Button>().Single(button => button.Name == buttonName));
        if (accept)
            await UntilAsync(() => service.DeleteCalls.Count == 1 && runtime.Store.GetSnapshot().IsEmpty);
        else
        {
            await UntilAsync(() => FindDialog(fixture.Page!) is null);
            Assert.IsEmpty(service.DeleteCalls);
        }
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Page_DisposeDuringConfirmation_DismissesWithoutDeletingOrStoppingSharedRuntime() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeNetworkManagementService { DefaultNetworks = [Network("custom")] };
        var runtime = new NetworksRuntime(service);
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false), usePage: true);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteNetwork_custom") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnDeleteNetwork_custom")!);
        await UntilAsync(() => FindDialog(fixture.Page!) is not null);
        fixture.Page!.Dispose();
        await UntilAsync(() => FindDialog(fixture.Page) is null);
        Assert.IsEmpty(service.DeleteCalls);
        Assert.IsFalse(runtime.IsShuttingDown);
        await runtime.RefreshAsync();
        Assert.HasCount(1, runtime.Store.GetSnapshot().Networks);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Render_MaterialAndNativeTable_PreserveSixFieldsSystemInfoAndSplitterNames() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeNetworkManagementService
        {
            DefaultNetworks = [Network("default", true), Network("unknown", true) with { CreatedAt = DateTimeOffset.MinValue }],
        };
        var runtime = new NetworksRuntime(service);
        await runtime.RefreshAsync();
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteNetwork_default") is not null);
        ListView list = Find<ListView>(fixture.Host, "LstNetworks")!;
        foreach (string value in new[] { "default", "bridge", DateTimeOffset.UnixEpoch.ToString("u"), "0", "System", "Unused", "Unknown" })
            Assert.IsTrue(Descendants(list).OfType<TextBlock>().Any(text => text.Text == value), value);
        Border[] surfaces = Descendants(fixture.Host).OfType<Border>()
            .Where(border => border.Style == Application.Current.Resources["WslContainersSurfaceStyle"]).ToArray();
        Assert.HasCount(3, surfaces);
        foreach (Border surface in surfaces)
            Assert.AreSame(Application.Current.Resources["LayerFillColorDefaultBrush"], surface.Background);
        Assert.IsTrue(Descendants(fixture.Host).OfType<Grid>().Any(grid =>
            grid.ColumnDefinitions.Count == 3 && grid.ColumnDefinitions[0].Width.Value == 4));
        Assert.AreSame(Application.Current.Resources["TableListViewItemStyle"], list.ItemContainerStyle);
        Assert.IsTrue(Find<InfoBar>(fixture.Host, "InfoBarNoUserNetworks")!.IsOpen);
        Assert.AreEqual("localized:InfoBarNoUserNetworks.Message", Find<InfoBar>(fixture.Host, "InfoBarNoUserNetworks")!.Message);
        TableColumnSplitter splitter = Find<TableColumnSplitter>(fixture.Host, "SpltNetworksTypeUsage")!;
        Assert.AreEqual("localized:SpltNetworksTypeUsage.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            AutomationProperties.GetName(splitter));
        Assert.AreEqual(VerticalAlignment.Bottom, Find<ProgressRing>(fixture.Host, "PrgCreateNetwork")!.VerticalAlignment);
        Border empty = Find<Border>(fixture.Host, "BorderNetworksEmptyState")!;
        Assert.AreSame(Application.Current.Resources["LayerFillColorDefaultBrush"], empty.Background);
        Assert.AreEqual(Visibility.Collapsed, empty.Visibility);
        service.DefaultNetworks = [];
        await runtime.RefreshAsync();
        await UntilAsync(() => empty.Visibility == Visibility.Visible);
        Assert.IsFalse(Find<InfoBar>(fixture.Host, "InfoBarNoUserNetworks")!.IsOpen);
        Assert.AreEqual("localized:TxtNetworksEmptyState.Text", Find<TextBlock>(fixture.Host, "TxtNetworksEmptyState")!.Text);
        await runtime.ShutdownAsync();
    });

    private static ContentDialog? FindDialog(NetworksScreenHost page) =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot)
            .Select(popup => Find<ContentDialog>(popup.Child, "DeleteNetworkConfirmationDialog"))
            .FirstOrDefault(dialog => dialog is not null);

    private static ContainerNetworkResource Network(string name, bool system = false, params string[] references) =>
        new(name, "bridge", DateTimeOffset.UnixEpoch, references, system);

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
        internal NetworksScreenHost? Page { get; }
        internal Fixture(NetworksRuntime runtime, Func<string, Task<bool>> confirm, bool usePage = false)
        {
            TableColumnLayout layout = TableColumnLayoutCatalog.Create(TableLayoutPreset.Networks);
            if (usePage)
            {
                Page = new NetworksScreenHost(runtime, layout, key => $"localized:{key}");
                Host = (ReactorHostControl)Page.Content;
            }
            else
                Host.Mount(new NetworksComponent(runtime, layout, key => $"localized:{key}", confirm));
            _window = new Window { Content = Page is null ? Host : Page };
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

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
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Tables;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class VolumesComponentTests
{
    [UITestMethod]
    public Task Render_TypedRows_KeepLocalizedControlsIdentityAndInUseGuard() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeVolumeManagementService
        {
            DefaultVolumes = [Volume("data"), Volume("used", "web")],
        };
        var runtime = new VolumesRuntime(service);
        await runtime.RefreshAsync();
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteVolume_data") is not null);
        Assert.AreEqual("localized:BtnDeleteVolume.Content", Find<Button>(fixture.Host, "BtnDeleteVolume_data")!.Content);
        Assert.IsFalse(Find<Button>(fixture.Host, "BtnDeleteVolume_used")!.IsEnabled);
        TextBox input = Find<TextBox>(fixture.Host, "TxtNewVolumeName")!;
        Assert.AreEqual("localized:TxtNewVolumeName.Header", input.Header);
        Assert.AreEqual("localized:TxtNewVolumeName.PlaceholderText", input.PlaceholderText);
        ListView list = Find<ListView>(fixture.Host, "LstVolumes")!;
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreEqual(2, list.Items.Count);
        service.DefaultVolumes = [Volume("data", "worker"), Volume("used", "web")];
        await runtime.RefreshAsync();
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteVolume_data") is { IsEnabled: false });
        Assert.AreSame(list, Find<ListView>(fixture.Host, "LstVolumes"));
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Create_ImmediateInputThenInvoke_UsesVisibleTrimmedValueAndBusyState() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeVolumeManagementService { CreateGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new VolumesRuntime(service);
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false));
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtNewVolumeName") is not null);
        TextBox input = Find<TextBox>(fixture.Host, "TxtNewVolumeName")!;
        Button create = Find<Button>(fixture.Host, "BtnCreateVolume")!;
        input.Text = "  data  ";
        input.Text = "different";
        input.Text = "  data  ";
        Invoke(create);
        await UntilAsync(() => service.CreateCalls.Count == 1 && !create.IsEnabled && !input.IsEnabled);
        Assert.AreEqual("data", service.CreateCalls[0]);
        service.CreateGate.SetResult(true);
        await UntilAsync(() => create.IsEnabled && input.Text == "" && Find<ListView>(fixture.Host, "LstVolumes")?.Items.Count == 1,
            () => $"input='{input.Text}', enabled={create.IsEnabled}, rows={Find<ListView>(fixture.Host, "LstVolumes")?.Items.Count}, state={runtime.Store.GetSnapshot()}");
        Assert.AreEqual("Volume created.", runtime.Store.GetSnapshot().StatusMessage);
        Assert.AreSame(input, Find<TextBox>(fixture.Host, "TxtNewVolumeName"));
        fixture.Dispose();
        VolumesState detached = runtime.Store.GetSnapshot();
        input.Text = "detached";
        Assert.AreSame(detached, runtime.Store.GetSnapshot());
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Delete_ConfirmationCancelThenAccept_DispatchesStableIdentityOnlyAfterAcceptance() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeVolumeManagementService { DefaultVolumes = [Volume("data")] };
        var runtime = new VolumesRuntime(service);
        await runtime.RefreshAsync();
        bool accept = false;
        var confirmations = new List<string>();
        using var fixture = new Fixture(runtime, name =>
        {
            confirmations.Add(name);
            return Task.FromResult(accept);
        });
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteVolume_data") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnDeleteVolume_data")!);
        await UntilAsync(() => confirmations.Count == 1);
        Assert.IsEmpty(service.DeleteCalls);
        accept = true;
        Invoke(Find<Button>(fixture.Host, "BtnDeleteVolume_data")!);
        await UntilAsync(() => service.DeleteCalls.Count == 1 && runtime.Store.GetSnapshot().IsEmpty);
        Assert.AreEqual("data", service.DeleteCalls[0]);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Page_NativeConfirmation_CloseCancelsWithCloseDefault() => TestNativeConfirmationAsync(accept: false);

    [UITestMethod]
    public Task Page_NativeConfirmation_PrimaryDeletesWithCloseDefault() => TestNativeConfirmationAsync(accept: true);

    private static Task TestNativeConfirmationAsync(bool accept) => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeVolumeManagementService { DefaultVolumes = [Volume("data")] };
        var runtime = new VolumesRuntime(service);
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false), usePage: true);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteVolume_data") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnDeleteVolume_data")!);
        await UntilAsync(() => FindDialog(fixture.Page!) is not null);
        ContentDialog dialog = FindDialog(fixture.Page!)!;
        Assert.AreEqual(ContentDialogButton.Close, dialog.DefaultButton);
        Assert.AreEqual("localized:DeleteVolumeConfirmationDialog_Title", dialog.Title);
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
        var service = new FakeVolumeManagementService { DefaultVolumes = [Volume("data")] };
        var runtime = new VolumesRuntime(service);
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false), usePage: true);
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteVolume_data") is not null);
        Invoke(Find<Button>(fixture.Host, "BtnDeleteVolume_data")!);
        await UntilAsync(() => FindDialog(fixture.Page!) is not null);
        fixture.Page!.Dispose();
        await UntilAsync(() => FindDialog(fixture.Page) is null);
        Assert.IsEmpty(service.DeleteCalls);
        Assert.IsFalse(runtime.IsShuttingDown);
        await runtime.RefreshAsync();
        Assert.HasCount(1, runtime.Store.GetSnapshot().Volumes);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Render_MaterialAndNativeTable_PreserveSurfacePaddingFieldsAndSplitterNames() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new VolumesRuntime(new FakeVolumeManagementService { DefaultVolumes = [Volume("data")] });
        await runtime.RefreshAsync();
        using var fixture = new Fixture(runtime, _ => Task.FromResult(false));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnDeleteVolume_data") is not null);
        var surfaces = Descendants(fixture.Host).OfType<Border>()
            .Where(border => border.Style == Application.Current.Resources["WslContainersSurfaceStyle"]).ToArray();
        Assert.HasCount(2, surfaces);
        foreach (Border surface in surfaces)
            Assert.AreSame(Application.Current.Resources["LayerFillColorDefaultBrush"], surface.Background);
        Assert.IsTrue(Descendants(fixture.Host).OfType<Grid>().Any(grid =>
            grid.ColumnDefinitions.Count == 3 && grid.ColumnDefinitions[0].Width.Value == 4));
        ListView list = Find<ListView>(fixture.Host, "LstVolumes")!;
        Assert.AreSame(Application.Current.Resources["TableListViewItemStyle"], list.ItemContainerStyle);
        foreach (string value in new[] { "data", "guest", DateTimeOffset.UnixEpoch.ToString(), "Unused" })
            Assert.IsTrue(Descendants(list).OfType<TextBlock>().Any(text => text.Text == value));
        TableColumnSplitter splitter = Find<TableColumnSplitter>(fixture.Host, "SpltVolumesNameDriver")!;
        Assert.AreEqual("localized:SpltVolumesNameDriver.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            AutomationProperties.GetName(splitter));
        Assert.AreEqual(VerticalAlignment.Bottom, Find<ProgressRing>(fixture.Host, "PrgCreateVolume")!.VerticalAlignment);
        await runtime.ShutdownAsync();
    });

    private static ContentDialog? FindDialog(VolumesScreenHost page) =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot)
            .Select(popup => Find<ContentDialog>(popup.Child, "DeleteVolumeConfirmationDialog"))
            .FirstOrDefault(dialog => dialog is not null);

    private static ContainerVolume Volume(string name, params string[] references) =>
        new(name, "guest", DateTimeOffset.UnixEpoch, references);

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
        internal VolumesScreenHost? Page { get; }
        internal Fixture(VolumesRuntime runtime, Func<string, Task<bool>> confirm, bool usePage = false)
        {
            TableColumnLayout layout = TableColumnLayoutCatalog.Create(TableLayoutPreset.Volumes);
            if (usePage)
            {
                Page = new VolumesScreenHost(runtime, layout, key => $"localized:{key}");
                Host = (ReactorHostControl)Page.Content;
            }
            else
                Host.Mount(new VolumesComponent(runtime, layout, key => $"localized:{key}", confirm));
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

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.State;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ContainerDetailsComponentTests
{
    [UITestMethod]
    public Task Render_AcceptedDetail_PreservesNativeFieldsAccentSurfaceAndCloseKeepsData() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new ContainerDetailsRuntime(new FakeContainerManagementService
        {
            ContainerDetail = ContainerDetailsStateTests.Detail(),
        });
        await runtime.OpenAsync("a");
        using var fixture = ReactorComponentFixture.Create<ContainerDetailsComponent, ContainerDetailsProps>(new(runtime, key => $"localized:{key}"));
        await UntilAsync(() => Find<ListView>(fixture.Host, "LstContainerDetails")?.Items.Count == 18);
        ListView list = Find<ListView>(fixture.Host, "LstContainerDetails")!;
        await UntilAsync(() => Descendants(list).OfType<TextBlock>().Any(text => text.Text == "Name: alpha"));
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreEqual(180d, list.Height);
        Assert.AreEqual("localized:TxtDetailPanelTitle.Text", Find<TextBlock>(fixture.Host, "TxtDetailPanelTitle")!.Text);
        Border surface = Find<Border>(fixture.Host, "BrdDetailPanel")!;
        Assert.AreSame(Application.Current.Resources["WslContainersAccentStrokeColorBrush"], surface.BorderBrush);
        Assert.AreSame(Application.Current.Resources["LayerFillColorDefaultBrush"], surface.Background);
        Button close = Find<Button>(fixture.Host, "BtnCloseDetails")!;
        Assert.AreEqual("localized:BtnCloseDetails.Content", close.Content);
        var accepted = runtime.Store.GetSnapshot().Detail;
        ((IInvokeProvider)new ButtonAutomationPeer(close).GetPattern(PatternInterface.Invoke)).Invoke();
        await UntilAsync(() => surface.Visibility == Visibility.Collapsed);
        Assert.AreSame(accepted, runtime.Store.GetSnapshot().Detail);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Render_RequestFailure_UpdatesErrorAndHostDisposalDoesNotRetireSharedRuntime() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService { GetContainerDetailException = new InvalidOperationException("detail failed") };
        var runtime = new ContainerDetailsRuntime(service);
        using var fixture = ReactorComponentFixture.Create<ContainerDetailsComponent, ContainerDetailsProps>(new(runtime, key => key));
        await runtime.OpenAsync("a");
        await UntilAsync(() => Find<InfoBar>(fixture.Host, "InfoBarDetailError")?.IsOpen == true);
        Assert.AreEqual("detail failed", Find<InfoBar>(fixture.Host, "InfoBarDetailError")!.Message);
        Assert.AreEqual(Visibility.Visible, Find<Border>(fixture.Host, "BrdDetailPanel")!.Visibility);
        fixture.Dispose();
        Assert.IsFalse(runtime.IsShuttingDown);
        service.GetContainerDetailException = null;
        service.ContainerDetail = ContainerDetailsStateTests.Detail("b");
        await runtime.OpenAsync("b");
        Assert.AreEqual("b", runtime.Store.GetSnapshot().Detail!.Id);
        await runtime.ShutdownAsync();
    });

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);
}

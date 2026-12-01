using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ContainerLogsComponentTests
{
    [UITestMethod]
    public Task Render_TwoHosts_SharesPauseOutputAndVisibilityWithoutClosingRuntimeOnPopoutClose() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new ContainerLogsRuntime(new FakeContainerManagementService());
        runtime.Store.Dispatch(new ContainerLogsAction.Opening("a"));
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["one", "two"]));
        int opened = 0, closed = 0;
        using var inline = ReactorComponentFixture.Create<ContainerLogsComponent, ContainerLogsProps>(new(runtime, key => $"localized:{key}",
            runtime.CloseAsync, () => opened++));
        using var popout = ReactorComponentFixture.Create<ContainerLogsComponent, ContainerLogsProps>(new(runtime, key => $"localized:{key}",
            () => { closed++; return Task.CompletedTask; }));
        await UntilAsync(() => Find<ListView>(inline.Host, "LstLogs")?.Items.Count == 2 &&
            Find<ListView>(popout.Host, "LogsWindow_LstLogs")?.Items.Count == 2);
        ListView list = Find<ListView>(inline.Host, "LstLogs")!;
        await UntilAsync(() => list.ItemsPanelRoot is ItemsStackPanel);
        Assert.AreEqual(ItemsUpdatingScrollMode.KeepLastItemInView, ((ItemsStackPanel)list.ItemsPanelRoot).ItemsUpdatingScrollMode);
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreEqual(ScrollBarVisibility.Auto, ScrollViewer.GetHorizontalScrollBarVisibility(list));
        Assert.AreEqual("localized:BtnPauseLogs.Content", Find<Button>(inline.Host, "BtnPauseLogs")!.Content);
        Invoke(Find<Button>(inline.Host, "BtnPauseLogs")!);
        await UntilAsync(() => Find<Button>(popout.Host, "LogsWindow_BtnResumeLogs")?.Visibility == Visibility.Visible);
        Assert.IsTrue(runtime.Store.GetSnapshot().IsPaused);
        Invoke(Find<Button>(popout.Host, "LogsWindow_BtnResumeLogs")!);
        await UntilAsync(() => !runtime.Store.GetSnapshot().IsPaused);
        Invoke(Find<Button>(inline.Host, "BtnOpenLogsWindow")!);
        Assert.AreEqual(1, opened);
        await runtime.HideAsync();
        await UntilAsync(() => Find<Border>(inline.Host, "BrdLogPanel")?.Visibility == Visibility.Collapsed);
        Assert.AreEqual(Visibility.Visible, Find<ListView>(popout.Host, "LogsWindow_LstLogs")!.Visibility);
        Invoke(Find<Button>(popout.Host, "LogsWindow_BtnCloseLogs")!);
        Assert.AreEqual(1, closed);
        Assert.IsFalse(runtime.IsShuttingDown);
        Assert.HasCount(2, runtime.Store.GetSnapshot().Lines);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Clear_VisibleErrorAndOutput_RetainsListAndErrorWhileShowingLocalizedEmptyState() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new ContainerLogsRuntime(new FakeContainerManagementService());
        runtime.Store.Dispatch(new ContainerLogsAction.Opening("a"));
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["old"]));
        runtime.Store.Dispatch(new ContainerLogsAction.StatusChanged("reader failed", true));
        using var fixture = ReactorComponentFixture.Create<ContainerLogsComponent, ContainerLogsProps>(new(runtime, key => $"localized:{key}",
            runtime.CloseAsync, () => { }));
        await UntilAsync(() => Find<ListView>(fixture.Host, "LstLogs")?.Items.Count == 1);
        ListView list = Find<ListView>(fixture.Host, "LstLogs")!;
        Assert.IsTrue(Find<InfoBar>(fixture.Host, "InfoBarLogError")!.IsOpen);
        Assert.AreEqual("reader failed", Find<InfoBar>(fixture.Host, "InfoBarLogError")!.Message);
        Assert.AreEqual(Visibility.Collapsed, Find<TextBlock>(fixture.Host, "TxtLogStatus")!.Visibility);
        Invoke(Find<Button>(fixture.Host, "BtnClearLogs")!);
        await UntilAsync(() => Find<TextBlock>(fixture.Host, "TxtLogEmptyState")?.Visibility == Visibility.Visible);
        Assert.AreSame(list, Find<ListView>(fixture.Host, "LstLogs"));
        Assert.AreEqual("localized:TxtLogEmptyState.Text", Find<TextBlock>(fixture.Host, "TxtLogEmptyState")!.Text);
        Assert.IsTrue(Find<InfoBar>(fixture.Host, "InfoBarLogError")!.IsOpen);
        fixture.Dispose();
        Assert.IsFalse(runtime.IsShuttingDown);
        await runtime.ShutdownAsync();
    });

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);
    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
}

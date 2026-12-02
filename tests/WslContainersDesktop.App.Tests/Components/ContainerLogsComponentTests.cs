using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.Dispatching;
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
    public Task Search_NativeEditDuringLiveRender_PublishesBeforeAnotherRenderCanRestoreOldText() => RunOnUIThreadAsync(async () =>
    {
        var dispatcher = new HoldingSearchDispatcher();
        var runtime = new ContainerLogsRuntime(new FakeContainerManagementService(), dispatcher);
        runtime.Store.Dispatch(new ContainerLogsAction.Opening("a"));
        using var fixture = ReactorComponentFixture.Create<ContainerLogsComponent, ContainerLogsProps>(
            new(runtime, key => key, runtime.CloseAsync, () => { }));
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtLogSearch") is not null);
        TextBox search = Find<TextBox>(fixture.Host, "TxtLogSearch")!;
        search.Text = "err";
        Assert.AreEqual("err", runtime.Store.GetSnapshot().SearchText);
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["live output"]));
        await UntilAsync(() => Find<ListView>(fixture.Host, "LstLogs")?.Items.Count == 0);
        Assert.AreEqual("err", search.Text);
        dispatcher.Release();
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task SearchAndCopy_TwoHosts_SharesFilterAndCopiesOnlyDisplayedSnapshotWithVisibleFailure() => RunOnUIThreadAsync(async () =>
    {
        var runtime = new ContainerLogsRuntime(new FakeContainerManagementService());
        runtime.Store.Dispatch(new ContainerLogsAction.Opening("a"));
        runtime.Store.Dispatch(new ContainerLogsAction.Appended(["ERROR one", "ok", "error two"]));
        string? copied = null;
        using var inline = ReactorComponentFixture.Create<ContainerLogsComponent, ContainerLogsProps>(
            new(runtime, key => $"localized:{key}", runtime.CloseAsync, () => { }, text => copied = text));
        using var popout = ReactorComponentFixture.Create<ContainerLogsComponent, ContainerLogsProps>(
            new(runtime, key => $"localized:{key}", () => Task.CompletedTask,
                WriteClipboard: _ => throw new InvalidOperationException("clipboard busy")));
        await UntilAsync(() => Find<TextBox>(inline.Host, "TxtLogSearch") is not null);
        TextBox search = Find<TextBox>(inline.Host, "TxtLogSearch")!;
        Assert.AreEqual("localized:LogSearchHeader", search.Header);
        Assert.AreEqual("localized:LogSearchHeader", AutomationProperties.GetName(search));
        search.Text = "ERROR";
        await UntilAsync(() => Find<ListView>(popout.Host, "LogsWindow_LstLogs")?.Items.Count == 2 &&
            Find<TextBox>(popout.Host, "LogsWindow_TxtLogSearch")?.Text == "ERROR");
        ListView list = Find<ListView>(inline.Host, "LstLogs")!;
        Invoke(Find<Button>(inline.Host, "BtnCopyLogs")!);
        await UntilAsync(() => copied is not null);
        Assert.AreEqual($"ERROR one{Environment.NewLine}error two", copied);
        Assert.AreEqual("localized:LogCopyDisplayed", Find<Button>(inline.Host, "BtnCopyLogs")!.Content);
        Invoke(Find<Button>(popout.Host, "LogsWindow_BtnCopyLogs")!);
        await UntilAsync(() => Find<InfoBar>(inline.Host, "InfoBarLogCopy")?.Severity == InfoBarSeverity.Error);
        Assert.AreEqual("localized:LogCopyFailed clipboard busy", Find<InfoBar>(inline.Host, "InfoBarLogCopy")!.Message);
        search.Text = "missing";
        await UntilAsync(() => !Find<Button>(popout.Host, "LogsWindow_BtnCopyLogs")!.IsEnabled);
        Assert.AreEqual("localized:LogSearchNoMatches", Find<TextBlock>(inline.Host, "TxtLogEmptyState")!.Text);
        Assert.AreEqual(Visibility.Visible, Find<TextBlock>(inline.Host, "TxtLogEmptyState")!.Visibility);
        search.Text = "";
        await UntilAsync(() => list.Items.Count == 3);
        Assert.AreSame(list, Find<ListView>(inline.Host, "LstLogs"));
        Assert.HasCount(3, runtime.Store.GetSnapshot().Lines);
        await runtime.ShutdownAsync();
    });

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

    private sealed class HoldingSearchDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _pending = new();
        public void Invoke(Action action) => _pending.Enqueue(action);
        public void Release()
        {
            while (_pending.TryDequeue(out Action? action)) action();
        }
    }
}

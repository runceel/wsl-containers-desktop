using System.Collections.Specialized;
using System.Collections.Immutable;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop.Domain;
using WslContainersDesktop_App.Components;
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
public sealed class ContainersComponentTests
{
    public TestContext TestContext { get; set; } = null!;

    [UITestMethod]
    public Task Page_SimpleTail_SendAndAsyncOutput_FollowWithoutMovingEditor() => RunOnUIThreadAsync(async () =>
    {
        var port = new FakeContainerExecSession();
        var service = new FakeContainerManagementService { DefaultContainers = new[] { Row(ContainerState.Running) }, ExecSession = port };
        await using var sessions = new Sessions(service, shellCapacity: 200);
        await sessions.Shell.OpenAsync("a");
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(
            Enumerable.Range(0, 200).Select(index => $"earlier {index}").ToImmutableArray()));
        using var fixture = new PageFixture(sessions, EnglishResources(), showWithoutActivation: true);
        await UntilAsync(() => Find<ListView>(fixture.Page, "LstShellOutput") is { ActualHeight: > 0 });
        fixture.ResizeDips(820, 600);
        await Task.Delay(80);
        ListView list = Find<ListView>(fixture.Page, "LstShellOutput")!;
        await UntilAsync(() => Descendants(list).OfType<ScrollViewer>().Any(view => view.ScrollableHeight > 0));
        ScrollViewer scroll = Descendants(list).OfType<ScrollViewer>().First();
        TextBox editor = Find<TextBox>(fixture.Page, "TxtShellCommand")!;
        double editorY = editor.TransformToVisual(fixture.Surface).TransformPoint(default).Y;
        sessions.Shell.Store.Dispatch(new ContainerShellAction.InputChanged("pwd"));
        await sessions.Shell.SendAsync();
        await UntilAsync(() => scroll.VerticalOffset > 0 && AtTail(scroll),
            () => $"After send: offset={scroll.VerticalOffset}, maximum={scroll.ScrollableHeight}");
        for (int index = 0; index < 3; index++)
        {
            string text = $"asynchronous output {index}";
            await port.Output.Writer.WriteAsync(text);
            await UntilAsync(() => sessions.Shell.Store.GetSnapshot().Output[^1].Text == text && AtTail(scroll));
        }
        Assert.AreEqual(editorY, editor.TransformToVisual(fixture.Surface).TransformPoint(default).Y);
        Assert.IsLessThanOrEqualTo(fixture.Surface.ActualHeight,
            editorY + editor.ActualHeight, "The editor remains inside the viewport.");
        Assert.HasCount(200, sessions.Shell.Store.GetSnapshot().Output);
        await UntilAsync(() =>
        {
            if (list.ContainerFromIndex(list.Items.Count - 1) is not FrameworkElement row) return false;
            double top = row.TransformToVisual(scroll).TransformPoint(default).Y;
            return top >= -1 && top + row.ActualHeight <= scroll.ViewportHeight + 1;
        });
        await Task.Delay(80);
        TestContext.WriteLine($"Followed send/output: offset={scroll.VerticalOffset}, maximum={scroll.ScrollableHeight}; editorY={editorY}.");
        if (Environment.GetEnvironmentVariable("HAKONEXA_LAYOUT_EVIDENCE_DIRECTORY") is string directory)
            await fixture.CaptureAsync(System.IO.Path.Combine(directory, "shell-tail-following.png"));
    });

    [UITestMethod]
    public Task Page_SimpleTail_ReadEarlier_PausesUntilLatestOrAnotherValidSend() => RunOnUIThreadAsync(async () =>
    {
        var port = new FakeContainerExecSession();
        var service = new FakeContainerManagementService { DefaultContainers = new[] { Row(ContainerState.Running) }, ExecSession = port };
        await using var sessions = new Sessions(service);
        await sessions.Shell.OpenAsync("a");
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(
            Enumerable.Range(0, 200).Select(index => $"earlier {index}").ToImmutableArray()));
        using var fixture = new PageFixture(sessions, EnglishResources(), showWithoutActivation: true);
        await UntilAsync(() => Find<ListView>(fixture.Page, "LstShellOutput") is { ActualHeight: > 0 });
        fixture.ResizeDips(820, 600);
        await Task.Delay(80);
        ListView list = Find<ListView>(fixture.Page, "LstShellOutput")!;
        await UntilAsync(() => Descendants(list).OfType<ScrollViewer>().Any(view => view.ScrollableHeight > 0));
        ScrollViewer scroll = Descendants(list).OfType<ScrollViewer>().First();
        // The native scroll automation provider exercises navigation without desktop input.
        await UntilAsync(() => AtTail(scroll));
        var navigation = new List<string>();
        scroll.ViewChanging += (_, args) => navigation.Add($"changing {scroll.VerticalOffset:F1}->{args.FinalView.VerticalOffset:F1} max={scroll.ScrollableHeight:F1}");
        scroll.ViewChanged += (_, args) => navigation.Add($"changed {scroll.VerticalOffset:F1} max={scroll.ScrollableHeight:F1} intermediate={args.IsIntermediate} latest={Find<Button>(fixture.Page, "BtnShellLatest")?.Visibility}");
        ScrollOutput(scroll, 0);
        await UntilAsync(() => scroll.VerticalOffset < 1, () => string.Join("; ", navigation.TakeLast(20)));
        await UntilAsync(() => Find<Button>(fixture.Page, "BtnShellLatest")?.Visibility == Visibility.Visible);
        Button latest = Find<Button>(fixture.Page, "BtnShellLatest")!;
        Assert.IsFalse(string.IsNullOrEmpty(AutomationProperties.GetName(latest)));
        Assert.IsTrue(latest.IsTabStop);
        TextBox editor = Find<TextBox>(fixture.Page, "TxtShellCommand")!;
        editor.Text = "draft to preserve";
        editor.Select(3, 2);
        await port.Output.Writer.WriteAsync("while reading");
        await UntilAsync(() => sessions.Shell.Store.GetSnapshot().Output[^1].Text == "while reading");
        await Task.Delay(80);
        Assert.IsLessThan(1, scroll.VerticalOffset);
        Assert.AreEqual(3, editor.SelectionStart);
        Assert.AreEqual(2, editor.SelectionLength);
        editor.Text = " \r\n";
        await sessions.Shell.SendAsync();
        await Task.Delay(60);
        Assert.IsLessThan(1, scroll.VerticalOffset, "Rejected whitespace must not resume following.");
        Assert.AreEqual(Visibility.Visible, latest.Visibility);
        if (Environment.GetEnvironmentVariable("HAKONEXA_LAYOUT_EVIDENCE_DIRECTORY") is string directory)
            await fixture.CaptureAsync(System.IO.Path.Combine(directory, "shell-tail-paused.png"));
        Invoke(latest);
        await UntilAsync(() => AtTail(scroll) && latest.Visibility == Visibility.Collapsed);
        ScrollOutput(scroll, 0);
        await UntilAsync(() => scroll.VerticalOffset < 1 && latest.Visibility == Visibility.Visible);
        editor.Text = "next command";
        await sessions.Shell.SendAsync();
        await UntilAsync(() => AtTail(scroll) && latest.Visibility == Visibility.Collapsed);
        ScrollOutput(scroll, 0);
        await UntilAsync(() => scroll.VerticalOffset < 1 && latest.Visibility == Visibility.Visible);
        ScrollOutput(scroll, scroll.ScrollableHeight);
        await UntilAsync(() => AtTail(scroll) && latest.Visibility == Visibility.Collapsed);
        TestContext.WriteLine($"Latest/send/manual end resumed: offset={scroll.VerticalOffset}, maximum={scroll.ScrollableHeight}.");
    });

    [UITestMethod]
    public Task Page_SimpleTail_EvictionHideAndTargetChange_DoNotReuseOldScrollRequests() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService
        {
            DefaultContainers = new[] { Row(ContainerState.Running) }, ExecSession = new FakeContainerExecSession(),
        };
        await using var sessions = new Sessions(service, shellCapacity: 100);
        await sessions.Shell.OpenAsync("a");
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(
            Enumerable.Range(0, 100).Select(index => $"earlier {index}").ToImmutableArray()));
        using var fixture = new PageFixture(sessions, EnglishResources(), showWithoutActivation: true);
        await UntilAsync(() => Find<ListView>(fixture.Page, "LstShellOutput") is { ActualHeight: > 0 });
        fixture.ResizeDips(820, 600);
        await Task.Delay(80);
        ListView list = Find<ListView>(fixture.Page, "LstShellOutput")!;
        await UntilAsync(() => Descendants(list).OfType<ScrollViewer>().Any(view => view.ScrollableHeight > 0));
        ScrollViewer scroll = Descendants(list).OfType<ScrollViewer>().First();
        await UntilAsync(() => AtTail(scroll));
        ScrollOutput(scroll, scroll.ScrollableHeight / 2);
        await UntilAsync(() => Find<Button>(fixture.Page, "BtnShellLatest")?.Visibility == Visibility.Visible);
        await Task.Delay(80);
        var panel = (ItemsStackPanel)list.ItemsPanelRoot;
        long first = sessions.Shell.Store.GetSnapshot().Output[panel.FirstVisibleIndex].Sequence;
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(["new bounded output"]));
        await Task.Delay(80);
        Assert.AreEqual(first, sessions.Shell.Store.GetSnapshot().Output[panel.FirstVisibleIndex].Sequence,
            "Eviction before a retained reading anchor must not move to newer content.");
        await sessions.Shell.HideAsync();
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(["while hidden"]));
        sessions.Shell.Store.Dispatch(new ContainerShellAction.VisibilityChanged(true));
        await UntilAsync(() => list.ActualHeight > 0);
        Assert.AreEqual(Visibility.Visible, Find<Button>(fixture.Page, "BtnShellLatest")!.Visibility);
        await UntilAsync(() =>
        {
            if (list.ItemsPanelRoot is not ItemsStackPanel current) return false;
            int index = current.FirstVisibleIndex;
            return index >= 0 && index < sessions.Shell.Store.GetSnapshot().Output.Length &&
                sessions.Shell.Store.GetSnapshot().Output[index].Sequence == first;
        });
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(
            Enumerable.Range(0, 120).Select(index => $"after full eviction {index}").ToImmutableArray()));
        await UntilAsync(() => scroll.VerticalOffset < 1 &&
            Descendants(list).OfType<TextBlock>().Any(text => text.Text == "after full eviction 20"));
        Assert.AreEqual(Visibility.Visible, Find<Button>(fixture.Page, "BtnShellLatest")!.Visibility);
        sessions.Shell.Store.Dispatch(new ContainerShellAction.InputChanged("pending tail"));
        await sessions.Shell.SendAsync();
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Opening("b", "new target"));
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(["only new target output"]));
        await UntilAsync(() => Find<ListView>(fixture.Page, "LstShellOutput") is { Items.Count: 1 });
        ListView replacement = Find<ListView>(fixture.Page, "LstShellOutput")!;
        await UntilAsync(() => Descendants(replacement).OfType<ScrollViewer>().Any());
        Assert.AreEqual(0, Descendants(replacement).OfType<ScrollViewer>().First().VerticalOffset);
        Assert.AreEqual(Visibility.Collapsed, Find<Button>(fixture.Page, "BtnShellLatest")!.Visibility);
        await UntilAsync(() => Descendants(replacement).OfType<TextBlock>().Any(text => text.Text == "only new target output"));
    });

    private static Func<string, string> EnglishResources()
    {
        Dictionary<string, string> resources = XDocument.Load(Pages.ContainersResourceTests.FindResourcesFile())
            .Descendants("data").ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);
        return key => resources[key];
    }

    private static bool AtTail(ScrollViewer scroll) =>
        scroll.ScrollableHeight - scroll.VerticalOffset <= 1;

    private static void ScrollOutput(ScrollViewer scroll, double offset)
    {
        var provider = (IScrollProvider)new ScrollViewerAutomationPeer(scroll).GetPattern(PatternInterface.Scroll);
        provider.SetScrollPercent(-1, offset / scroll.ScrollableHeight * 100);
    }

    [UITestMethod]
    public Task Page_CommandTranscript_DistinguishesPendingDeliveredAndFailedCommandsFromOutput() => RunOnUIThreadAsync(async () =>
    {
        var port = new FakeContainerExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Running)], ExecSession = port,
        };
        await using var sessions = new Sessions(service);
        await sessions.Shell.OpenAsync("a");
        Dictionary<string, string> resources = XDocument.Load(Pages.ContainersResourceTests.FindResourcesFile())
            .Descendants("data").ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);
        using var fixture = new PageFixture(sessions, key => resources[key], showWithoutActivation: true);
        await UntilAsync(() => fixture.Surface.XamlRoot is not null &&
            Find<TextBox>(fixture.Page, "TxtShellCommand") is { ActualHeight: > 0 });
        fixture.ResizeDips(960, 720);
        fixture.Surface.RequestedTheme = ElementTheme.Light;
        sessions.Shell.Store.Dispatch(new ContainerShellAction.InputChanged("pwd"));
        Task sending = sessions.Shell.SendAsync();
        try
        {
            await UntilAsync(() => Descendants(fixture.Page).OfType<TextBlock>().Any(text => text.Text == "Sending > pwd"));
            port.SendGate.SetResult();
            await sending;
            await port.Output.Writer.WriteAsync("/home/app");
            await UntilAsync(() => Descendants(fixture.Page).OfType<TextBlock>().Any(text => text.Text == "/home/app"));
            TextBlock sent = Descendants(fixture.Page).OfType<TextBlock>().Single(text => text.Text == "> pwd");
            TextBlock output = Descendants(fixture.Page).OfType<TextBlock>().Single(text => text.Text == "/home/app");
            Assert.AreEqual(Microsoft.UI.Text.FontWeights.SemiBold, sent.FontWeight);
            Assert.AreEqual(Microsoft.UI.Text.FontWeights.Normal, output.FontWeight);
            Assert.AreEqual(string.Empty, Find<TextBox>(fixture.Page, "TxtShellCommand")!.Text);
            port.SendException = new IOException("write failed");
            sessions.Shell.Store.Dispatch(new ContainerShellAction.InputChanged("retry me"));
            await sessions.Shell.SendAsync();
            await UntilAsync(() => Descendants(fixture.Page).OfType<TextBlock>().Any(text => text.Text == "Send failed > retry me"));
            Assert.IsFalse(Descendants(fixture.Page).OfType<TextBlock>().Any(text => text.Text == "> retry me"));
            Assert.AreEqual("retry me", Find<TextBox>(fixture.Page, "TxtShellCommand")!.Text);
            if (Environment.GetEnvironmentVariable("HAKONEXA_LAYOUT_EVIDENCE_DIRECTORY") is string directory)
                await fixture.CaptureAsync(System.IO.Path.Combine(directory, "shell-command-transcript.png"));
        }
        finally { port.SendGate.TrySetResult(); await sending; }
    });

    [UITestMethod]
    public Task Page_ShellWithOtherPanelsAndLongError_KeepsEditorAndTerminalInsideViewport() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Running)],
            ContainerDetail = ContainerDetailsStateTests.Detail(),
            ExecSession = new FakeContainerExecSession(),
        };
        await using var sessions = new Sessions(service);
        await sessions.Shell.OpenAsync("a");
        sessions.Shell.Store.Dispatch(new ContainerShellAction.TargetNamed(new string('n', 160)));
        await sessions.Details.OpenAsync("a");
        sessions.Logs.Store.Dispatch(new ContainerLogsAction.Opening("a"));
        sessions.Shell.Store.Dispatch(new ContainerShellAction.Appended(
            Enumerable.Range(1, 200).Select(index => $"output {index}").ToImmutableArray()));
        sessions.Shell.Store.Dispatch(new ContainerShellAction.RequestRejected(string.Concat(Enumerable.Repeat("Long error explanation. ", 100))));
        Dictionary<string, string> resources = XDocument.Load(Pages.ContainersResourceTests.FindResourcesFile())
            .Descendants("data").ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);
        using var fixture = new PageFixture(sessions, key => resources[key], showWithoutActivation: true);
        fixture.Surface.Padding = new Thickness(0, 48, 0, 0);
        await UntilAsync(() => Find<TextBox>(fixture.Page, "TxtShellCommand") is { ActualHeight: > 0 });
        foreach ((int width, int height) in new[] { (960, 720), (820, 600), (720, 480) })
        {
            fixture.ResizeDips(width, height);
            fixture.Surface.RequestedTheme = width == 820 ? ElementTheme.Dark : ElementTheme.Light;
            Find<Expander>(fixture.Page, "ShellAuxiliaryExpander")!.IsExpanded = true;
            await Task.Delay(60);
            fixture.Surface.UpdateLayout();
            foreach (string id in new[] { "TxtShellCommand", "BtnSendShellCommand", "BtnOpenShellWindow" })
            {
                FrameworkElement element = Find<FrameworkElement>(fixture.Page, id)!;
                global::Windows.Foundation.Rect bounds = element.TransformToVisual(fixture.Surface)
                    .TransformBounds(new(0, 0, element.ActualWidth, element.ActualHeight));
                TestContext.WriteLine($"{width}x{height}, scale={fixture.Surface.XamlRoot.RasterizationScale}: {id}={bounds}, viewport={fixture.Surface.ActualWidth}x{fixture.Surface.ActualHeight}");
                Assert.IsTrue(bounds.Width >= 24 && bounds.Height >= 24 && bounds.X >= 0 && bounds.Y >= 0 &&
                    bounds.Right <= fixture.Surface.ActualWidth + 1 && bounds.Bottom <= fixture.Surface.ActualHeight + 1,
                    $"{id} must remain fully inside the viewport: {bounds}.");
                Assert.IsFalse(Ancestors(element).OfType<ScrollViewer>().Any(scroll => scroll.VerticalScrollMode != ScrollMode.Disabled),
                    "The editor and fixed toolbar must not be descendants of a vertical scroller.");
            }
            ListView output = Find<ListView>(fixture.Page, "LstShellOutput")!;
            Assert.IsGreaterThan(0, output.ActualHeight);
            ScrollViewer outputScroll = Descendants(output).OfType<ScrollViewer>().First();
            await UntilAsync(() => outputScroll.ScrollableHeight > 0);
            TextBox editor = Find<TextBox>(fixture.Page, "TxtShellCommand")!;
            double editorY = editor.TransformToVisual(fixture.Surface).TransformPoint(default).Y;
            outputScroll.ChangeView(null, outputScroll.ScrollableHeight, null, true);
            await UntilAsync(() => outputScroll.VerticalOffset > 0);
            Assert.AreEqual(editorY, editor.TransformToVisual(fixture.Surface).TransformPoint(default).Y);
            if (Environment.GetEnvironmentVariable("HAKONEXA_LAYOUT_EVIDENCE_DIRECTORY") is string directory)
                await fixture.CaptureAsync(System.IO.Path.Combine(directory, $"shell-layout-{width}-{height}.png"));
        }
    }, TimeSpan.FromSeconds(15));

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject element)
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            yield return parent;
    }

    [UITestMethod]
    public Task Page_SimpleAndTerminalTargets_AreIndependentAndSwitchDialogCancelPreservesBoth() => RunOnUIThreadAsync(async () =>
    {
        Container alpha = Row(ContainerState.Running), beta = alpha with { Id = "b", Name = "beta" };
        var simplePort = new FakeContainerExecSession();
        var terminalPort = new FakeContainerExecSession();
        var replacement = new FakeContainerExecSession();
        var service = new FakeContainerManagementService { DefaultContainers = [alpha, beta] };
        service.OpenExecSessionResults.Enqueue(simplePort);
        service.OpenExecSessionResults.Enqueue(terminalPort);
        service.OpenExecSessionResults.Enqueue(replacement);
        await using var sessions = new Sessions(service);
        var terminal = new ContainerShellRuntime(service, terminalMode: true);
        Dictionary<string, string> resources = XDocument.Load(Pages.ContainersResourceTests.FindResourcesFile())
            .Descendants("data").ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);
        int shown = 0;
        using var fixture = new PageFixture(sessions, key => resources[key], terminal, () => shown++);
        try
        {
            await UntilAsync(() => Find<Button>(fixture.Page, "BtnMoreActions_a")?.Flyout is MenuFlyout);
            Button first = Find<Button>(fixture.Page, "BtnMoreActions_a")!;
            await InvokeMenuAsync(first, "MenuShell_a", () => sessions.Shell.Store.GetSnapshot().IsConnected);
            await UntilAsync(() => Find<TextBox>(fixture.Page, "TxtShellCommand") is not null);
            Find<TextBox>(fixture.Page, "TxtShellCommand")!.Text = "keep draft";
            Assert.AreEqual("alpha", Find<TextBlock>(fixture.Page, "TxtShellPanelTitle")!.Text);
            Assert.HasCount(1, service.OpenExecSessionCalls, "Opening Shell must not connect Terminal.");
            await terminal.RequestOpenAsync(beta, (_, _) => Task.FromResult(false));
            Assert.AreEqual("b", terminal.Store.GetSnapshot().SelectedId);
            Assert.AreEqual("a", sessions.Shell.Store.GetSnapshot().SelectedId);
            Assert.AreEqual(0, simplePort.CloseCount);
            ContainerShellState before = terminal.Store.GetSnapshot();
            ContentDialog? SwitchDialog() => VisualTreeHelper.GetOpenPopupsForXamlRoot(fixture.Page.XamlRoot)
                .Select(popup => Find<ContentDialog>(popup.Child, "ShellSwitchConfirmationDialog")).FirstOrDefault(dialog => dialog is not null);
            Invoke(Find<Button>(fixture.Page, "BtnOpenShellWindow")!);
            await UntilAsync(() => SwitchDialog() is not null);
            ContentDialog dialog = SwitchDialog()!;
            Assert.AreEqual(ContentDialogButton.Close, dialog.DefaultButton);
            Assert.AreEqual("Disconnect and switch", dialog.PrimaryButtonText);
            StringAssert.Contains(dialog.Content.ToString(), "beta (b)");
            StringAssert.Contains(dialog.Content.ToString(), "alpha (a)");
            await PressDialogButtonAsync(dialog, "CloseButton");
            Assert.AreSame(before, terminal.Store.GetSnapshot());
            Assert.AreEqual("keep draft", sessions.Shell.Store.GetSnapshot().CommandText);
            Assert.AreEqual(0, terminalPort.CloseCount);
            Invoke(Find<Button>(fixture.Page, "BtnOpenShellWindow")!);
            await UntilAsync(() => SwitchDialog() is not null);
            await PressDialogButtonAsync(SwitchDialog()!, "PrimaryButton");
            await UntilAsync(() => terminal.Store.GetSnapshot().SelectedId == "a" && shown == 1);
            Assert.AreEqual(1, terminalPort.CloseCount);
            Assert.AreEqual(0, simplePort.CloseCount);
            Assert.AreEqual("keep draft", Find<TextBox>(fixture.Page, "TxtShellCommand")!.Text);
            Invoke(Find<Button>(fixture.Page, "BtnOpenShellWindow")!);
            await UntilAsync(() => shown == 2);
            Assert.HasCount(3, service.OpenExecSessionCalls);
            Invoke(Find<Button>(await OpenShellActionsAsync(fixture.Page), "BtnCloseShell")!);
            await UntilAsync(() => simplePort.CloseCount == 1);
            Assert.AreEqual(0, replacement.CloseCount);
        }
        finally { await terminal.ShutdownAsync(); }
        Assert.AreEqual(1, replacement.CloseCount);
    });

    [UITestMethod]
    public Task Integration_ListBatchWithLogsAndShell_PreservesSharedEditorsKeyedSourceAndIndependentWork() => RunOnUIThreadAsync(async () =>
    {
        var exec = new FakeContainerExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Running)],
            StopAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            StopResult = Row(ContainerState.Stopped),
            ExecSession = exec,
        };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        await sessions.Shell.OpenAsync("a");
        sessions.Logs.Store.Dispatch(new ContainerLogsAction.Opening("a"));
        sessions.Logs.Store.Dispatch(new ContainerLogsAction.Appended(["ERROR one", "ok"]));
        using var fixture = sessions.Mount(confirmStop: _ => Task.FromResult(true));
        await UntilAsync(() => Find<Expander>(fixture.Host, "ShellAuxiliaryExpander") is not null);
        Find<Expander>(fixture.Host, "ShellAuxiliaryExpander")!.IsExpanded = true;
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtLogSearch") is not null &&
            Find<TextBox>(fixture.Host, "TxtShellCommand") is not null);
        TextBox listSearch = Find<TextBox>(fixture.Host, "TxtContainerSearch")!;
        TextBox logSearch = Find<TextBox>(fixture.Host, "TxtLogSearch")!;
        TextBox command = Find<TextBox>(fixture.Host, "TxtShellCommand")!;
        ListView table = Find<ListView>(fixture.Host, "LstContainers")!;
        object source = table.ItemsSource;
        listSearch.Text = "alpha";
        logSearch.Text = "ERROR";
        command.Text = "echo integrated";
        sessions.List.Store.Dispatch(new ContainerListAction.SelectionChanged("a", true));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnBulkStop") is { IsEnabled: true });
        Invoke(Find<Button>(fixture.Host, "BtnBulkStop")!);
        await UntilAsync(() => service.StopCalls.Count == 1 && sessions.List.Store.GetSnapshot().IsBulkRunning);
        Invoke(Find<Button>(fixture.Host, "BtnSendShellCommand")!);
        await UntilAsync(() => exec.Sent.Count == 1);
        command.Text = "next draft";
        sessions.Logs.Store.Dispatch(new ContainerLogsAction.Appended(["error two", "other"]));
        string? copied = null;
        await sessions.Logs.CopyVisibleAsync(text => copied = text);
        Assert.AreEqual($"ERROR one{Environment.NewLine}error two", copied);
        service.DefaultContainers = [service.StopResult];
        service.StopAsyncGate.SetResult(service.StopResult);
        exec.SendGate.SetResult();
        await UntilAsync(() => !sessions.List.Store.GetSnapshot().IsBulkRunning &&
            !sessions.Shell.Store.GetSnapshot().IsSending && Find<Button>(fixture.Host, "BtnStart_a") is { IsEnabled: true });
        Assert.AreSame(source, table.ItemsSource);
        Assert.AreEqual(ListViewSelectionMode.None, table.SelectionMode);
        Assert.AreSame(listSearch, Find<TextBox>(fixture.Host, "TxtContainerSearch"));
        Assert.AreSame(logSearch, Find<TextBox>(fixture.Host, "TxtLogSearch"));
        Assert.AreSame(command, Find<TextBox>(fixture.Host, "TxtShellCommand"));
        Assert.AreEqual("alpha", listSearch.Text);
        Assert.AreEqual("ERROR", logSearch.Text);
        Assert.AreEqual("next draft", command.Text);
        CollectionAssert.AreEqual(new[] { "echo integrated" }, sessions.Shell.Store.GetSnapshot().CommandHistory.ToArray());
        Assert.HasCount(1, exec.Sent);
        fixture.Dispose();
        logSearch.Text = "detached";
        command.Text = "detached";
        Assert.AreEqual("ERROR", sessions.Logs.Store.GetSnapshot().SearchText);
        Assert.AreEqual("next draft", sessions.Shell.Store.GetSnapshot().CommandText);
    });

    [UITestMethod]
    public Task Bulk_NarrowNativeLayout_KeepsCheckboxAndFixedActionsSeparated() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Running) with { Name = new string('n', 160), Image = new string('i', 160) }],
        };
        await using var sessions = new Sessions(service);
        Dictionary<string, string> resources = XDocument.Load(Pages.ContainersResourceTests.FindResourcesFile())
            .Descendants("data").ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);
        using var fixture = new PageFixture(sessions, key => resources[key]);
        fixture.Resize(820, 720);
        await UntilAsync(() => Find<Button>(fixture.Page, "BtnStop_a") is { ActualWidth: > 0 });
        foreach (ElementTheme theme in new[] { ElementTheme.Light, ElementTheme.Dark })
        {
            fixture.Surface.RequestedTheme = theme;
            fixture.Surface.Background = new SolidColorBrush(theme == ElementTheme.Light
                ? global::Windows.UI.Color.FromArgb(255, 243, 243, 243)
                : global::Windows.UI.Color.FromArgb(255, 32, 32, 32));
            fixture.Page.UpdateLayout();
            await Task.Delay(300);
            CheckBox selection = Find<CheckBox>(fixture.Page, "ChkContainer_a")!;
            Button stop = Find<Button>(fixture.Page, "BtnStop_a")!;
            Button more = Find<Button>(fixture.Page, "BtnMoreActions_a")!;
            double checkboxRight = selection.TransformToVisual(fixture.Page).TransformPoint(default).X + selection.ActualWidth;
            TextBlock name = Descendants(fixture.Page).OfType<TextBlock>().Single(block => block.Text == new string('n', 160));
            double nameLeft = name.TransformToVisual(fixture.Page).TransformPoint(default).X;
            double stopLeft = stop.TransformToVisual(fixture.Page).TransformPoint(default).X;
            double stopRight = stopLeft + stop.ActualWidth;
            double moreLeft = more.TransformToVisual(fixture.Page).TransformPoint(default).X;
            double moreRight = moreLeft + more.ActualWidth;
            Assert.IsLessThanOrEqualTo(stopLeft, checkboxRight);
            Assert.IsGreaterThanOrEqualTo(checkboxRight + 6, nameLeft, "The native checkbox focus outline must not overlap the name.");
            Assert.IsLessThanOrEqualTo(moreLeft, stopRight);
            Assert.IsLessThanOrEqualTo(fixture.Page.ActualWidth, moreRight);
            Assert.IsFalse(string.IsNullOrWhiteSpace(AutomationProperties.GetName(selection)));
            Assert.IsTrue(selection.Focus(FocusState.Programmatic));
            await CaptureAsync(fixture.Surface, $"containers-{theme}.png");
        }
    });

    private async Task CaptureAsync(UIElement element, string name)
    {
        var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        Assert.IsGreaterThan(0, bitmap.PixelWidth);
        var pixels = await bitmap.GetPixelsAsync();
        string directory = Path.Combine(Path.GetTempPath(), $"hakonexa-containers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name);
        await using (FileStream stream = File.Create(path))
        {
            var encoder = await global::Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
                global::Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream.AsRandomAccessStream());
            encoder.SetPixelData(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight,
                96, 96, pixels.ToArray());
            await encoder.FlushAsync();
        }
        TestContext.AddResultFile(path);
    }

    [UITestMethod]
    public Task Bulk_DisposeDuringConfirmation_DiscardsLateApproval() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService { DefaultContainers = [Row(ContainerState.Running)] };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        sessions.List.Store.Dispatch(new ContainerListAction.SelectionChanged("a", true));
        var confirmation = new TaskCompletionSource<bool>();
        bool requested = false;
        using var fixture = sessions.Mount(confirmStop: _ => { requested = true; return confirmation.Task; });
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnBulkStop") is { IsEnabled: true });
        Invoke(Find<Button>(fixture.Host, "BtnBulkStop")!);
        await UntilAsync(() => requested);
        fixture.Dispose();
        confirmation.SetResult(true);
        await Task.Yield();
        Assert.IsEmpty(service.StopCalls);
        Assert.IsFalse(sessions.List.IsShuttingDown);
    });

    [UITestMethod]
    public Task Page_BulkStopDialog_ShowsExactTargetsDefaultsToCancelAndRejectsLateFilterChange() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService { DefaultContainers = [Row(ContainerState.Running)] };
        await using var sessions = new Sessions(service);
        using var fixture = new PageFixture(sessions);
        await UntilAsync(() => Find<CheckBox>(fixture.Page, "ChkContainer_a") is not null);
        sessions.List.Store.Dispatch(new ContainerListAction.SelectionChanged("a", true));
        await UntilAsync(() => Find<Button>(fixture.Page, "BtnBulkStop") is { IsEnabled: true });
        Invoke(Find<Button>(fixture.Page, "BtnBulkStop")!);
        await UntilAsync(() => BulkDialog(fixture.Page) is not null);
        ContentDialog dialog = BulkDialog(fixture.Page)!;
        Assert.AreEqual(ContentDialogButton.Close, dialog.DefaultButton);
        Assert.AreEqual("localized:ContainersBulkStopTitle", dialog.Title);
        await UntilAsync(() => Descendants((DependencyObject)dialog.Content).OfType<TextBlock>()
            .Any(text => text.Text.Contains("alpha (a)")));
        Assert.IsTrue(Descendants((DependencyObject)dialog.Content).OfType<TextBlock>().Any(text => text.Text.Contains("alpha (a)")));
        sessions.List.Store.Dispatch(new ContainerListAction.SearchChanged("missing"));
        await PressDialogButtonAsync(dialog, "PrimaryButton");
        await UntilAsync(() => sessions.List.Store.GetSnapshot().BulkResults.Length == 1);
        Assert.IsEmpty(service.StopCalls);
        Assert.AreEqual(ContainerBulkOutcome.Skipped, sessions.List.Store.GetSnapshot().BulkResults[0].Outcome);
    });

    private static ContentDialog? BulkDialog(ContainersScreenHost page) =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot)
            .Select(popup => Find<ContentDialog>(popup.Child, "BulkStopConfirmationDialog")).FirstOrDefault(dialog => dialog is not null);

    [UITestMethod]
    public Task Bulk_CheckboxesAndConfirmation_CancelThenStopOnlyExplicitTargets() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Running)],
            StopResult = Row(ContainerState.Stopped),
        };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        bool accept = false;
        var confirmed = new List<string>();
        using var fixture = sessions.Mount(confirmStop: request =>
        {
            confirmed.AddRange(request.Rows.Select(row => row.Id));
            return Task.FromResult(accept);
        });
        await UntilAsync(() => Find<CheckBox>(fixture.Host, "ChkContainer_a") is not null);
        CheckBox selection = Find<CheckBox>(fixture.Host, "ChkContainer_a")!;
        Assert.IsTrue(selection.IsTabStop);
        Assert.IsFalse(Find<Button>(fixture.Host, "BtnBulkStop")!.IsEnabled);
        ((IToggleProvider)new CheckBoxAutomationPeer(selection).GetPattern(PatternInterface.Toggle)).Toggle();
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnBulkStop")!.IsEnabled);
        Invoke(Find<Button>(fixture.Host, "BtnBulkStop")!);
        await UntilAsync(() => confirmed.Count == 1);
        Assert.IsEmpty(service.StopCalls);
        accept = true;
        Invoke(Find<Button>(fixture.Host, "BtnBulkStop")!);
        await UntilAsync(() => service.StopCalls.Count == 1 && !sessions.List.Store.GetSnapshot().IsBulkRunning);
        CollectionAssert.AreEqual(new[] { "a", "a" }, confirmed);
        Assert.AreEqual("a", service.StopCalls.Single());
        Assert.AreEqual(ContainerBulkOutcome.Succeeded, sessions.List.Store.GetSnapshot().BulkResults.Single().Outcome);
        Assert.AreEqual(ListViewSelectionMode.None, Find<ListView>(fixture.Host, "LstContainers")!.SelectionMode);
    });

    [UITestMethod]
    public Task Projection_NativeInputs_FilterRowsAndKeepSearchControl() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Stopped), Row(ContainerState.Running) with { Id = "b", Name = "beta", Image = "other" }],
        };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        using var fixture = sessions.Mount();
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtContainerSearch") is not null);
        TextBox search = Find<TextBox>(fixture.Host, "TxtContainerSearch")!;
        ListView list = Find<ListView>(fixture.Host, "LstContainers")!;
        search.Text = "OTHER";
        await UntilAsync(() => list.Items.Count == 1 && Find<Button>(list, "BtnStop_b") is not null);
        Assert.AreSame(search, Find<TextBox>(fixture.Host, "TxtContainerSearch"));
        ComboBox filter = Find<ComboBox>(fixture.Host, "CmbContainerStateFilter")!;
        filter.SelectedIndex = (int)ContainerStateFilter.Stopped;
        await UntilAsync(() => list.Items.Count == 0);
        Assert.AreEqual("localized:ContainersNoMatches", Find<TextBlock>(fixture.Host, "TxtContainerNoMatches")!.Text);
        search.Text = "";
        await UntilAsync(() => list.Items.Count == 1 && Find<Button>(list, "BtnStart_a") is not null);
        filter.SelectedIndex = 0;
        Find<ComboBox>(fixture.Host, "CmbContainerSort")!.SelectedIndex = (int)ContainerSortOrder.NameDescending;
        await UntilAsync(() => list.Items.Count == 2 && sessions.List.Store.GetSnapshot().VisibleContainers[0].Id == "b");
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreEqual(0, service.StartCalls.Count + service.StopCalls.Count);
    });

    [UITestMethod]
    public Task Render_UnknownState_LeavesStateEmptyWithoutLookingUpEmptyResource() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService { DefaultContainers = [Row((ContainerState)99)] };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        int emptyLookups = 0;
        using var fixture = sessions.Mount(resource: key =>
        {
            if (key.Length == 0) emptyLookups++;
            return $"localized:{key}";
        });
        await UntilAsync(() => Find<ListView>(fixture.Host, "LstContainers")?.Items.Count == 1);
        await UntilAsync(() => Descendants(fixture.Host).OfType<Grid>().Any(grid =>
            grid.ColumnDefinitions.Count == 7 && TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Row));
        Grid cells = Descendants(fixture.Host).OfType<Grid>().Single(grid =>
            grid.ColumnDefinitions.Count == 7 && TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Row);
        Assert.AreEqual("", cells.Children.OfType<TextBlock>().Single(block => Grid.GetColumn(block) == 4).Text);
        Assert.AreEqual(0, emptyLookups);
    });

    [UITestMethod]
    public Task Render_StartAndStop_PreservesNativeIdentityGeometryAndLocalizedBusyState() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Stopped)],
            StartAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            StartResult = Row(ContainerState.Running),
            StopResult = Row(ContainerState.Stopped),
        };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        using var fixture = sessions.Mount();
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnStart_a") is not null);
        ListView list = Find<ListView>(fixture.Host, "LstContainers")!;
        ListViewItem item = Descendants(list).OfType<ListViewItem>().Single();
        object source = list.ItemsSource;
        int resets = 0;
        ((INotifyCollectionChanged)source).CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset) resets++;
        };
        foreach (string value in new[] { "alpha", "demo:v1", "localized:ContainerState_Stopped",
            DateTimeOffset.UnixEpoch.LocalDateTime.ToString("yyyy-MM-dd HH:mm") })
            Assert.IsTrue(Descendants(list).OfType<TextBlock>().Any(text => text.Text == value), value);
        Assert.AreEqual(ListViewSelectionMode.None, list.SelectionMode);
        Assert.AreSame(Application.Current.Resources["TableListViewItemStyle"], list.ItemContainerStyle);
        Assert.IsTrue(Descendants(fixture.Host).OfType<Grid>()
            .Any(grid => grid.ColumnDefinitions.Count == 2 && grid.ColumnDefinitions[1].Width.Value == 96));
        Grid[] metadata = Descendants(fixture.Host).OfType<Grid>()
            .Where(grid => grid.ColumnDefinitions.Count == 7).ToArray();
        Assert.HasCount(2, metadata);
        foreach (Grid cells in metadata)
        {
            Assert.IsNotNull(TableLayoutBehavior.GetLayout(cells));
            Assert.IsTrue(ClipToBoundsBehavior.GetIsEnabled(cells));
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, cells.ColumnDefinitions
                .Where((_, index) => index % 2 == 0).Select(TableLayoutBehavior.GetColumnIndex).ToArray());
            Assert.IsTrue(cells.ColumnDefinitions.Where((_, index) => index % 2 == 1)
                .All(column => column.Width.Value == 8));
            var outer = (Grid)VisualTreeHelper.GetParent(cells);
            Assert.AreEqual(new Thickness(12, 8, 12, 8), outer.Padding);
            Assert.AreEqual(12d, outer.ColumnSpacing);
            Assert.AreEqual(HorizontalAlignment.Stretch, outer.HorizontalAlignment);
            Assert.AreEqual(96d, outer.ColumnDefinitions[1].Width.Value);
        }
        Grid header = metadata.Single(grid => TableLayoutBehavior.GetRole(grid) == TableLayoutRole.Header);
        Assert.HasCount(3, header.Children.OfType<TableColumnSplitter>());
        Assert.IsFalse(Descendants(list).Contains(header));
        TableColumnSplitter splitter = Find<TableColumnSplitter>(fixture.Host, "SpltContainersNameImage")!;
        Assert.AreEqual("localized:SpltContainersNameImage.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            AutomationProperties.GetName(splitter));
        Button start = Find<Button>(list, "BtnStart_a")!;
        Assert.IsInstanceOfType<SymbolIcon>(start.Content);
        Assert.AreEqual(Symbol.Play, ((SymbolIcon)start.Content).Symbol);
        Button stop = Find<Button>(list, "BtnStop_a")!;
        Assert.AreEqual(Symbol.Stop, ((SymbolIcon)stop.Content).Symbol);
        foreach (Button button in new[] { start, stop, Find<Button>(list, "BtnMoreActions_a")! })
        {
            Assert.IsGreaterThanOrEqualTo(40d, button.MinWidth);
            Assert.IsGreaterThanOrEqualTo(40d, button.MinHeight);
        }
        Assert.AreEqual("localized:BtnStart.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            AutomationProperties.GetName(start));
        Assert.AreEqual("localized:BtnStart.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            ToolTipService.GetToolTip(start));
        Invoke(start);
        await UntilAsync(() => service.StartCalls.Count == 1 && !start.IsEnabled &&
            Descendants(list).OfType<TextBlock>().Any(text => text.Text == "localized:ContainerState_Starting"));
        Assert.AreEqual(Visibility.Visible, start.Visibility);
        Assert.AreEqual(Visibility.Collapsed, Find<Button>(list, "BtnStop_a")!.Visibility);
        service.DefaultContainers = [Row(ContainerState.Running)];
        service.StartAsyncGate.SetResult(Row(ContainerState.Running));
        await UntilAsync(() => Find<Button>(list, "BtnStop_a") is { IsEnabled: true, Visibility: Visibility.Visible });
        Assert.AreSame(item, Descendants(list).OfType<ListViewItem>().Single());
        Assert.AreSame(source, list.ItemsSource);
        Assert.AreEqual(0, resets);
        service.DefaultContainers = [Row(ContainerState.Stopped)];
        Invoke(Find<Button>(list, "BtnStop_a")!);
        await UntilAsync(() => service.StopCalls.Count == 1 && start.Visibility == Visibility.Visible);
        service.DefaultContainers = [];
        await sessions.List.RefreshAsync();
        await UntilAsync(() => Find<TextBlock>(fixture.Host, "TxtEmptyStateTitle")?.Visibility == Visibility.Visible);
        Assert.AreEqual("localized:TxtEmptyStateDescription.Text",
            Find<TextBlock>(fixture.Host, "TxtEmptyStateDescription")!.Text);
    });

    [UITestMethod]
    public Task Render_OpenAuxiliaryPanels_PreservesAllSixLayerSurfacesOverMica() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Stopped)],
            ContainerDetail = ContainerDetailsStateTests.Detail(),
            ExecSession = new FakeContainerExecSession(),
        };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        await sessions.Details.OpenAsync("a");
        await sessions.Logs.OpenAsync("a");
        await sessions.Shell.OpenAsync("a");
        using var fixture = sessions.Mount();
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnShellActions") is not null);
        Find<Expander>(fixture.Host, "ShellAuxiliaryExpander")!.IsExpanded = true;
        await UntilAsync(() => Find<Border>(fixture.Host, "BrdDetailPanel") is not null &&
            Find<Border>(fixture.Host, "BrdLogPanel") is not null);
        var normalStyle = (Style)Application.Current.Resources["WslContainersSurfaceStyle"];
        var accentStyle = (Style)Application.Current.Resources["WslContainersAccentSurfaceStyle"];
        Border[] surfaces = Descendants(fixture.Host).OfType<Border>()
            .Where(border => border.Style == normalStyle || border.Style == accentStyle).ToArray();
        Assert.HasCount(6, surfaces);
        foreach (Border surface in surfaces)
            Assert.AreSame(Application.Current.Resources["LayerFillColorDefaultBrush"], surface.Background);
    });

    [UITestMethod]
    public Task MoreActions_ShellAndRestart_RouteIdsAndDisableBusyRowWithoutResettingAnchor() => RunOnUIThreadAsync(async () =>
    {
        var exec = new FakeContainerExecSession();
        var service = new FakeContainerManagementService
        {
            DefaultContainers = [Row(ContainerState.Running)],
            ExecSession = exec,
            RestartAsyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
            RestartResult = Row(ContainerState.Running),
        };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        using var fixture = sessions.Mount();
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnMoreActions_a")?.Flyout is MenuFlyout);
        Button more = Find<Button>(fixture.Host, "BtnMoreActions_a")!;
        var menu = (MenuFlyout)more.Flyout;
        Assert.AreEqual(Visibility.Visible, menu.Items[3].Visibility);
        Assert.AreEqual(Visibility.Collapsed, menu.Items[4].Visibility);
        await InvokeMenuAsync(more, "MenuShell_a", () => service.OpenExecSessionCalls.Count == 1);
        await UntilAsync(() => sessions.Shell.Store.GetSnapshot().IsConnected);
        Assert.AreEqual("a", service.OpenExecSessionCalls.Single());
        await InvokeMenuAsync(more, "MenuRestart_a", () => service.RestartCalls.Count == 1);
        await UntilAsync(() => !Find<Button>(fixture.Host, "BtnStop_a")!.IsEnabled);
        Assert.AreEqual("a", service.RestartCalls.Single());
        Assert.AreEqual(Visibility.Collapsed, menu.Items[3].Visibility);
        Assert.AreEqual(Visibility.Collapsed, menu.Items[4].Visibility);
        Assert.AreEqual(Visibility.Visible, Find<Button>(fixture.Host, "BtnStop_a")!.Visibility);
        service.RestartAsyncGate.SetResult(Row(ContainerState.Running));
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnStop_a")!.IsEnabled);
        Assert.AreSame(more, Find<Button>(fixture.Host, "BtnMoreActions_a"));
    });

    [UITestMethod]
    public Task MoreActions_NativeMenu_RoutesIdsAndPreservesSidePaneAndDeleteConfirmation() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService { DefaultContainers = [Row(ContainerState.Stopped)] };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        bool accept = false;
        var confirmations = new List<string>();
        using var fixture = sessions.Mount(row =>
        {
            confirmations.Add(row.Id);
            return Task.FromResult(accept);
        });
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnMoreActions_a")?.Flyout is MenuFlyout);
        Button more = Find<Button>(fixture.Host, "BtnMoreActions_a")!;
        MenuFlyout menu = (MenuFlyout)more.Flyout;
        CollectionAssert.AreEqual(new[] { "MenuDetails_a", "MenuShell_a", "MenuLogs_a", "MenuRestart_a", "MenuDelete_a" },
            menu.Items.Select(AutomationProperties.GetAutomationId).ToArray());
        CollectionAssert.AreEqual(new[] { "Details", "Shell", "Logs", "Restart", "Delete" }
            .Select(name => $"localized:Menu{name}.Text").ToArray(),
            menu.Items.Cast<MenuFlyoutItem>().Select(item => item.Text).ToArray());
        Assert.AreEqual(Visibility.Collapsed, menu.Items[3].Visibility);
        await InvokeMenuAsync(more, "MenuDetails_a", () => service.GetContainerDetailCalls.Count == 1);
        await UntilAsync(() => sessions.Details.Store.GetSnapshot().IsVisible);
        Assert.AreEqual("a", service.GetContainerDetailCalls.Single());
        await UntilAsync(() => Find<Grid>(fixture.Host, "ContainerPanelsDock") is { Width: 420, Visibility: Visibility.Visible });
        Assert.AreSame(more, Find<Button>(fixture.Host, "BtnMoreActions_a"), "Opening details must retain the row action anchor.");
        await InvokeMenuAsync(more, "MenuLogs_a", () => service.GetContainerLogsCalls.Count == 1);
        await UntilAsync(() => sessions.Logs.Store.GetSnapshot().IsVisible);
        Assert.AreEqual("a", service.GetContainerLogsCalls.Single());
        await InvokeMenuAsync(more, "MenuDelete_a", () => confirmations.Count == 1);
        await UntilAsync(() => confirmations.Count == 1);
        Assert.IsEmpty(service.DeleteCalls);
        accept = true;
        await InvokeMenuAsync(more, "MenuDelete_a", () => confirmations.Count == 2);
        await UntilAsync(() => service.DeleteCalls.Count == 1 && sessions.List.Store.GetSnapshot().IsEmpty);
        Assert.AreEqual("a", service.DeleteCalls.Single());
        fixture.Dispose();
        Assert.IsFalse(sessions.List.IsShuttingDown);
    });

    [UITestMethod]
    public Task MoreActions_KnownStoppedDetail_DoesNotOpenOrReuseShellSession() => RunOnUIThreadAsync(async () =>
    {
        foreach (bool connected in new[] { false, true })
        {
            var exec = new FakeContainerExecSession();
            var service = new FakeContainerManagementService
            {
                DefaultContainers = [Row(ContainerState.Stopped)],
                ContainerDetail = ContainerDetailsStateTests.Detail(),
                ExecSession = exec,
            };
            await using var sessions = new Sessions(service);
            await sessions.List.RefreshAsync();
            if (connected) await sessions.Shell.OpenAsync("a");
            await sessions.Details.OpenAsync("a");
            using var fixture = sessions.Mount();
            await UntilAsync(() => Find<Button>(fixture.Host, "BtnMoreActions_a")?.Flyout is MenuFlyout);
            await InvokeMenuAsync(Find<Button>(fixture.Host, "BtnMoreActions_a")!, "MenuShell_a", () => true);
            await UntilAsync(() => sessions.Shell.Store.GetSnapshot().IsError);
            Assert.AreEqual(connected, sessions.Shell.Store.GetSnapshot().IsConnected);
            Assert.IsTrue(sessions.Shell.Store.GetSnapshot().IsVisible);
            StringAssert.Contains(sessions.Shell.Store.GetSnapshot().StatusMessage,
                "This container is stopped. Start it before opening a shell.");
            Assert.HasCount(connected ? 1 : 0, service.OpenExecSessionCalls);
            Assert.AreEqual(0, exec.CloseCount);
        }
    });

    [UITestMethod]
    public Task Dispose_PendingDelete_RejectsLateAcceptanceAndDetachesMenu() => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService { DefaultContainers = [Row(ContainerState.Stopped)] };
        await using var sessions = new Sessions(service);
        await sessions.List.RefreshAsync();
        var result = new TaskCompletionSource<bool>();
        bool requested = false;
        using var fixture = sessions.Mount(_ =>
        {
            requested = true;
            return result.Task;
        });
        await UntilAsync(() => Find<Button>(fixture.Host, "BtnMoreActions_a")?.Flyout is MenuFlyout);
        Button more = Find<Button>(fixture.Host, "BtnMoreActions_a")!;
        await InvokeMenuAsync(more, "MenuDelete_a", () => requested);
        await UntilAsync(() => requested);
        fixture.Dispose();
        result.SetResult(true);
        await Task.Yield();
        Assert.IsEmpty(service.DeleteCalls);
        Assert.IsNull(more.Flyout);
        Assert.IsFalse(sessions.List.IsShuttingDown);
    });

    [UITestMethod]
    public Task Page_DeleteDialog_CloseCancelsAndDisposeDismissesWithoutStoppingSessions() => TestPageDeleteAsync(false);

    [UITestMethod]
    public Task Page_DeleteDialog_PrimaryDeletesWithCloseDefault() => TestPageDeleteAsync(true);

    private static Task TestPageDeleteAsync(bool accept) => RunOnUIThreadAsync(async () =>
    {
        var service = new FakeContainerManagementService { DefaultContainers = [Row(ContainerState.Stopped)] };
        await using var sessions = new Sessions(service);
        using var fixture = new PageFixture(sessions);
        await UntilAsync(() => Find<Button>(fixture.Page, "BtnMoreActions_a") is not null);
        Button more = Find<Button>(fixture.Page, "BtnMoreActions_a")!;
        await InvokeMenuAsync(more, "MenuDelete_a", () => Dialog(fixture.Page) is not null);
        ContentDialog dialog = Dialog(fixture.Page)!;
        Assert.AreEqual(ContentDialogButton.Close, dialog.DefaultButton);
        Assert.AreEqual("localized:DeleteConfirmationDialog_Title", dialog.Title);
        await PressDialogButtonAsync(dialog, accept ? "PrimaryButton" : "CloseButton");
        if (accept)
            await UntilAsync(() => service.DeleteCalls.Count == 1 && sessions.List.Store.GetSnapshot().IsEmpty);
        else
        {
            Assert.IsEmpty(service.DeleteCalls);
            await InvokeMenuAsync(more, "MenuDelete_a", () => Dialog(fixture.Page) is not null);
            fixture.Page.Dispose();
            await UntilAsync(() => Dialog(fixture.Page) is null);
            Assert.IsEmpty(service.DeleteCalls);
        }
        Assert.IsFalse(sessions.List.IsShuttingDown);
        Assert.IsFalse(sessions.Logs.IsShuttingDown);
        Assert.IsFalse(sessions.Shell.IsShuttingDown);
    });

    private static ContentDialog? Dialog(ContainersScreenHost page) =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot)
            .Select(popup => Find<ContentDialog>(popup.Child, "DeleteConfirmationDialog")).FirstOrDefault(dialog => dialog is not null);

    private static async Task PressDialogButtonAsync(ContentDialog dialog, string name)
    {
        await UntilAsync(() => Descendants(dialog).OfType<Button>().Any(button => button.Name == name && button.IsEnabled));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Closed(ContentDialog sender, ContentDialogClosedEventArgs args) => closed.TrySetResult();
        dialog.Closed += Closed;
        try
        {
            Invoke(Descendants(dialog).OfType<Button>().Single(button => button.Name == name));
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { dialog.Closed -= Closed; }
    }

    private static Container Row(ContainerState state) => new("a", "alpha", "demo:v1", state, DateTimeOffset.UnixEpoch);
    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);
    private static void Invoke(FrameworkElement element) =>
        ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(element).GetPattern(PatternInterface.Invoke)).Invoke();
    private static async Task<DependencyObject> OpenShellActionsAsync(DependencyObject root)
    {
        Button button = Find<Button>(root, "BtnShellActions")!;
        var flyout = (Flyout)button.Flyout;
        Invoke(button);
        await UntilAsync(() => flyout.IsOpen);
        await UntilAsync(() => Find<Button>(flyout.Content, "BtnCloseShell") is not null);
        return flyout.Content;
    }
    private static async Task InvokeMenuAsync(Button button, string id, Func<bool> invoked)
    {
        var menu = (MenuFlyout)button.Flyout;
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Opened(object? sender, object args) => opened.TrySetResult();
        void Closed(object? sender, object args) => closed.TrySetResult();
        menu.Opened += Opened;
        menu.Closed += Closed;
        try
        {
            Invoke(button);
            await UntilAsync(() => opened.Task.IsCompleted,
                () => $"{id}: loaded={button.IsLoaded}, enabled={button.IsEnabled}, visible={button.Visibility}, width={button.ActualWidth}, menuOwned={ReferenceEquals(menu, button.Flyout)}, origin={button.TransformToVisual(null).TransformPoint(default)}, root={button.XamlRoot.Size}");
            Invoke(menu.Items.Single(item => AutomationProperties.GetAutomationId(item) == id));
            await UntilAsync(invoked);
            menu.Hide();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            menu.Closed -= Closed;
            menu.Opened -= Opened;
            if (menu.IsOpen) menu.Hide();
        }
    }

    private sealed class Sessions(FakeContainerManagementService service, int shellCapacity = 5000) : IAsyncDisposable
    {
        internal ContainerListRuntime List { get; } = new(service);
        internal ContainerDetailsRuntime Details { get; } = new(service);
        internal ContainerLogsRuntime Logs { get; } = new(service);
        internal ContainerShellRuntime Shell { get; } = new(service, capacity: shellCapacity);
        internal ReactorComponentFixture Mount(Func<Container, Task<bool>>? confirm = null,
            Func<string, string>? resource = null, Func<ContainerBulkRequest, Task<bool>>? confirmStop = null) =>
            new(new ContainersComponent(List, Details, Logs, Shell,
                TableColumnLayoutCatalog.Create(TableLayoutPreset.Containers),
                resource ?? (key => key == "BtnMoreActions.Content" ? "\u2026" : $"localized:{key}"),
                confirm ?? (_ => Task.FromResult(false)), () => { }, () => { }, confirmStop));
        public async ValueTask DisposeAsync() =>
            await Task.WhenAll(List.ShutdownAsync(), Details.ShutdownAsync(), Logs.ShutdownAsync(), Shell.ShutdownAsync());
    }

    private sealed class PageFixture : IDisposable
    {
        private readonly ThemeResourceFixture _resources = new();
        private readonly Window _window;
        internal ContainersScreenHost Page { get; }
        internal Border Surface { get; } = new();
        internal PageFixture(Sessions sessions, Func<string, string>? resource = null,
            ContainerShellRuntime? terminal = null, Action? showTerminal = null, bool showWithoutActivation = false)
        {
            Page = new(sessions.List, sessions.Details, sessions.Logs, sessions.Shell,
                TableColumnLayoutCatalog.Create(TableLayoutPreset.Containers),
                resource ?? (key => key == "BtnMoreActions.Content" ? "\u2026" : $"localized:{key}"),
                () => { }, showTerminal ?? (() => { }), terminal);
            Surface.Child = Page;
            _window = new Window { Content = Surface };
            if (showWithoutActivation) _window.AppWindow.Show(false);
            else
            {
                _window.Activate();
                _window.AppWindow.Hide();
            }
        }
        internal void Resize(int width, int height) => _window.AppWindow.Resize(new(width, height));
        internal void ResizeDips(int width, int height)
        {
            double scale = Surface.XamlRoot.RasterizationScale;
            Resize((int)(width * scale), (int)(height * scale));
        }
        internal async Task CaptureAsync(string path)
        {
            var image = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await image.RenderAsync(Surface);
            byte[] pixels = (await image.GetPixelsAsync()).ToArray();
            Assert.IsGreaterThan(16, pixels.Distinct().Count(), "A blank capture is not visual evidence.");
            using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            global::Windows.Graphics.Imaging.BitmapEncoder encoder = await global::Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
                global::Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                (uint)image.PixelWidth, (uint)image.PixelHeight, 96, 96, pixels);
            await encoder.FlushAsync();
            stream.Seek(0);
            using System.IO.FileStream file = System.IO.File.Create(path);
            await stream.AsStreamForRead().CopyToAsync(file);
        }
        public void Dispose()
        {
            Page.Dispose();
            _window.Close();
            _resources.Dispose();
        }
    }
}

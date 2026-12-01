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
public sealed class ContainerShellComponentTests
{
    [UITestMethod]
    public Task Render_TwoHosts_SharesImmediateInputBusyAndOutputWithWindowOnlyClose() => RunOnUIThreadAsync(async () =>
    {
        var session = new FakeContainerExecSession { SendGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        int opened = 0, closed = 0;
        using var inline = ReactorComponentFixture.Create<ContainerShellComponent, ContainerShellProps>(new(runtime, key => $"localized:{key}",
            runtime.CloseAsync, () => opened++));
        using var popout = ReactorComponentFixture.Create<ContainerShellComponent, ContainerShellProps>(new(runtime, key => $"localized:{key}",
            () => { closed++; return Task.CompletedTask; }));
        await UntilAsync(() => Find<TextBox>(inline.Host, "TxtShellCommand") is not null &&
            Find<TextBox>(popout.Host, "ShellWindow_TxtShellCommand") is not null);
        TextBox first = Find<TextBox>(inline.Host, "TxtShellCommand")!;
        TextBox second = Find<TextBox>(popout.Host, "ShellWindow_TxtShellCommand")!;
        Assert.AreEqual("localized:TxtShellCommand.Header", first.Header);
        first.Text = "first";
        second.Text = " echo hi ";
        Invoke(Find<Button>(popout.Host, "ShellWindow_BtnSendShellCommand")!);
        await UntilAsync(() => session.Sent.Count == 1 &&
            Find<Button>(inline.Host, "BtnSendShellCommand")?.IsEnabled == false &&
            Find<Button>(popout.Host, "ShellWindow_BtnSendShellCommand")?.IsEnabled == false);
        Assert.AreEqual(" echo hi ", session.Sent[0]);
        first.Text = "next edit";
        session.SendGate.SetResult();
        await UntilAsync(() => first.Text == "next edit" && second.Text == "next edit" &&
            Find<Button>(popout.Host, "ShellWindow_BtnSendShellCommand")?.IsEnabled == true);
        await session.Output.Writer.WriteAsync("shared output");
        await UntilAsync(() => Descendants(inline.Host).OfType<TextBlock>().Any(text => text.Text == "shared output") &&
            Descendants(popout.Host).OfType<TextBlock>().Any(text => text.Text == "shared output"));
        Invoke(Find<Button>(inline.Host, "BtnOpenShellWindow")!);
        Assert.AreEqual(1, opened);
        Invoke(Find<Button>(popout.Host, "ShellWindow_BtnCloseShell")!);
        Assert.AreEqual(1, closed);
        Assert.AreEqual(0, session.CloseCount);
        inline.Dispose();
        ContainerShellState before = runtime.Store.GetSnapshot();
        first.Text = "detached";
        Assert.AreSame(before, runtime.Store.GetSnapshot());
        Assert.IsFalse(runtime.IsShuttingDown);
        await runtime.ShutdownAsync();
    });

    [UITestMethod]
    public Task Send_Failure_ShowsErrorRetainsInputAndInlineCloseDisconnects() => RunOnUIThreadAsync(async () =>
    {
        var session = new FakeContainerExecSession { SendException = new InvalidOperationException("send failed") };
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = session });
        await runtime.OpenAsync("a");
        using var fixture = ReactorComponentFixture.Create<ContainerShellComponent, ContainerShellProps>(new(runtime, key => key, runtime.CloseAsync, () => { }));
        await UntilAsync(() => Find<TextBox>(fixture.Host, "TxtShellCommand") is not null);
        Find<TextBox>(fixture.Host, "TxtShellCommand")!.Text = "retry me";
        Invoke(Find<Button>(fixture.Host, "BtnSendShellCommand")!);
        await UntilAsync(() => Find<InfoBar>(fixture.Host, "InfoBarShellError")?.IsOpen == true);
        Assert.AreEqual("send failed", Find<InfoBar>(fixture.Host, "InfoBarShellError")!.Message);
        Assert.AreEqual("retry me", Find<TextBox>(fixture.Host, "TxtShellCommand")!.Text);
        Assert.AreEqual(Visibility.Collapsed, Find<TextBlock>(fixture.Host, "TxtShellStatus")!.Visibility);
        Invoke(Find<Button>(fixture.Host, "BtnCloseShell")!);
        await UntilAsync(() => session.CloseCount == 1 &&
            Find<Border>(fixture.Host, "BrdShellPanel")?.Visibility == Visibility.Collapsed);
        Assert.IsFalse(runtime.Store.GetSnapshot().IsConnected);
        await runtime.ShutdownAsync();
    });

    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);
    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
}

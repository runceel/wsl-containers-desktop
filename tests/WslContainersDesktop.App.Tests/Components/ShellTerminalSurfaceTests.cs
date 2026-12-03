using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App_Tests.Fakes;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ShellTerminalSurfaceTests
{
    [UITestMethod]
    public Task Move_TwoNativeWindows_PreservesSingleEmulatorAndPartialVtParser() => RunOnUIThreadAsync(async () =>
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            Assert.Inconclusive("WebView2 requires STA; this test runner's UI dispatcher is not STA. Run the packaged UI gate.");
        var port = new FakeContainerExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = port }, terminalMode: true);
        var firstGrid = new Grid();
        var secondGrid = new Grid();
        using var first = new ShellTerminalSurface(runtime, key => key);
        using var second = new ShellTerminalSurface(runtime, key => key);
        first.Apply(firstGrid);
        second.Apply(secondGrid);
        var firstWindow = new Window { Content = firstGrid };
        var secondWindow = new Window { Content = secondGrid };
        try
        {
            firstWindow.Activate();
            await runtime.OpenAsync("fake");
            await UntilAsync(() => firstGrid.Children.OfType<WebView2>().FirstOrDefault()?.CoreWebView2 is not null,
                () => runtime.Store.GetSnapshot().StatusMessage ?? "");
            WebView2 web = firstGrid.Children.OfType<WebView2>().Single();
            await UntilScriptAsync(web, "typeof term !== 'undefined'");
            await port.Output.Writer.WriteAsync("\u001b[31mBEFORE-日本\r\n\u001b[");
            await UntilScriptAsync(web, "term.buffer.active.getLine(0).translateToString(true) === 'BEFORE-日本'");
            secondWindow.Activate();
            await UntilAsync(() => secondGrid.Children.Contains(web));
            Assert.IsFalse(firstGrid.Children.Contains(web));
            firstGrid.Width = 450;
            firstGrid.UpdateLayout();
            await Task.Delay(50);
            Assert.IsTrue(secondGrid.Children.Contains(web), "Resizing an inactive slot must not take the terminal from its owner.");
            await port.Output.Writer.WriteAsync("32mAFTER-MOVE");
            await UntilScriptAsync(web, "term.buffer.active.getLine(1).translateToString(true) === 'AFTER-MOVE'");
            Assert.AreEqual("2", await web.CoreWebView2.ExecuteScriptAsync("term.buffer.active.getLine(1).getCell(0).getFgColor()"));
            await web.CoreWebView2.ExecuteScriptAsync("enqueue('\\u001b[A\\t\\u0003\\u0004\\r')");
            await UntilAsync(() => port.Sent.Count > 0);
            Assert.AreEqual("\u001b[A\t\u0003\u0004\r", port.Sent.Single());
            await UntilScriptAsync(web, "sending === false");
            second.Dispose();
            first.Dispose();
            first.Apply(firstGrid);
            firstWindow.Activate();
            await UntilAsync(() => firstGrid.Children.Contains(web));
            await UntilScriptAsync(web, "term.buffer.active.getLine(1).translateToString(true) === 'AFTER-MOVE'");
            Assert.AreEqual(0, port.CloseCount);
        }
        finally
        {
            await runtime.ShutdownAsync();
            firstWindow.Close();
            secondWindow.Close();
        }
    });

    private static async Task UntilScriptAsync(WebView2 web, string expression)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (await web.CoreWebView2.ExecuteScriptAsync(expression) != "true")
            await Task.Delay(20, timeout.Token);
    }
}

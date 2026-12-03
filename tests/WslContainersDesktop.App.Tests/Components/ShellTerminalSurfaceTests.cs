using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Text;
using global::Windows.Graphics;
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
    public Func<string, nint, Task>? NativeCheckpoint { get; set; }

    [UITestMethod]
    public Task Move_TwoNativeWindows_PreservesSingleEmulatorAndPartialVtParser() => RunOnUIThreadAsync(async () =>
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            Assert.Inconclusive("WebView2 requires STA; this test runner's UI dispatcher is not STA. Run the packaged UI gate.");
        var port = new FakeContainerExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = port }, terminalMode: true);
        Grid firstGrid = CreateHost();
        Grid secondGrid = CreateHost();
        using var first = new ShellTerminalSurface(runtime, key => key);
        using var second = new ShellTerminalSurface(runtime, key => key);
        first.Apply(firstGrid);
        second.Apply(secondGrid);
        var firstWindow = new Window { Title = "Terminal regression inline", Content = CreateWindowContent(firstGrid) };
        var secondWindow = new Window { Title = "Terminal regression popout", Content = CreateWindowContent(secondGrid) };
        firstWindow.AppWindow.Resize(new SizeInt32(800, 600));
        secondWindow.AppWindow.Resize(new SizeInt32(800, 600));
        bool secondClosed = false;
        try
        {
            firstWindow.Activate();
            await runtime.OpenAsync("fake");
            await UntilAsync(() => firstGrid.IsLoaded && firstGrid.ActualWidth > 0);
            TerminalSurfaceOwner owner = TerminalSurfaceOwner.For(runtime, key => key);
            owner.Attach(firstGrid);
            await UntilAsync(() => owner.Core is not null,
                () => $"{runtime.Store.GetSnapshot().StatusMessage}; loaded={firstGrid.IsLoaded}, size={firstGrid.ActualWidth}x{firstGrid.ActualHeight}, children={firstGrid.Children.Count}");
            CoreWebView2 web = owner.Core!;
            await UntilScriptAsync(web, "typeof term !== 'undefined'");
            await port.Output.Writer.WriteAsync("\u001b[31mBEFORE-日本\r\n\u001b[");
            await UntilScriptAsync(web, "term.buffer.active.getLine(0).translateToString(true) === 'BEFORE-日本'");
            secondWindow.Activate();
            await UntilAsync(() => secondGrid.IsLoaded && secondGrid.ActualWidth > 0);
            owner.Attach(secondGrid);
            await UntilAsync(() => owner.Owns(secondGrid));
            Assert.AreSame(web, owner.Core);
            Assert.AreEqual(owner.HostWindow, owner.ParentWindow);
            Assert.AreEqual(WinRT.Interop.WindowNative.GetWindowHandle(secondWindow), GetAncestor(owner.ParentWindow, 2));
            firstGrid.Width = 450;
            firstGrid.UpdateLayout();
            await Task.Delay(50);
            Assert.IsTrue(owner.Owns(secondGrid), "Resizing an inactive slot must not take the terminal from its owner.");
            firstGrid.Visibility = Visibility.Collapsed;
            await port.Output.Writer.WriteAsync("32mAFTER-MOVE");
            await UntilScriptAsync(web, "term.buffer.active.getLine(1).translateToString(true) === 'AFTER-MOVE'");
            Assert.AreEqual("2", await web.ExecuteScriptAsync("term.buffer.active.getLine(1).getCell(0).getFgColor()"));
            await UntilAsync(() => owner.IsVisible,
                () => $"Popout visibility: root={secondGrid.XamlRoot.IsHostVisible}; {runtime.Store.GetSnapshot().StatusMessage}");
            nint foregroundBeforeFocus = GetForegroundWindow();
            owner.Focus();
            await UntilScriptAsync(web, "document.hasFocus()");
            await UntilAsync(() => GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(secondWindow),
                () => $"Popout focus: before={foregroundBeforeFocus}; after={DescribeWindow(GetForegroundWindow())}; " +
                    $"parentRoot={GetAncestor(owner.ParentWindow, 2)}");
            Assert.AreEqual(WinRT.Interop.WindowNative.GetWindowHandle(secondWindow), GetForegroundWindow(),
                $"Focusing the popout terminal must not activate its original main window. " +
                $"Before={foregroundBeforeFocus}; after={WindowTitle(GetForegroundWindow())}; " +
                $"main={WinRT.Interop.WindowNative.GetWindowHandle(firstWindow)}; " +
                $"parentRoot={GetAncestor(owner.ParentWindow, 2)}");
            await web.ExecuteScriptAsync($"chrome.webview.postMessage({{kind:'escape',session:{runtime.TerminalSessionId}}})");
            await UntilScriptAsync(web, "!document.hasFocus()");
            Assert.AreEqual(WinRT.Interop.WindowNative.GetWindowHandle(secondWindow), GetForegroundWindow());
            owner.Focus();
            await UntilScriptAsync(web, "document.hasFocus()");
            if (NativeCheckpoint is { } popoutCheckpoint)
                await popoutCheckpoint("popout", WinRT.Interop.WindowNative.GetWindowHandle(secondWindow));
            await web.ExecuteScriptAsync("enqueue('\\u001b[A\\t\\u0003\\u0004\\r')");
            await UntilAsync(() => port.Sent.Count > 0);
            Assert.AreEqual("\u001b[A\t\u0003\u0004\r", port.Sent.Single());
            await UntilScriptAsync(web, "sending === false");
            second.Dispose();
            secondWindow.Close();
            secondClosed = true;
            firstGrid.Visibility = Visibility.Visible;
            firstWindow.Activate();
            await UntilAsync(() => owner.Owns(firstGrid) && owner.IsVisible,
                () => $"Restored inline slot: loaded={firstGrid.IsLoaded}; attached={TerminalNativeWindow.IsAttached(firstGrid)}; " +
                    $"root={firstGrid.XamlRoot.IsHostVisible}; {owner.LayoutDiagnostic}");
            Assert.AreSame(web, owner.Core);
            Assert.AreEqual(owner.HostWindow, owner.ParentWindow);
            Assert.AreEqual(WinRT.Interop.WindowNative.GetWindowHandle(firstWindow), GetAncestor(owner.ParentWindow, 2));
            await UntilAsync(() => owner.IsVisible,
                () => $"Inline visibility: root={firstGrid.XamlRoot.IsHostVisible}; {owner.LayoutDiagnostic}; {runtime.Store.GetSnapshot().StatusMessage}");
            owner.Focus();
            await UntilScriptAsync(web, "document.hasFocus()");
            await UntilAsync(() => GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(firstWindow),
                () => $"Return focus: after={DescribeWindow(GetForegroundWindow())}; " +
                    $"parentRoot={GetAncestor(owner.ParentWindow, 2)}; main={WinRT.Interop.WindowNative.GetWindowHandle(firstWindow)}; " +
                    $"popout={WinRT.Interop.WindowNative.GetWindowHandle(secondWindow)}");
            Assert.AreEqual(WinRT.Interop.WindowNative.GetWindowHandle(firstWindow), GetForegroundWindow(),
                $"Return focus: after={WindowTitle(GetForegroundWindow())}; parentRoot={GetAncestor(owner.ParentWindow, 2)}; " +
                $"popout={WinRT.Interop.WindowNative.GetWindowHandle(secondWindow)}");
            await UntilScriptAsync(web, "term.buffer.active.getLine(1).translateToString(true) === 'AFTER-MOVE'");
            if (NativeCheckpoint is { } inlineCheckpoint)
                await inlineCheckpoint("inline", WinRT.Interop.WindowNative.GetWindowHandle(firstWindow));
            first.Dispose();
            firstGrid = CreateHost();
            firstWindow.Content = CreateWindowContent(firstGrid);
            first.Apply(firstGrid);
            await UntilAsync(() => firstGrid.IsLoaded && owner.Owns(firstGrid));
            Assert.AreSame(web, owner.Core);
            await UntilScriptAsync(web, "term.buffer.active.getLine(1).translateToString(true) === 'AFTER-MOVE'");
            secondGrid = CreateHost();
            second.Apply(secondGrid);
            secondWindow = new Window { Title = "Terminal regression popout", Content = CreateWindowContent(secondGrid) };
            secondClosed = false;
            secondWindow.Activate();
            await UntilAsync(() => owner.Owns(secondGrid) && owner.IsVisible);
            await Task.Delay(50);
            Assert.IsTrue(owner.Owns(secondGrid), "The still-visible inline slot must not steal an active popout.");
            second.Dispose();
            secondWindow.Close();
            secondClosed = true;
            await UntilAsync(() => owner.Owns(firstGrid) && owner.IsVisible,
                () => "A still-visible inline slot must reclaim a parked terminal after popout close.");
            Assert.AreSame(web, owner.Core);
            owner.Focus();
            await UntilScriptAsync(web, "document.hasFocus()");
            Assert.AreEqual(WinRT.Interop.WindowNative.GetWindowHandle(firstWindow), GetForegroundWindow());
            Assert.AreEqual(0, port.CloseCount);
        }
        finally
        {
            await runtime.ShutdownAsync();
            firstWindow.Close();
            if (!secondClosed) secondWindow.Close();
        }
    }, TimeSpan.FromSeconds(NativeCheckpoint is null ? 30 : 90));

    private static Grid CreateHost()
    {
        var host = new Grid { MinWidth = 400, MinHeight = 240 };
        host.Children.Add(new TextBlock { Text = "Terminal shared with the other window." });
        return host;
    }

    private static Grid CreateWindowContent(Grid host)
    {
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.White) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(new Button { Content = "Before terminal" });
        Grid.SetRow(host, 1);
        root.Children.Add(host);
        return root;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int length);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder text, int length);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);

    private static string WindowTitle(nint window)
    {
        var title = new StringBuilder(256);
        GetWindowText(window, title, title.Capacity);
        return title.ToString();
    }

    private static string DescribeWindow(nint window)
    {
        var className = new StringBuilder(256);
        GetClassName(window, className, className.Capacity);
        return $"{window}, '{WindowTitle(window)}', class={className}, root={GetAncestor(window, 2)}";
    }

    private static async Task UntilScriptAsync(CoreWebView2 web, string expression)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (await web.ExecuteScriptAsync(expression) != "true")
            await Task.Delay(20, timeout.Token);
    }
}

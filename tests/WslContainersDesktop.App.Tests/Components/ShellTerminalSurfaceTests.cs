using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using Microsoft.Web.WebView2.Core;
using WslContainersDesktop_App.Hosting;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Windows;
using WslContainersDesktop_App_Tests.Fakes;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Components;

[TestClass]
[DoNotParallelize]
public sealed class ShellTerminalSurfaceTests
{
    public Func<string, nint, Task>? NativeCheckpoint { get; set; }
    public Func<string, nint, string, Task>? NativeInput { get; set; }

    [UITestMethod]
    public Task Hide_Reopen_WithoutInput_PreservesParserAndSameDomUntilFinalClose() => RunOnUIThreadAsync(async () =>
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            Assert.Inconclusive("WebView2 requires STA; run the packaged state-only gate.");
        nint foreground = GetForegroundWindow();
        var port = new FakeContainerExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = port }, terminalMode: true);
        var host = new Grid();
        using var surface = new ShellTerminalSurface(runtime, key => key);
        surface.Apply(host);
        var main = new Window { Title = "Terminal state regression main", Content = new Grid() };
        var terminal = new Window { Title = "Terminal state regression (no input)", Content = CreateWindowContent(host) };
        terminal.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(800, 600));
        bool mainClosed = false, terminalClosed = false;
        main.Closed += (_, _) => mainClosed = true;
        terminal.Closed += (_, _) => terminalClosed = true;
        var lifetime = new ApplicationWindowLifetime(runtime.ShutdownAsync,
            (_, error) => Task.FromException(error), (_, error) => throw error);
        lifetime.Register(main, () => { });
        lifetime.Register(terminal, surface.Dispose, retainOnClose: true);
        try
        {
            // Mount while hidden so initialization cannot request native focus.
            terminal.AppWindow.Show(activateWindow: false);
            terminal.AppWindow.Hide();
            await runtime.OpenAsync("fake");
            TerminalSurfaceOwner owner = TerminalSurfaceOwner.For(runtime, key => key);
            await UntilAsync(() => owner.Core is not null,
                () => runtime.Store.GetSnapshot().StatusMessage ?? "Waiting for hidden standard WebView2.");
            CoreWebView2 web = owner.Core!;
            await UntilScriptAsync(web, "typeof term !== 'undefined' && session !== 0");
            await web.ExecuteScriptAsync("window.stateGateMarker = {}");
            terminal.AppWindow.Show(activateWindow: false);
            await port.Output.Writer.WriteAsync("\u001b[31mBEFORE-日本\r\n\u001b[");
            await UntilScriptAsync(web, "term.buffer.active.getLine(0).translateToString(true) === 'BEFORE-日本'");
            terminal.AppWindow.Hide();
            await port.Output.Writer.WriteAsync("32mAFTER-HIDE");
            await UntilScriptAsync(web, "term.buffer.active.getLine(1).translateToString(true) === 'AFTER-HIDE'");
            terminal.AppWindow.Show(activateWindow: false);
            Assert.AreSame(web, owner.Core);
            Assert.AreEqual("true", await web.ExecuteScriptAsync("!!window.stateGateMarker"));
            Assert.AreEqual("2", await web.ExecuteScriptAsync("term.buffer.active.getLine(1).getCell(0).getFgColor()"));
            await port.Output.Writer.WriteAsync("\u001b[?1049h\u001b[HALT-SCREEN");
            await UntilScriptAsync(web, "term.buffer.active.type === 'alternate' && term.buffer.active.getLine(0).translateToString(true).includes('ALT-SCREEN')");
            terminal.AppWindow.Hide();
            terminal.AppWindow.Show(activateWindow: false);
            Assert.AreSame(web, owner.Core);
            await UntilScriptAsync(web, "!!window.stateGateMarker && term.buffer.active.type === 'alternate' && term.buffer.active.getLine(0).translateToString(true).includes('ALT-SCREEN')");
            int columns = int.Parse(await web.ExecuteScriptAsync("term.cols"));
            terminal.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(1000, 700));
            await UntilScriptAsync(web, $"term.cols !== {columns}");
            int resizedColumns = int.Parse(await web.ExecuteScriptAsync("term.cols"));
            await UntilAsync(() => port.Resizes.Any(size => size.Columns == resizedColumns));
            Assert.HasCount(0, port.Sent, "This gate must not synthesize terminal input.");
            Assert.AreEqual(0, port.CloseCount);
            await lifetime.RequestCloseAsync(main);
            Assert.IsTrue(mainClosed);
            Assert.IsFalse(runtime.IsShuttingDown);
            main = new Window { Title = "Terminal state replacement main", Content = new Grid() };
            mainClosed = false;
            main.Closed += (_, _) => mainClosed = true;
            lifetime.Register(main, () => { });
            main.AppWindow.Show(activateWindow: false);
            await lifetime.RequestCloseAsync(terminal);
            Assert.IsFalse(terminalClosed);
            Assert.AreSame(web, owner.Core);
            await lifetime.RequestCloseAsync(main);
            Assert.IsTrue(mainClosed && terminalClosed, "Final close must also release the hidden terminal.");
            Assert.AreEqual(1, port.CloseCount);
            Assert.AreEqual(foreground, GetForegroundWindow(), "The state-only gate must not change foreground focus.");
        }
        finally
        {
            await runtime.ShutdownAsync();
            if (!mainClosed) main.AppWindow.Destroy();
            if (!terminalClosed) terminal.AppWindow.Destroy();
        }
    }, TimeSpan.FromSeconds(60));

    [UITestMethod]
    public Task Hide_Reopen_PreservesEmulatorInputAndPartialVtUntilLastVisibleWindowCloses() => RunOnUIThreadAsync(async () =>
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA || NativeInput is null)
            Assert.Inconclusive("Run the packaged STA input gate with its guarded native input callback.");
        var port = new FakeContainerExecSession();
        var runtime = new ContainerShellRuntime(new FakeContainerManagementService { ExecSession = port }, terminalMode: true);
        var host = new Grid();
        using var surface = new ShellTerminalSurface(runtime, key => key);
        surface.Apply(host);
        var main = new Window { Title = "Terminal regression main", Content = new Button { Content = "Main" } };
        var terminal = new Window { Title = "Terminal regression dedicated", Content = CreateWindowContent(host) };
        terminal.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(800, 600));
        bool mainClosed = false, terminalClosed = false;
        main.Closed += (_, _) => mainClosed = true;
        terminal.Closed += (_, _) => terminalClosed = true;
        var lifetime = new ApplicationWindowLifetime(runtime.ShutdownAsync,
            (_, error) => Task.FromException(error), (_, error) => throw error);
        lifetime.Register(main, () => { });
        lifetime.Register(terminal, surface.Dispose, retainOnClose: true);
        try
        {
            main.Activate();
            lifetime.Show(terminal);
            await runtime.OpenAsync("fake");
            TerminalSurfaceOwner owner = TerminalSurfaceOwner.For(runtime, key => key);
            await UntilAsync(() => owner.Core is not null,
                () => runtime.Store.GetSnapshot().StatusMessage ?? "Waiting for standard WebView2.");
            CoreWebView2 web = owner.Core!;
            await UntilScriptAsync(web, "typeof term !== 'undefined' && session !== 0");
            await CheckNativeInputAsync("dedicated", terminal, web, port);
            if (NativeCheckpoint is { } first) await first("dedicated", Handle(terminal));

            await port.Output.Writer.WriteAsync("\u001b[31mBEFORE-日本\r\n\u001b[");
            await UntilScriptAsync(web, "term.buffer.active.getLine(0).translateToString(true) === 'BEFORE-日本'");
            await lifetime.RequestCloseAsync(terminal);
            Assert.IsFalse(terminalClosed);
            lifetime.Show(main);
            await port.Output.Writer.WriteAsync("32mAFTER-HIDE");
            await UntilScriptAsync(web, "term.buffer.active.getLine(1).translateToString(true) === 'AFTER-HIDE'");
            Assert.AreEqual(Handle(main), GetForegroundWindow(), "A hidden terminal must not steal main focus.");
            lifetime.Show(terminal);
            Assert.AreSame(web, owner.Core);
            Assert.AreEqual("2", await web.ExecuteScriptAsync("term.buffer.active.getLine(1).getCell(0).getFgColor()"));

            await port.Output.Writer.WriteAsync("\u001b[?1049h\u001b[HALT-SCREEN");
            await UntilScriptAsync(web, "term.buffer.active.type === 'alternate' && term.buffer.active.getLine(0).translateToString(true).includes('ALT-SCREEN')");
            await lifetime.RequestCloseAsync(terminal);
            lifetime.Show(main);
            lifetime.Show(terminal);
            Assert.AreSame(web, owner.Core);
            await UntilScriptAsync(web, "term.buffer.active.type === 'alternate' && term.buffer.active.getLine(0).translateToString(true).includes('ALT-SCREEN')");
            int columns = int.Parse(await web.ExecuteScriptAsync("term.cols"));
            terminal.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(1000, 700));
            await UntilScriptAsync(web, $"term.cols !== {columns}");
            int resizedColumns = int.Parse(await web.ExecuteScriptAsync("term.cols"));
            await UntilAsync(() => port.Resizes.Any(size => size.Columns == resizedColumns));
            await CheckNativeInputAsync("reopened", terminal, web, port);
            if (NativeCheckpoint is { } second) await second("reopened", Handle(terminal));
            Assert.AreEqual(0, port.CloseCount);
            await lifetime.RequestCloseAsync(main);
            Assert.IsTrue(mainClosed);
            Assert.IsFalse(runtime.IsShuttingDown, "The remaining visible terminal owns application lifetime.");
            main = new Window { Title = "Terminal regression replacement main", Content = new Grid() };
            mainClosed = false;
            main.Closed += (_, _) => mainClosed = true;
            lifetime.Register(main, () => { });
            lifetime.Show(main);
            await lifetime.RequestCloseAsync(terminal);
            Assert.IsFalse(terminalClosed);
            Assert.AreSame(web, owner.Core);
            await lifetime.RequestCloseAsync(main);
            Assert.IsTrue(terminalClosed);
            Assert.IsTrue(mainClosed, "The last visible main window must close its hidden terminal too.");
            Assert.AreEqual(1, port.CloseCount);
        }
        finally
        {
            await runtime.ShutdownAsync();
            if (!mainClosed) main.AppWindow.Destroy();
            if (!terminalClosed) terminal.AppWindow.Destroy();
        }
    }, TimeSpan.FromSeconds(150));

    private async Task CheckNativeInputAsync(string phase, Window window, CoreWebView2 web, FakeContainerExecSession port)
    {
        if (NativeInput is null) return;
        int start = port.Sent.Count;
        await NativeInput(phase, Handle(window), "pointer");
        await web.ExecuteScriptAsync(
            "window.nativeKeyEvents=[];if(!window.nativeKeyObserver){window.nativeKeyObserver=e=>nativeKeyEvents.push({key:e.key,trusted:e.isTrusted});document.addEventListener('keydown',nativeKeyObserver,{capture:true});}");
        string expected = "";
        foreach ((string key, string text) in new[] { ("a", "a"), ("b", "b"), ("c", "c"), ("enter", "\r"),
            ("up", "\u001b[A"), ("tab", "\t"), ("ctrl+c", "\u0003") })
        {
            await NativeInput(phase, Handle(window), key);
            expected += text;
            string dom = await web.ExecuteScriptAsync("JSON.stringify({focus:document.hasFocus(),events:nativeKeyEvents})");
            await UntilAsync(() => string.Concat(port.Sent.Skip(start)) == expected,
                () => $"Native {phase} {key}: received={System.Text.Json.JsonSerializer.Serialize(string.Concat(port.Sent.Skip(start)))}; " +
                    $"OS focus={DescribeFocus()}; DOM={dom}");
        }
        Assert.AreEqual("true", await web.ExecuteScriptAsync("nativeKeyEvents.some(e=>e.trusted && e.key==='Enter')"),
            "Keyboard input must originate in native events, not a JS terminal or bridge call.");
        Assert.AreEqual(Handle(window), GetForegroundWindow());
    }

    private static UIElement CreateWindowContent(Grid host)
    {
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.White) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(new Button { Content = "Before terminal" });
        Grid.SetRow(host, 1);
        root.Children.Add(host);
        return root;
    }

    private static nint Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    private static string DescribeFocus()
    {
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(0, ref info)) return $"GetGUIThreadInfo failed: {Marshal.GetLastWin32Error()}";
        var result = new StringBuilder();
        for (nint window = info.Focus; window != 0; window = GetParent(window))
        {
            var name = new StringBuilder(100);
            GetClassName(window, name, name.Capacity);
            result.Append($"{window}:{name}; ");
        }
        return result.ToString();
    }

    private static async Task UntilScriptAsync(CoreWebView2 web, string expression)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (await web.ExecuteScriptAsync(expression) != "true")
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(10))
            {
                string state = await web.ExecuteScriptAsync(
                    "JSON.stringify({hidden:document.hidden,session,buffer:term.buffer.active.type,cursorY:term.buffer.active.cursorY,lines:[0,1,2].map(n=>term.buffer.active.getLine(n)?.translateToString(true))})");
                Assert.Fail($"Timed out waiting for {expression}. State: {state}");
            }
            await Task.Delay(20);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern nint GetParent(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder text, int length);
}

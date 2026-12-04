using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using WslContainersDesktop_App;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.Navigation;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Windows;
using WslContainersDesktop_App_Tests.Fakes;
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Windows;

[TestClass]
[DoNotParallelize]
public sealed class WindowThemeTests
{
    [UITestMethod]
    [DataRow("main")]
    [DataRow("shell")]
    [DataRow("logs")]
    public Task Caption_WindowThemeChanges_FollowsActualThemeAndDetachesOnRelease(string kind) => RunOnUIThreadAsync(async () =>
    {
        using var resources = new ThemeResourceFixture();
        var service = new FakeContainerManagementService();
        var shell = new ContainerShellRuntime(service);
        var logs = new ContainerLogsRuntime(service);
        var navigation = new NavigationSession();
        var routes = Enum.GetValues<NavigationPageKey>().ToDictionary(key => key,
            key => (Func<Element>)(() => Microsoft.UI.Reactor.Factories.TextBlock($"screen:{key}")));
        Window window = kind switch
        {
            "main" => new MainWindow(navigation, new ShellComponent(navigation, routes, key => key), key => key),
            "shell" => new ShellWindow(shell, key => key),
            _ => new LogsWindow(logs, key => key),
        };
        var root = (FrameworkElement)window.Content;
        try
        {
            root.RequestedTheme = ElementTheme.Light;
            window.AppWindow.Show(false);
            await UntilAsync(() => root.IsLoaded && root.ActualTheme == ElementTheme.Light &&
                window.AppWindow.TitleBar.PreferredTheme == TitleBarTheme.Light);
            Assert.AreEqual(TitleBarTheme.Light, window.AppWindow.TitleBar.PreferredTheme);
            TitleBar title = Descendants(root).OfType<TitleBar>().Single();
            Assert.AreEqual(((SolidColorBrush)title.Foreground).Color, window.AppWindow.TitleBar.ButtonInactiveForegroundColor);
            await CaptureIfRequestedAsync(window, $"{kind}-light");
            root.RequestedTheme = ElementTheme.Dark;
            await UntilAsync(() => root.ActualTheme == ElementTheme.Dark &&
                window.AppWindow.TitleBar.PreferredTheme == TitleBarTheme.Dark);
            Assert.AreEqual(TitleBarTheme.Dark, window.AppWindow.TitleBar.PreferredTheme);
            Assert.AreEqual(((SolidColorBrush)title.Foreground).Color, window.AppWindow.TitleBar.ButtonInactiveForegroundColor);
            await CaptureIfRequestedAsync(window, $"{kind}-dark");
            root.RequestedTheme = ElementTheme.Light;
            await UntilAsync(() => root.ActualTheme == ElementTheme.Light &&
                window.AppWindow.TitleBar.PreferredTheme == TitleBarTheme.Light);
            Assert.AreEqual(TitleBarTheme.Light, window.AppWindow.TitleBar.PreferredTheme);
            Assert.IsNull(window.AppWindow.TitleBar.ButtonForegroundColor);
            Assert.IsNull(window.AppWindow.TitleBar.ButtonHoverForegroundColor);
            Assert.IsNull(window.AppWindow.TitleBar.ButtonPressedForegroundColor);
            Assert.IsNull(window.AppWindow.TitleBar.ButtonHoverBackgroundColor);
            Assert.IsNull(window.AppWindow.TitleBar.ButtonPressedBackgroundColor);
            var foreground = new SolidColorBrush(((SolidColorBrush)title.Foreground).Color);
            title.Foreground = foreground;
            global::Windows.UI.Color changed = foreground.Color;
            changed.R ^= 0xff;
            foreground.Color = changed;
            Assert.AreEqual(changed, window.AppWindow.TitleBar.ButtonInactiveForegroundColor,
                "A changing semantic resource brush must refresh native caption colors too.");
            title.ClearValue(Control.ForegroundProperty);
            Assert.AreEqual(((SolidColorBrush)title.Foreground).Color, window.AppWindow.TitleBar.ButtonInactiveForegroundColor);
            global::Windows.UI.Color? releasedForeground = window.AppWindow.TitleBar.ButtonInactiveForegroundColor;
            switch (window)
            {
                case MainWindow main: main.ReleaseUi(); break;
                case ShellWindow terminal: terminal.ReleaseUi(); break;
                case LogsWindow logWindow: logWindow.ReleaseUi(); break;
            }
            root.RequestedTheme = ElementTheme.Dark;
            await UntilAsync(() => root.ActualTheme == ElementTheme.Dark);
            Assert.AreEqual(TitleBarTheme.Light, window.AppWindow.TitleBar.PreferredTheme,
                "A released host must no longer update native chrome.");
            Assert.AreEqual(releasedForeground, window.AppWindow.TitleBar.ButtonInactiveForegroundColor);
        }
        finally
        {
            window.Close();
            await Task.WhenAll(shell.ShutdownAsync(), logs.ShutdownAsync());
        }
    }, TimeSpan.FromSeconds(150));

    private static async Task CaptureIfRequestedAsync(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("HAKONEXA_CAPTION_CAPTURE_DIRECTORY") is not string directory) return;
        var metadata = new
        {
            ProcessId = Environment.ProcessId,
            WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(window).ToInt64(),
        };
        await File.WriteAllTextAsync(Path.Combine(directory, name + ".json"),
            System.Text.Json.JsonSerializer.Serialize(metadata));
        string captured = Path.Combine(directory, name + ".captured");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        while (!File.Exists(captured)) await Task.Delay(50, timeout.Token);
    }
}

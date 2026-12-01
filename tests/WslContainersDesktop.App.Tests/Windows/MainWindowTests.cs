using Microsoft.UI.Reactor;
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
using WslContainersDesktop_App_Tests.Testing;
using static WslContainersDesktop_App_Tests.Testing.NativeUiTest;

namespace WslContainersDesktop_App_Tests.Windows;

[TestClass]
[DoNotParallelize]
public sealed class MainWindowTests
{
    [UITestMethod]
    public Task Window_ReactorShell_KeepsNativeChromeNavigatesAndReleasesClosedRoot() => RunOnUIThreadAsync(async () =>
    {
        using var resources = new ThemeResourceFixture();
        var navigation = new NavigationSession();
        int renders = 0;
        var routes = Enum.GetValues<NavigationPageKey>().ToDictionary(key => key, key => (Func<Element>)(() =>
        {
            renders++;
            return Factories.TextBlock($"screen:{key}");
        }));
        var window = new MainWindow(navigation, new ShellComponent(navigation, routes, key => key), key => $"localized:{key}");
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        window.Activate();
        window.AppWindow.Hide();
        try
        {
            await UntilAsync(() => Descendants(window.Content).OfType<NavigationView>().Any());
            NavigationView view = Descendants(window.Content).OfType<NavigationView>().Single();
            Assert.AreEqual("localized:MainWindow.Title", window.Title);
            Assert.IsTrue(window.ExtendsContentIntoTitleBar);
            Assert.IsInstanceOfType<MicaBackdrop>(window.SystemBackdrop);
            Assert.AreEqual(TitleBarHeightOption.Tall, window.AppWindow.TitleBar.PreferredHeightOption);
            Assert.AreEqual(48, ((Grid)window.Content).RowDefinitions[0].Height.Value);
            TitleBar title = Descendants(window.Content).OfType<TitleBar>().Single();
            Assert.AreEqual(window.Title, title.Title);
            Assert.IsTrue(title.IsPaneToggleButtonVisible);
            Assert.IsFalse(title.IsBackButtonVisible);
            Assert.IsInstanceOfType<ImageIconSource>(title.IconSource);
            navigation.NavigateTo(NavigationPageKey.Settings);
            await UntilAsync(() => Descendants(view).OfType<TextBlock>().Any(text => text.Text == "screen:Settings"));
            Assert.AreSame(view.MenuItems[5], view.SelectedItem);
            Assert.HasCount(0, Descendants(window.Content).OfType<Frame>().ToArray());
            window.Close();
            await UntilAsync(() => closed);
            int closedRenders = renders;
            navigation.NavigateTo(NavigationPageKey.Images);
            await Task.Delay(60);
            Assert.AreEqual(closedRenders, renders);
        }
        finally { if (!closed) window.Close(); }
    });
}

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using WslContainersDesktop_App.Windows;

namespace WslContainersDesktop_App;

public sealed partial class MainWindow : Window
{
    private readonly NavigationSession _navigation;
    private readonly WindowCaptionTheme _captionTheme;
    private bool _uiReleased;

    /// <summary>Hosts the Reactor shell inside the existing native window chrome.</summary>
    public MainWindow(NavigationSession navigation, ShellComponent shell, Func<string, string> resource)
    {
        _navigation = navigation;
        InitializeComponent();

        Title = resource("MainWindow.Title");
        AppTitleBar.Title = Title;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        _captionTheme = new(AppWindow.TitleBar, AppTitleBar);

        ShellHost.Mount(shell);
        Closed += MainWindow_Closed;
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        Closed -= MainWindow_Closed;
        ReleaseUi();
    }

    /// <summary>Detaches mounted UI before joining the application's terminal operations.</summary>
    public void ReleaseUi()
    {
        if (_uiReleased) return;
        _uiReleased = true;
        _captionTheme.Dispose();
        ShellHost.Dispose();
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        _navigation.SetPaneOpen(!_navigation.Store.GetSnapshot().IsPaneOpen);
    }
}

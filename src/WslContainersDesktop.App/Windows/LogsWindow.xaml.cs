// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Windows;

/// <summary>
/// ログの共有sessionをReactorで表示するnative Window。
/// </summary>
/// <remarks>
/// タイトルバーの閉じるボタン・ウィンドウ内のCloseボタンのどちらでこのウィンドウを閉じても、
/// ログ追跡自体は停止しない(このウィンドウを閉じる操作は「このウィンドウを閉じるだけ」であり、
/// ログ追跡の停止とは意図的に分離している)。ログ追跡を停止するには、小さいログパネル側の
/// <see cref="ContainerLogsRuntime.CloseAsync"/>に配線されたCloseボタンを使う。
/// </remarks>
public sealed partial class LogsWindow : Window
{
    private const int DefaultWidthInDips = 1000;
    private const int DefaultHeightInDips = 700;
    private bool _uiReleased;
    private readonly WindowCaptionTheme _captionTheme;

    /// <summary>Creates a native host for the shared log reader.</summary>
    public LogsWindow(ContainerLogsRuntime runtime, Func<string, string>? resource = null,
        Func<Window, Task>? requestClose = null)
    {
        InitializeComponent();

        Title = resource?.Invoke("LogsWindow.Title")
            ?? new global::Windows.ApplicationModel.Resources.ResourceLoader().GetString("LogsWindow.Title");
        LogsWindowTitleBar.Title = Title;

        // MainWindowと同じ、アプリアイコン付きのカスタムTitleBarをTall高さで表示する。
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(LogsWindowTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        _captionTheme = new(AppWindow.TitleBar, LogsWindowTitleBar);

        // DPIスケールはXamlRootが確定してからでないと取得できない。Activatedイベントは
        // ウィンドウ再生成時(閉じて再度開いたとき)にXamlRoot確立前に発火することがあり、
        // Content.XamlRootへの直接アクセスがNullReferenceExceptionでクラッシュする不具合が
        // 実機で確認された。RootGridのLoadedイベントはXamlRoot確立後にのみ発火するため、
        // こちらを使う。
        RootGrid.Loaded += LogsWindow_RootGrid_Loaded;
        Closed += LogsWindow_Closed;
        if (resource is null)
        {
            var loader = new global::Windows.ApplicationModel.Resources.ResourceLoader();
            resource = key => loader.GetString(Localization.XamlResourcePath.FromKey(key));
        }
        ContentHost.Mount(_ => Component<ContainerLogsComponent, ContainerLogsProps>(
            new(runtime, resource, () =>
            {
                if (requestClose is not null) return requestClose(this);
                Close();
                return Task.CompletedTask;
            })));
    }

    private void LogsWindow_Closed(object sender, WindowEventArgs args)
    {
        Closed -= LogsWindow_Closed;
        ReleaseUi();
    }

    /// <summary>Detaches UI without closing the shared reader or the native window.</summary>
    public void ReleaseUi()
    {
        if (_uiReleased) return;
        _uiReleased = true;
        _captionTheme.Dispose();
        RootGrid.Loaded -= LogsWindow_RootGrid_Loaded;
        ContentHost.Dispose();
    }

    private void LogsWindow_RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= LogsWindow_RootGrid_Loaded;

        var scale = RootGrid.XamlRoot.RasterizationScale;
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(
            (int)(DefaultWidthInDips * scale),
            (int)(DefaultHeightInDips * scale)));
    }

}

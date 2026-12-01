// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WslContainersDesktop_App.Components;
using WslContainersDesktop_App.State;
using static Microsoft.UI.Reactor.Factories;

namespace WslContainersDesktop_App.Windows;

/// <summary>
/// シェルの共有sessionをReactorで表示するnative Window。
/// </summary>
/// <remarks>
/// タイトルバーの閉じるボタン・ウィンドウ内のCloseボタンのどちらでこのウィンドウを閉じても、
/// シェルセッション自体は切断されない(このウィンドウを閉じる操作は「このウィンドウを閉じるだけ」
/// であり、シェルセッションの終了とは意図的に分離している)。シェルセッションを終了するには、
/// 小さいシェルパネル側の<see cref="ContainerShellRuntime.CloseAsync"/>に配線されたCloseボタンを使う。
/// </remarks>
public sealed partial class ShellWindow : Window
{
    private const int DefaultWidthInDips = 1000;
    private const int DefaultHeightInDips = 700;
    private bool _uiReleased;

    /// <summary>Creates a native host for the shared exec session.</summary>
    public ShellWindow(ContainerShellRuntime runtime, Func<string, string>? resource = null,
        Func<Window, Task>? requestClose = null)
    {
        InitializeComponent();

        Title = resource?.Invoke("ShellWindow.Title")
            ?? new global::Windows.ApplicationModel.Resources.ResourceLoader().GetString("ShellWindow.Title");
        ShellWindowTitleBar.Title = Title;

        // MainWindowと同じ、アプリアイコン付きのカスタムTitleBarをTall高さで表示する。
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(ShellWindowTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");

        // DPIスケールはXamlRootが確定してからでないと取得できない。Activatedイベントは
        // ウィンドウ再生成時(閉じて再度開いたとき)にXamlRoot確立前に発火することがあり、
        // Content.XamlRootへの直接アクセスがNullReferenceExceptionでクラッシュする不具合が
        // 実機で確認された。RootGridのLoadedイベントはXamlRoot確立後にのみ発火するため、
        // こちらを使う。
        RootGrid.Loaded += ShellWindow_RootGrid_Loaded;
        Closed += ShellWindow_Closed;
        if (resource is null)
        {
            var loader = new global::Windows.ApplicationModel.Resources.ResourceLoader();
            resource = key => loader.GetString(Localization.XamlResourcePath.FromKey(key));
        }
        ContentHost.Mount(_ => Component<ContainerShellComponent, ContainerShellProps>(
            new(runtime, resource, () =>
            {
                if (requestClose is not null) return requestClose(this);
                Close();
                return Task.CompletedTask;
            })));
    }

    private void ShellWindow_Closed(object sender, WindowEventArgs args)
    {
        Closed -= ShellWindow_Closed;
        ReleaseUi();
    }

    /// <summary>Detaches UI without closing the shared exec session or the native window.</summary>
    public void ReleaseUi()
    {
        if (_uiReleased) return;
        _uiReleased = true;
        RootGrid.Loaded -= ShellWindow_RootGrid_Loaded;
        ContentHost.Dispose();
    }

    private void ShellWindow_RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= ShellWindow_RootGrid_Loaded;

        var scale = RootGrid.XamlRoot.RasterizationScale;
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(
            (int)(DefaultWidthInDips * scale),
            (int)(DefaultHeightInDips * scale)));
    }

}

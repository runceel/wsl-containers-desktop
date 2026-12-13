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
/// 他のWindowが残る間はタイトルバーのCloseとHideが同じWindowを非表示にし、端末状態を保持する。
/// Disconnectは<see cref="ContainerShellRuntime.CloseAsync"/>で端末接続だけを終了する。
/// 最後の表示WindowのCloseは共有ownerを終了してから非表示Windowも破棄する。
/// </remarks>
public sealed partial class ShellWindow : Window
{
    private const int DefaultWidthInDips = 1000;
    private const int DefaultHeightInDips = 700;
    private bool _uiReleased;
    private readonly WindowCaptionTheme _captionTheme;
    private Action? _unsubscribeTitle;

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
        _captionTheme = new(AppWindow.TitleBar, ShellWindowTitleBar);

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
        if (runtime.TerminalMode)
        {
            void UpdateTitle()
            {
                Title = Formatting.ShellTargetLabel.Format(runtime.Store.GetSnapshot(), true, resource);
                ShellWindowTitleBar.Title = Title;
            }
            _unsubscribeTitle = runtime.Store.Subscribe(UpdateTitle);
            UpdateTitle();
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
        _captionTheme.Dispose();
        _unsubscribeTitle?.Invoke();
        _unsubscribeTitle = null;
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

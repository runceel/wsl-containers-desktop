// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Windows;

/// <summary>
/// LogsWindow/ShellWindowの単一インスタンス生成・再利用を担うDIのSingletonサービス。
/// </summary>
/// <remarks>
/// routeのmounted UIから独立したsingletonとしてポップアウト参照を保持する。
/// 全Windowの最後のCloseだけは、共有ownerをcancel/joinしてからnative Windowを閉じる。
/// 生成/再利用/Closed後の再生成ロジック本体は<see cref="SingleInstanceWindowOpener{TWindow}"/>に
/// 委譲しており、そちらは独立してMSTestで検証済みのため、本クラス自体は薄い合成のみを行う。
/// </remarks>
public sealed class ContainerAuxiliaryWindowManager
{
    private readonly SingleInstanceWindowOpener<LogsWindow> _logsWindowOpener;
    private readonly SingleInstanceWindowOpener<ShellWindow> _shellWindowOpener;
    private readonly ContainerLogsRuntime _logs;
    private readonly ContainerShellRuntime _shell;
    private readonly ApplicationWindowLifetime _lifetime;

    /// <summary>Shares the same log and exec owners across page recreation and popouts.</summary>
    public ContainerAuxiliaryWindowManager(ContainerLogsRuntime logs, ContainerShellRuntime shell, ApplicationWindowLifetime lifetime)
    {
        _logs = logs;
        _shell = shell;
        _lifetime = lifetime;
        _logsWindowOpener = new SingleInstanceWindowOpener<LogsWindow>(
            createWindow: () =>
            {
                var window = new LogsWindow(logs, requestClose: lifetime.RequestCloseAsync);
                lifetime.Register(window, window.ReleaseUi);
                return window;
            },
            activateWindow: window => window.Activate(),
            registerClosedHandler: (window, onClosed) => window.Closed += (_, _) => onClosed());

        _shellWindowOpener = new SingleInstanceWindowOpener<ShellWindow>(
            createWindow: () =>
            {
                var window = new ShellWindow(shell, requestClose: lifetime.RequestCloseAsync);
                lifetime.Register(window, window.ReleaseUi, retainOnClose: shell.TerminalMode);
                return window;
            },
            activateWindow: window => lifetime.Show(window),
            registerClosedHandler: (window, onClosed) => window.Closed += (_, _) => onClosed());
    }

    /// <summary>
    /// ログのポップアウトウィンドウを開き、対応するインラインのログパネルを非表示にする。
    /// 既に開いていれば新規に開かず、既存ウィンドウをActivateしてからパネルを非表示にする。
    /// </summary>
    public void ShowLogsWindow()
    {
        if (_lifetime.IsShuttingDown || _logs.IsShuttingDown) return;
        _logsWindowOpener.ShowOrActivate();
        _logs.Store.Dispatch(new ContainerLogsAction.VisibilityChanged(false));
    }

    /// <summary>
    /// 同じ端末ウィンドウを再表示し、接続と端末parserを保持する。
    /// </summary>
    public void ShowShellWindow()
    {
        if (_lifetime.IsShuttingDown || _shell.IsShuttingDown) return;
        _shellWindowOpener.ShowOrActivate();
        if (!_shell.TerminalMode)
            _shell.Store.Dispatch(new ContainerShellAction.VisibilityChanged(false));
    }
}

# 0026. 永続端末のnative親Windowをhost ownerが管理する

## Status

Superseded by ADR-0027

## Context

- [ADR-0025](0025-embed-single-persistent-pty-terminal.md)の単一端末を維持するが、
  WinUI WebView2 controlを別Windowへ移動するだけではbrowserのnative親が更新されない。
  表示が移っても、端末へのfocusが元Windowをactivateする。
- この制約は[microsoft/microsoft-ui-xaml#7335](https://github.com/microsoft/microsoft-ui-xaml/issues/7335)
  と上流実装で確認でき、同一DOMの表示確認だけではnative入力の成立を保証できない。
- execや途中のVT parser状態を破棄してcontrolを作り直すことは、共有端末の契約に反する。
  Windowごとのfocus、clip、DPI、dialogと終了の責務をPresentation内に閉じる必要がある。
- WinUIのlifetime通知と実際のvisual tree接続が一致しない場合があるため、
  表示slotの有効性は現在の接続先から判断し、通知だけに所有権を委ねない。

## Decision

- host ownerが公開WebView2 controllerと単一browserを所有し、
  表示先変更では公開のnative親Window設定を更新する。
  WinUI control自体を跨Windowで共有せず、focus入口は表示slotごとに所有する。
- browser、parser、screen bufferとexecは表示slotより長寿命とする。
  表示Windowの終了前にbrowserを切り離し、非表示中の退避先は利用者入力やactivationの対象にしない。
  最終終了ではUI thread上でcontrollerとnative資源を解放する。
- windowed browserの領域とclipを現在のXAML slotへ一致させる。
  XAML popupや貼付け確認中はnative面を隠し、keyboardによる退出先は現在のXamlRoot内に限定する。
- ADR-0025のPTY/backend、単一エミュレーター、raw入力、順序付きbackpressure、
  private profile、local assets、権限境界と異常終了の方針は継承する。

## Alternatives considered

- **元controlを移動してactivateやfocusを繰り返す**:
  native親の不整合を直せず、利用者のWindow選択を奪うため採用しない。
- **非公開controller取得やbrowser子Windowだけの直接reparent**:
  公開APIの互換契約を外れ、accessibility等のnative親情報を更新できない。
- **controlの再作成や独立した二つの端末**:
  途中のVT状態と入力modeを保持する契約を変更してしまう。
- **composition controllerを独自にXAMLへ合成する**:
  native入力とaccessibilityの追加実装が必要で、現時点ではwindowed公開APIを選ぶ。

## Consequences

- 同じ端末状態と接続を維持しつつ、focusのnative所有先を表示Windowへ一致させられる。
- host側がnative領域、popupとのairspace、focus入口と退避先の寿命を管理する。
  WinUI control任せにはできず、実STA hostでのfocusとWindow終了・再表示を検証する。
- parserやfake backendだけの試験を、OS入力、IME、UIA、theme/DPIの実証と同一視しない。
  共有desktopのforegroundを取得できない試験結果も、製品のfocus不具合と区別する。

## References

- [CoreWebView2Controller.ParentWindow](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/winrt/microsoft_web_webview2_core/corewebview2controller#parentwindow)
- [WinUI lifetime notifications](https://github.com/microsoft/microsoft-ui-xaml/issues/1900)

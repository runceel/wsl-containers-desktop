# 0027. 端末を標準WebView2付きの専用Windowへ固定する

## Status

Superseded by ADR-0028

## Context

- ADR-0026のwindowed controller方式では、Windowのfocusを維持できても、
  通常クリック後のOSキー入力が端末へ到達しない回帰が実機で確認された。
  DOM focusやJS bridgeだけの成功はnative入力の成立を証明しなかった。
- 標準WinUI WebView2はpointer、focus、IMEとaccessibilityをframeworkへ統合する。
  そのcontrolを跨Windowで移動しない構成なら独自の入力hostを減らせる。
- 利用者はinline端末を廃止し、専用Windowへ一本化して安定性を優先する変更を選択した。
  ConPTY/backendと端末状態の連続性を変更する必要はない。

## Decision

- Shellの操作面を一つの専用WinUI Windowへ固定し、標準WinUI WebView2を所有する。
  メイン画面は接続状態、端末を開く導線、明示的な切断を表示する。
  controllerやbrowser子HWNDのreparentと独自parkingは行わない。
- 他の表示Windowが残る間、端末WindowのClose/Hideは同じWindowを非表示にする。
  再表示で同じcontrol、DOM、VT parser、screen bufferとexecを保持し、
  snapshot/replayや独立した二つの入力面を作らない。
- 最後の表示Windowの終了では新規表示を拒否し、全UIを解放して共有ownerの
  cancel/joinを待ち、非表示Windowを含めてnative Windowを終了する。
  非表示端末をアプリ終了を阻むWindowとして数えない。
- 明示的なClose shellと、Windowを隠す操作を分離する。
  PTY、raw入力/resize、順序付き上限付きbackpressure、local assets、
  private profileとbridge/clipboardの安全境界はADR-0025から継承する。
  Logsの表示・Window契約は変更しない。

## Alternatives considered

- **composition controllerを独自にWinUIへ統合する**:
  inline/popoutを保てるが、visual、pointer/focus、IMEとUIAの追加統合が必要になる。
- **Windowごとの標準controlとserialize/replay**:
  画面のsnapshotは未完了VT parser状態の完全なcheckpointではない。
  全量replayはresize履歴と長期出力の保持方針まで変更するため採用しない。
- **windowed controllerの反復調整やprivate HWND style変更**:
  実入力gateを通過しておらず、非公開browser実装への依存を増やさない。

## Consequences

- 同一端末状態を保ったまま入力hostをframeworkの標準経路へ戻せる。
- inlineで操作するUXは提供しない。端末を開く操作が必要になる。
- 非表示と最終破棄をWindow寿命管理が明確に区別する。
- nativeキー入力、非表示/再表示、最後の表示Window終了を回帰試験に含める。
  IME、clipboard、UIA、contrast/DPIの実証は別gateであり、fakeやDOM観測で代替しない。

## References

- [WinUI 3 WebView2](https://learn.microsoft.com/windows/apps/develop/ui/controls/webview2)
- [Framework hosting guidance](https://learn.microsoft.com/microsoft-edge/webview2/concepts/overview-features-apis#rendering-webview2-in-non-framework-apps)
- [xterm.js serialization](https://github.com/xtermjs/xterm.js/tree/6.0.0/addons/addon-serialize)

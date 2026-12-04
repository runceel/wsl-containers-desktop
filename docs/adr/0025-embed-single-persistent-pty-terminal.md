# 0025. 単一の永続エミュレーターでPTY端末を埋め込む

## Status

Superseded by ADR-0026

## Context

- 行入力と出力ログでは、shellのline editing、制御キー、ANSIやalternate screenを正しく扱えない。
- backendは既存のWSL Containersと`wslc`を維持する。Windows側のConPTYだけでは
  コンテナー内TTYの成立を保証できず、`wslc exec -it`との組み合わせが必要である。
- ShellのexecはReactorのmountやWindowではなく共有runtimeに属する。
  同じexecに独立した二つの端末を接続すると、途中のVT制御列や入力modeを含む表示状態を共有できない。
- Windows Terminalの内部controlを安定した再配布用WinUI APIとは見なせない。
  xterm.jsは端末parserとIME対応を備えるが、WebView2を新たな信頼境界として扱う必要がある。

## Decision

- ShellにConPTYと`wslc container exec -i -t -e TERM=xterm-256color`によるPTYを使用し、
  raw入力と文字単位resizeをApplicationの抽象で公開する。行単位への無言fallbackはしない。
- Presentationのnative host ownerが単一のWebView2/xterm.jsを保持し、
  inline/popoutと再mountの間で同じnative viewを移動する。Reactorにはopaqueなhost境界だけを渡す。
  exec、VT parser、screen bufferの寿命を表示slotの寿命から分離する。
- 出力は順序付き・上限付きで、parserの受理を確認してから次を配送する。
  ログの破棄可能bufferは流用しない。利用者が明示的に接続を閉じる場合を除きVTを欠落させない。
- line editingと履歴はコンテナー内shellに任せ、アプリ独自のコマンド履歴へ記録しない。
- 固定版のxterm.jsと必要最小addon・ライセンスをローカル同梱する。
  remote CDN、任意navigation、出力によるclipboard・link・host権限の取得を許可しない。
  clipboard貼付けはnative確認を経て、現在の接続にだけ渡す。
- WebView2はprivate profileで動作させ、端末内容をアプリ設定へ永続化しない。
  runtime不足・renderer異常・接続失敗は明示し、終了時にはnative ownerと通信taskの終了を待つ。

## Alternatives considered

- **現行入力欄の装飾だけ**: TTYと端末parserを提供できず、対話操作を満たさない。
- **Windows Terminalを外部起動**: 埋込表示と共有sessionの所有を維持できない。
- **独立エミュレーターの同時表示、または文字列replay/serialize**:
  部分的なVT状態や画面以外のmodeの復元を追加契約にしてしまうため採用しない。
- **別container backendや独自端末control**: 既存統合を変更するか、大きな互換性実装を必要とする。

## Consequences

- shellの対話機能と表示状態を保持し、既存の共有exec・popout・Reactor境界を維持できる。
- 一つのexecの操作面は同時に一箇所だけとなる。画面非表示時もownerを保持し、
  parserが遅ければbackpressureがコンテナー側へ伝わる。
- WebView2 Evergreen Runtimeと同梱web assetsが必要になる。native IME、clipboard、
  keyboard/UIA、DPI、高contrastはbackend試験だけでは保証できず、実hostでの検証を必要とする。
- renderer異常時はexecを終了し、再接続には原因解消とアプリ再起動を必要とする。
  壊れたparserを使い続けたり、出力を欠落させたまま再接続成功と表示したりしない。
- shell自身がコンテナー内に履歴を保存し得るため、アプリ非保存と同一視しない。
- [ADR-0023](0023-adopt-reactor-with-virtualized-winui-tables.md)のshared state/runtime構成を維持し、
  Shellの端末面だけをnative interop境界とする。ログのreader・表示契約は変更しない。

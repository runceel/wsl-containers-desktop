# 0024. コンテナー一括操作を明示された可視選択へ限定する

## Status

Accepted

## Context

- [Issue #76](https://github.com/runceel/wsl-containers-desktop/issues/76)の検索・状態filterと、
  [Issue #77](https://github.com/runceel/wsl-containers-desktop/issues/77)の一括起動・停止を併用すると、
  画面にない対象の選択が残り、意図しない停止につながる危険がある。
- [ADR-0023](0023-adopt-reactor-with-virtualized-winui-tables.md)では、一覧の同一性と非同期操作を
  仮想化された行の寿命から分離する。選択と確認も同じ境界に従う必要がある。
- [ADR-0018](0018-adopt-resizable-table-layouts-with-fixed-action-rails.md)の固定アクション領域と
  既存keyboard操作を維持し、backend契約や一覧全体の暗黙選択へ拡張しない。

## Decision

- Containersの一括対象は、一覧sessionが保持する可視行の明示的なID選択だけとする。
  検索・状態filterの変更は選択を解除し、refreshや操作で非表示・消失した対象を選択から除く。
  並べ替えは選択対象を変えない。
- 共通ListViewのSelectionMode=Noneと既存固定railを維持する。Containersの名前領域に
  keyboard/UIA対応のcheckboxを置き、行アクションや他の一覧の選択契約を変えない。
- 一括操作は起動と停止だけを許可する。既存のApplicationポートとID単位の排他を再利用し、
  runtimeが単一batchを所有する。個別成否を保持して部分失敗後も残りを処理し、最後に再同期する。
- 停止の承認はnative hostが所有し、対象名・IDを提示してキャンセルを既定とする。
  承認は選択世代と対象identityに限定し、host破棄後の承認を拒否する。
  runtimeも実行時に存在・可視性・選択・identity・操作可能状態・busyを再検証する。
- 一括実行中は追加の一括操作と行のライフサイクル操作を抑止し、結果は行の仮想化や
  filterから独立して一覧sessionに保持する。削除・再起動へ一般化しない。

## Alternatives considered

- 非表示の選択を保持する: 複数filterにまたがる選択には便利だが、停止対象の把握が難しくなるため採用しない。
- ListViewの標準複数選択へ変更する: 共通一覧と行ボタンのkeyboard・focus契約を変更するため採用しない。
- backendへ一括APIを追加する: 既存の状態検証・ID排他を使えるため不要とする。
- 最初の失敗で全体を終了する: 独立した対象の処理を不必要に止め、成功済み操作のrollbackもできないため採用しない。

## Consequences

- 可視選択、確認、実行の間に明確な安全境界を持ち、filter変更や再生成が意図しない停止を発生させない。
- 既存の列幅・固定rail・仮想化とbackend契約を維持できる。
- filterを変えるたびに再選択が必要となる。batchはtransactionではなく、個別結果の確認をユーザーに求める。
- batchと単体操作の排他、確認世代、host終了、部分失敗を状態・runtime・nativeテストで継続検証する。

# Presentation層: イメージ一覧の共有状態と実行境界

## 責務と依存

イメージ一覧はReactor Component/Hooksで表示し、immutable snapshotとpure reducerで状態を保持する。
アプリ寿命のruntime ownerがApplication層のイメージ管理・コンテナー管理の抽象を呼び出す。
表示や状態処理はInfrastructureの具象型、WSLプロセス、ファイルI/Oへ直接依存しない。
全体方針は[ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md)による。

## 共有状態と同一性

一覧にはimmutableなDomainのイメージを保持し、行ViewModelへ変換しない。
行の同一性はイメージID・repository・tagの組であり、同じIDを持つ異なるタグを混同しない。
サイズ・作成日時の更新は同じ論理行へ反映し、等価なデータの再取得では既存の行identityを維持する。
削除中の状態と二重実行防止はリソースIDに属し、タグ別の行や仮想化されたcontrolの寿命から独立する。

Pull入力、起動ダイアログの入力、busy・error・statusも共有状態に属する。
UI controlの値やrender時の古いsnapshotを状態の正にせず、利用者の編集は同期的に最新状態へ反映する。
処理中に新しい入力が加わった場合、前の処理の完了でその編集を消さない。

## 表とnative UIの所有

表はtyped Reactor ListViewと既存WinUI列幅機構で構成する。ヘッダーは仮想化された行の外に置き、
行選択を無効にする。既存の列・固定action rail・UI Automation ID・ローカライズ・theme resourcesを維持する。
列幅はApplication resourcesで共有し、ページ再訪や再描画で初期化しない。
共通契約は[UI / ビジュアルデザイン方針](design-policy.md#表形式一覧)を参照。

PageはReactor hostとnative確認ダイアログだけを所有する。起動ダイアログの入力UIもReactorで構成し、
入力状態はダイアログを閉じても共有runtimeに残す。起動はPrimary、削除はCloseを既定ボタンとし、
Primaryの受理後だけIDでruntimeへ操作を渡す。受理時に行が消えていれば、古い行を操作せず明示的に失敗を表示する。

一時的なUnloadedで共有状態やhostを破棄しない。ページ置換・terminal Disposeではダイアログを閉じ、
表・入力・store購読を解放する。破棄後の確認完了から書き込みを開始しない。
ページ破棄とアプリ全体のruntime停止・完了待機は別の境界である。

## 非同期操作と失敗

runtimeはPull・起動・リソース別削除を追跡し、それぞれの重複実行を防ぐ。
一覧取得のrequest世代と変更操作の世代を分け、古い取得結果による新しい一覧の上書きや削除済み行の復活を防ぐ。
Pullと削除が重なった場合は、最後の変更操作後の再取得でauthoritativeな一覧へ収束させる。

取得失敗では既存行を、書き込み失敗では対象行と未完了入力を保持し、失敗理由を表示する。
Pullが成功して再取得だけが失敗した場合、Pullの成功状態を失敗へ読み替えず、両方の結果を明示する。
重複操作後の再取得成功で、先行する変更操作の失敗を隠さない。
新しいPull・起動の開始時に前回のエラーを消す既存の操作契約は維持するが、
開始後に届いた別操作の失敗を、その後の成功完了で消さない。
起動要求の正規化とイメージ参照のfallbackはApplicationポートへ渡す前に行う。

停止時はownerが新規操作を拒否してcancelと完了待機を追跡する。
終了後に状態をpublishせず、遅れて返った実際の失敗を正常終了や別tokenのキャンセルに読み替えない。

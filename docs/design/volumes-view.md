# Presentation層: ボリューム一覧のReactor表示と共有状態

## 責務と依存

ボリューム画面はReactor Component/Hooks、immutable shared stateとpure reducer、
アプリ寿命のruntime ownerで構成する。Application層の`IVolumeManagementService`だけを経由して
取得・作成・削除を行い、WSL/CLIの具体的な実装には依存しない。
採用判断は[ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md)を参照する。

共有状態は一覧・入力・操作中のidentity・error/statusを所有する。行のidentityはボリューム名であり、
使用状況やドライバーの更新で変えない。変更のないimmutable行は再利用し、backendの可変collectionを
共有状態へ持ち込まない。操作中の状態は行controlや仮想化の寿命から独立する。

## 表とhost

typed Reactor ListViewと共通のnative table adapterを使用し、headerは仮想化対象の外に置く。
既存の列幅・Star・固定action rail・splitter・clip・theme resources・UIA identityを維持する。
Application resourcesの列幅を共有するため、ページ再訪でresizeを初期化しない。
共通方針は[UI / ビジュアルデザイン方針](design-policy.md#表形式一覧)を参照する。

WinUI Pageはhostと削除確認ダイアログだけを所有する。一時Unloadedではhostを破棄しない。
ページ置換時は購読とダイアログを解放するが、共有状態や進行中の業務操作は終了させない。
削除確認はCloseを既定とし、Primaryで承認されたidentityだけをruntimeへ渡す。
入力同期は利用者の編集とプログラムによる反映を区別し、遅れた描画から共有入力へ逆流させない。

## 非同期操作の不変条件

runtimeは操作taskとキャンセルを所有し、共有状態の変更はUI dispatcherで直列化する。
終了は新規操作を拒否して既存操作をjoinする。キャンセルを無視するserviceも待機し、
終了後の結果を公開しない。実際の遅延失敗は終了taskへ報告する。

一覧は最新requestかつ対応するmutation世代の結果だけを採用する。逆順に完了したqueryや、
削除を跨いだ古いqueryから行を復活させない。作成・削除が重なって一覧反映を保留した場合は、
最後のmutation後に再取得して収束する。取得失敗は既存一覧を保持して明示する。

作成は同時に1件、削除は同じidentityの二重実行を拒否する。作成失敗時は入力を保持し、
成功時は送信した入力だけを消す。作成後の再取得失敗を成功表示で隠さない。
参照中の行は削除を許可せず、Application層で再評価された参照中エラーも明示する。
backendの強制削除やWSL設定変更はこの画面の責務に含めない。

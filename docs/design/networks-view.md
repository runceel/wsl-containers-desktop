# Presentation層: ネットワーク一覧のReactor表示と共有状態

## 責務と依存

ネットワーク画面はReactor Component/Hooks、immutable shared stateとpure reducer、
アプリ寿命のruntime ownerで構成する。Application層の`INetworkManagementService`だけを経由して
取得・作成・削除を行い、WSL/CLIの具体的な実装には依存しない。
採用判断は[ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md)を参照する。

共有状態は一覧・入力・操作中のidentity・error/statusを所有する。行のidentityはネットワーク名であり、
system属性や接続先の更新で変えない。変更のないimmutable行を再利用し、backendの可変collectionを
共有状態へ持ち込まない。操作中の状態は行controlや仮想化の寿命から独立する。

## 表とhost

typed Reactor ListViewと共通のnative table adapterを使用し、headerは仮想化対象の外に置く。
既存6列・Star・固定action rail・splitter・clip・theme resources・UIA identityを維持する。
Application resourcesの列幅を共有するため、ページ再訪でresizeを初期化しない。
共通方針は[UI / ビジュアルデザイン方針](design-policy.md#表形式一覧)を参照する。

WinUI Pageはhostと削除確認ダイアログだけを所有する。一時Unloadedではhostを破棄しない。
ページ置換時は購読とダイアログを解放するが、共有状態や進行中の業務操作は終了させない。
削除確認はCloseを既定とし、Primaryで承認されたidentityだけをruntimeへ渡す。
入力同期は利用者の編集とプログラムによる反映を区別し、遅れた描画から共有入力へ逆流させない。

## 非同期操作と削除保護

runtimeは操作taskとキャンセルを所有し、共有状態の変更はUI dispatcherで直列化する。
終了は新規操作を拒否して既存操作をjoinする。キャンセルを無視するserviceも待機し、
終了後の結果を公開しない。実際の遅延失敗は終了taskへ報告する。

一覧は最新requestかつ対応するmutation世代の結果だけを採用する。逆順に完了したqueryや、
削除を跨いだ古いqueryから行を復活させない。作成・削除が重なって一覧反映を保留した場合は、
最後のmutation後に再取得して収束する。取得失敗は既存一覧を保持して明示する。

作成は同時に1件、削除は同じidentityの二重実行を拒否する。作成失敗時は入力を保持し、
成功時は送信した入力だけを消す。作成後の再取得失敗を成功表示で隠さない。
system属性または接続先を持つ行の削除は表示と実行の両方で拒否する。
Application層の再評価によるsystem/in-useエラーも明示し、失敗時に行を取り除かない。
backendの強制削除やWSL設定変更はこの画面の責務に含めない。

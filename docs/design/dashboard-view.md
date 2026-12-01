# Presentation層: ダッシュボード（概要）画面

> このドキュメントは現時点のスナップショットです。経緯・検討過程は書きません。
> 採用理由は [ADR-0014](../adr/0014-dashboard-as-default-landing-and-first-nav-item.md) /
> [ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md) を参照してください。

## 概要

Dashboardの表示はReactor Component/Hooks、共有する表示値はimmutable snapshot/pure reducer、
取得と終了はアプリ寿命のruntimeが所有する。画面の再生成と共有操作の寿命を分離する。
Dashboardはナビゲーションの先頭かつ既定の起動画面である。

取得はApplicationの`IDashboardService`だけを経由する。サービスが返すmutableなsectionや
collectionを共有stateに保持せず、件数・エラー文字列・immutableな統計行へ投影する。
画面・stateからInfrastructureの具体型やCLIを参照しない。

## 状態と取得の境界

- コンテナ、イメージ、ボリューム、ネットワーク、統計の成功・失敗を独立して扱う。
  失敗した件数は未取得として表示し、コンテナ取得の同じエラーを稼働中・停止中の両カードへ示す。
  システムネットワークも総数へ含める。既存サービスのnull section/valueは成功した空結果として扱う。
- 同じrefreshの重複はruntimeで防ぎ、すべての共有stateの通知をUI dispatcher経由にする。
  読み込み中は統計表と空状態を隠し、完了後だけ成功した空結果とエラーを区別して表示する。
- section外の予期しない例外や別ownerのキャンセルを成功へ変換しない。終了ownerは自己の
  キャンセルと完了待機を追跡し、終了開始後の結果を公開しない。遅延した実失敗は終了taskへ保持する。
- 画面hostのterminal破棄は購読とUI資源だけを解放する。共有runtimeを停止せず、一時Unloadedも
  アプリ終了と同一視しない。

## 表とナビゲーション

統計は既存の列機構を共有したtyped仮想化ListViewで表示する。コンテナIDをstable keyとし、
loading表示のためだけにnative sourceや行をリセットしない。ヘッダーは一覧外に置き、
列幅・Star・固定アクション領域はプロセス内で保持する。
表の共通契約は[デザイン方針](design-policy.md#表形式一覧)と
[ADR-0018](../adr/0018-adopt-resizable-table-layouts-with-fixed-action-rails.md)に従う。

DashboardとShellは同じimmutable navigation sessionを使う。カードは型付きページ選択をdispatchし、
行の詳細・ログはContainersへの遷移後、同じ詳細・ログruntimeへ対象IDを渡す。
対象のreaderやI/Oを行・Dashboardの寿命へ閉じ込めず、terminal ownerのUI呼び出し境界を通す。

## backendの既知の制約

- **リソース使用量のパースは寛容**: `wslc stats` のCPU/メモリ文字列が想定形式で解析できない場合、
  現在は `0`（`0.0 %` / `0 B`）として扱う。実機の実出力は想定形式であることを確認済みだが
  （[`docs/reference/wsl-containers-platform.md`](../reference/wsl-containers-platform.md)）、Public Preview の
  `wslc` が単位やフィールドを変えると、誤った「0」を実データのように表示し得る。今後は未知形式を
  パース失敗（`ContainerRuntimeException`）として扱い、統計セクションのエラーとして可視化することを検討する。
- **検査の並列数**: `DashboardService` はコンテナ詳細を最大4件並列に取得する。
  `WslcCliVolumeRuntimeClient`と`WslcCliNetworkRuntimeClient`も、共通の
  `BoundedConcurrencyInspector`を使ってボリューム・ネットワーク詳細を最大4件ずつ並列に取得する。
  いずれも取得結果は入力一覧と同じ順序を維持する。

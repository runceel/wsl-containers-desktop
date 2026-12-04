# アーキテクチャ概要

> このドキュメントは現時点のスナップショットです。経緯・検討過程は書きません。
> 採用理由は [ADR-0005](../adr/0005-adopt-clean-architecture-layering.md) を参照してください。

## 状態

`WslContainersDesktop.slnx`（[ADR-0006](../adr/0006-adopt-slnx-solution-file-format.md)）に、
以下の8プロジェクトが存在する。

| プロジェクト | 種別 | 内容 |
|---|---|---|
| `src/WslContainersDesktop.Domain` | classlib | コンテナ/イメージ/ボリューム/ネットワークエンティティ・状態・詳細情報値オブジェクト・状態別操作可否 |
| `src/WslContainersDesktop.Application` | classlib | コンテナ/イメージ/ボリューム/ネットワーク管理ユースケース、execセッション抽象、Inbound/Outboundポート |
| `src/WslContainersDesktop.Infrastructure` | classlib | `wslc` CLIラッパーによるWSL Containers連携 |
| `src/WslContainersDesktop.App` | WinUI3 MSIXパッケージアプリ（net10.0-windows） | Presentation層。ナビゲーション、ローカライズ、DI構成、コンテナ一覧/詳細/ログ/シェル表示、イメージ一覧/pull/起動/削除、ボリューム一覧/作成/削除、ネットワーク一覧/作成/削除、設定（WSL連携状態確認・リソース制限編集）を実装済み |
| `tests/WslContainersDesktop.Domain.Tests` | MSTest | Domain層の単体テスト |
| `tests/WslContainersDesktop.Application.Tests` | MSTest | Application層の単体テスト |
| `tests/WslContainersDesktop.Infrastructure.Tests` | MSTest | Infrastructure層のCLIクライアント/ランナー単体テスト |
| `tests/WslContainersDesktop.App.Tests` | MSTest | Presentation層の状態/runtime、Reactor native UIとナビゲーションのテスト |

現在の主要な振る舞いは、コンテナ一覧取得、起動・停止・再起動・削除、詳細情報表示、ログの
スナップショット表示とライブ追跡、稼働中コンテナへの対話的execシェル、イメージ一覧取得、
イメージpull、イメージからの新規コンテナ起動、イメージ削除、ボリューム一覧取得、ボリューム作成、ボリューム削除、
ネットワーク一覧取得、ネットワーク作成、ネットワーク削除、WSL連携状態の確認、WSLリソース制限
（メモリ量・論理プロセッサ数）の確認・保存・リセットである。

## 層構成

```mermaid
flowchart TB
    Presentation["Presentation<br/>(Reactor / WinUI 3 host / state / runtime, DI構成)"]
    Infrastructure["Infrastructure<br/>(WSL・コンテナランタイムとの通信, 永続化)"]
    Application["Application<br/>(ユースケース, 外部連携の抽象/インターフェース)"]
    Domain["Domain<br/>(エンティティ, 値オブジェクト, ドメインルール)"]

    Presentation --> Application
    Infrastructure --> Application
    Application --> Domain
```

依存は常に図の下向き（外側→内側）のみ。逆方向の依存（例: Domain が Infrastructure を参照する）は禁止。

## 各層の責務

### Domain

- コンテナ、イメージ、ボリューム、ネットワークなどのエンティティ・値オブジェクト。
- ドメインルール（例: 状態遷移の妥当性）。
- 外部フレームワーク（WinUI, WSL API等）への依存を一切持たない。
- 現在は`Container`と`ContainerState`を定義し、停止中/実行中に応じた起動・停止・再起動・削除の
  操作可否を`Container`に保持する。
- `ContainerDetail`はコンテナID、名前、イメージ、状態、作成日時、実行コマンド、エントリポイント、
  ポートマッピング、環境変数、マウント、ネットワーク、直近の実行状態を保持する。
- `ContainerImage`はローカルイメージのID、リポジトリ、タグ、サイズ、作成日時を保持し、untaggedを含む
  表示名を`DisplayName`として提供する。
- `ContainerVolume`はローカルボリュームの名前、ドライバー、作成日時、参照中コンテナ名を保持し、
  参照有無に応じた削除可否を提供する。
- `ContainerNetworkResource`はコンテナーネットワークの名前、ドライバー、作成日時、
  接続中コンテナ名、システムネットワークかどうかを保持し、接続有無とシステム種別に応じた
  削除可否を提供する。
- 設定関連の値オブジェクトとして、`WslEnvironmentInfo`（WSLバージョン・wslc利用可否という環境の生の事実）、
  `WslIntegrationStatus`（生の事実＋要件充足フラグ・リソース設定可否）、`WslResourceLimits`
  （メモリMB・論理プロセッサ数。`null`はWSL既定、正値のみ有効、`Defaults`は両方`null`）を保持する。

### Application

- ユースケース（例: 「コンテナを起動する」「イメージ一覧を取得する」）をアプリケーションサービスとして実装。
- Infrastructureが実装すべき抽象（インターフェース）をこの層で定義する
  （例: `IContainerQueryClient`、`IContainerLifecycleClient`）。
- Domainのみに依存する。
- `IContainerManagementService`はPresentation層向けのInboundポートであり、一覧取得、イメージからの
  新規起動、既存コンテナの起動・停止・再起動・削除、詳細取得、既存ログ取得、ライブログ追跡、
  対話的execセッション開始を提供する。
- `ContainerManagementService`は`IContainerQueryClient`、`IContainerLifecycleClient`、
  `IContainerLogClient`、`IContainerExecClient`、`IContainerStatsClient`を組み合わせる。既存コンテナ
  操作の前に`IContainerQueryClient.ListContainersAsync`で対象コンテナの存在と状態を検証する。
  イメージからの新規起動では`ContainerRunRequest`を正規化して`IContainerLifecycleClient`へ委譲し、
  起動直後の一覧照合には依存しない。再起動は`wslc`のサブコマンドではなくApplication層で停止→起動として
  扱うが、停止中コンテナを起動にすり替えない。execセッション開始は実行中コンテナにだけ許可する。
- Infrastructure層向けのOutboundポートは機能単位に分かれる。コンテナは
  `IContainerQueryClient`（一覧・詳細）、`IContainerLifecycleClient`（run・起動・停止・削除）、
  `IContainerLogClient`（ログのスナップショット・追跡）、`IContainerExecClient`（対話exec）、
  `IContainerStatsClient`（リソース使用量）を使用する。イメージ、ボリューム、ネットワークは
  `IImageRuntimeClient`、`IVolumeRuntimeClient`、`INetworkRuntimeClient`を使用する。いずれもCLI/SDKなど
  具体的なランタイム連携方式をApplication層から隠蔽する
  （[ADR-0017](../adr/0017-split-containersviewmodel-and-runtime-client-into-focused-components.md)）。
- `IContainerExecSession`は対話的execセッションの抽象であり、出力チャンクの読み取り、コマンド送信、
  明示的な切断、切断状態を提供する。
  PTY端末は追加の`IContainerTerminalSession`でraw入力と文字単位resizeを提供する。
  端末escapeやWinUI/WebView2の具体型をApplicationへ持ち込まない。
- `IImageManagementService`はPresentation層向けのInboundポートであり、イメージ一覧取得、pull、
  削除を提供する。pull後の一覧更新や削除確認はPresentation層で扱い、Application層はランタイム操作の
  オーケストレーションと入力検証に留める。
- `IDashboardService`はPresentation層向けのInboundポートであり、ダッシュボードのコンテナ、イメージ、
  ボリューム、ネットワーク、リソース使用量を個別の成功・失敗状態を持つ`DashboardSnapshot`として提供する。
  `DashboardService`は各一覧と統計を並列に取得し、コンテナ詳細を1回だけ取得してボリューム参照と
  ネットワーク接続情報に共有する。
- `IVolumeManagementService`はPresentation層向けのInboundポートであり、ボリューム一覧取得、作成、
  削除を提供する。`VolumeManagementService`は一覧取得時にコンテナ詳細のマウント情報から参照中
  コンテナ名を推定し、削除前にも再評価して参照中ボリュームの削除を拒否する。
- `INetworkManagementService`はPresentation層向けのInboundポートであり、ネットワーク一覧取得、作成、
  削除を提供する。`NetworkManagementService`は一覧取得時にコンテナ詳細のネットワーク情報から接続中
  コンテナ名を推定し、予約済みネットワーク名（`bridge`, `host`, `none`）をシステムネットワークとして
  扱う。削除前にも再評価して、システムネットワークと接続中ネットワークの削除を拒否する。
- `ISettingsService`はPresentation層向けのInboundポートであり、WSL連携状態の取得、リソース制限の取得・
  保存・リセットを提供する。`SettingsService`は要件判定ポリシー（WSL 2.9.3以上 かつ wslc利用可能）を
  所有し、`IWslEnvironmentProbe`が返す生の事実に対して`Version`型で閾値判定する。保存・リセット時は
  要件を再チェックして未達なら`WslRequirementsNotMetException`を送出し、保存時は不正な制限値
  （0以下等）を`InvalidResourceLimitsException`として拒否してからstoreへ委譲する。
- `IWslEnvironmentProbe`（環境の生の事実の観測）と`IWslResourceLimitsStore`（リソース制限の永続化）は
  Infrastructure層向けのOutboundポート。設定関連の失敗は`WslSettingsAccessException`として層をまたいで
  伝播する。詳細は [`docs/design/settings-view.md`](settings-view.md) を参照。

### Infrastructure

- WSL・コンテナランタイム（Docker Engine / containerd等、採用ランタイムは別途ADRで決定）との
  実際の通信を行うクライアント実装。
  - 具体的な統合対象は **WSL Containers**（`wslc` CLI / WSL Container API）。
    仕様サマリは [`docs/reference/wsl-containers-platform.md`](../reference/wsl-containers-platform.md) を参照。
- 設定やキャッシュの永続化（ファイルI/O、レジストリ等）。
- Applicationで定義された抽象を実装する。
- 現在は [ADR-0009](../adr/0009-wrap-wslc-cli-for-infrastructure-layer.md) /
  [ADR-0017](../adr/0017-split-containersviewmodel-and-runtime-client-into-focused-components.md) に基づき、
  `WslcCliContainerQueryClient`、`WslcCliContainerLifecycleClient`、`WslcCliContainerLogClient`、
  `WslcCliContainerExecClient`、`WslcCliContainerStatsClient`、`WslcCliImageRuntimeClient`、
  `WslcCliVolumeRuntimeClient`、`WslcCliNetworkRuntimeClient`が対応するOutboundポートを1つずつ実装する。
  各クライアントが共通利用する内部`WslcCliCommandExecutor`は、CLI実行、終了コード・ストリーム例外の変換、
  JSON配列のデシリアライズ、対話プロセスのオープンだけを担う。リソース固有のマッピングとパースは
  各クライアントまたは専用ヘルパーに置く。
- イメージ一覧は`wslc image list --format json --no-trunc`のJSONを`ContainerImage`へ変換する。
  pullは`wslc pull <image>`、イメージからの起動は`wslc run -d ... <image>`、削除は
  `wslc image remove <image>`を呼び出す。起動時は停止時自動削除、コンテナ名、ポート公開、環境変数、
  任意のシェルコマンドを引数へ変換する。削除時は強制削除フラグを付けず、参照中イメージの拒否は
  `wslc`のエラーとしてApplication/Presentation層へ伝播する。
- ボリューム一覧は`wslc volume list --format json`のJSONを基点に、各ボリュームの
  `wslc volume inspect <name>`から作成日時を補完して`ContainerVolume`へ変換する。詳細取得は最大4件を
  並列に実行し、一覧順で結果を返す。作成は
  `wslc volume create <name>`、削除は`wslc volume remove <name>`を呼び出す。削除時は強制削除フラグを
  付けず、ランタイム側の拒否はApplication/Presentation層へ伝播する。
- ネットワーク一覧は`wslc network list --format json`のJSONを基点に、各ネットワークの
  `wslc network inspect <name>`から取得できる詳細を補完して`ContainerNetworkResource`へ変換する。詳細取得は
  最大4件を並列に実行し、一覧順で結果を返す。
  作成日時が取得できない場合は未設定値として扱い、Presentation層では`Unknown`として表示する。
  システムネットワーク判定は、ランタイムが返す種別情報とApplication層の予約済みネットワーク名
  （`bridge`, `host`, `none`）の判定を組み合わせる。作成は`wslc network create <name>`、削除は
  `wslc network remove <name>`を呼び出す。削除時は強制削除フラグを付けず、ランタイム側の拒否は
  Application/Presentation層へ伝播する。
- コンテナ詳細は`wslc container inspect <container-id>`のJSON配列を`ContainerDetail`へ変換する。
- 簡易シェルはredirected stdin/stdout/stderrで`wslc container exec -i <container-id> /bin/sh`を起動する。
  ターミナルとは別execであり、行送信と結果表示に限定する。
- ターミナルはConPTY上で`wslc container exec -i -t -e TERM=xterm-256color <container-id> /bin/sh`を起動する。
  container側TTYを要求し、raw UTF-8入出力と文字単位resizeを中継する。
  native process・pipe・pseudoconsoleの所有と終了待機はInfrastructureに閉じる。
  プロセス終了後も出力をdrainし、通常切断と失敗を区別する。
- `IWslcCliRunner.RunAsync`は短時間で終了するCLI呼び出しの標準出力/標準エラーをまとめて取得する。
  `IWslcCliRunner.StreamLinesAsync`は`wslc container logs --since <unix-epoch> --follow`のような長時間実行コマンドの
  stdout/stderrを行単位でストリーミングする。実プロセス起動は`IWslcProcessFactory`/`IWslcProcess`で
  抽象化し、単体テストは実際の`wslc.exe`に依存しない。対話プロセスは`IWslcInteractiveProcess`で
  抽象化する。
- 設定関連では、[ADR-0012](../adr/0012-wsl-environment-detection-and-wslconfig-editing.md) に基づき、
  `WslEnvironmentProbe`が`wsl --version`の出力とwslc.exeの有無からWSL環境の生の事実を観測し
  （失敗・解析不能はバージョン`null`として扱い例外にしない）、`WslConfigResourceLimitsStore`が
  `%USERPROFILE%\.wslconfig`の`[wsl2]`セクションの`memory`/`processors`を読み書きする。書き込みは他
  セクション・他キー・コメント・改行を保全し、メモリをMBへ正規化して重複キーを除去する。実プロセス起動と
  ファイルI/Oは`IWslCommandRunner`/`IWslcExecutableProbe`/`IWslConfigFileAccessor`に隔離し、
  `.wslconfig`は一時ファイル＋Moveで原子的に書き込む。

### Presentation

- Dashboard・Settings・Images・Volumes・Networks・ContainersとLogs/Shellの本文は、
  Reactor Component/Hooks、immutable shared stateとruntime ownerで構成する。
  ShellもReactorで構築し、選択とadaptive pane状態をimmutable sessionで共有する。
  Frame/Page registryは使わず、型付きrouteからComponentを構成する。
- Microsoft.UI.Reactorは`0.1.0-preview.18`を固定参照し、WinUIAnalyzerを開発時依存として使用する。
  既存のListView＋Gridと列幅/固定レールの契約を維持し、Experimental TableViewは導入しない
  （[ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md)）。
- アプリのエントリポイントとDIコンテナ構成（Infrastructureの実装をApplicationの抽象へ束縛する）。
  `App.xaml.cs`をComposition Rootとし、`Microsoft.Extensions.DependencyInjection`でApplicationの抽象と
  Infrastructure実装を結びつける（[ADR-0010](../adr/0010-adopt-di-container-for-presentation.md)）。
- 状態とruntimeはApplication層のユースケース/抽象にのみ依存し、Infrastructureの具象クラスを直接参照しない。
- ナビゲーション基盤・ローカライズ基盤の詳細は
  [`docs/design/presentation-navigation.md`](presentation-navigation.md) を参照。
- Dashboardのサマリ件数・稼働中コンテナのリソース使用量表示・共有ナビゲーション導線の詳細は
  [`docs/design/dashboard-view.md`](dashboard-view.md) を参照。
- コンテナの共有状態、runtime ownerとログ表示の詳細は
  [`docs/design/containers-view.md`](containers-view.md) を参照。
- コンテナの一覧・詳細・ログ・シェルは個別のDI singleton runtimeが所有する。
  画面host、Dashboardの導線、popoutは同じruntimeとimmutable sessionを共有し、
  画面の再生成やrowのrecycleで非同期操作の所有を変えない
  （[ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md)）。
- メインの簡易シェルと専用Windowのターミナルは独立したruntime/sessionを持つ。
  対象名/短ID/用途を明示し、別対象への接続は現在のexecを終了する前に明示承認を必要とする。
  ターミナルは標準WinUI WebView2/xterm.jsで操作し、端末を跨Windowで移動しない。
  他の表示Windowが残る間は非表示/再表示で同じcontrolとVT parserを保持する。
  execをroute mountから分離し、parser受理待ちの上限付き出力を欠落なく配送する。
  同梱assetsだけを信頼し、端末出力にnavigationやclipboard権限を与えない
  （[ADR-0028](../adr/0028-separate-simple-shell-and-terminal-connections.md)）。
- 通常の全Window終了はApplication寿命のownerが管理し、最後の表示Windowを閉じる前に
  UIを解放して全runtimeの終了を待機する。非表示端末Windowは最後の表示Windowの終了を妨げない。
  終了失敗の通知とackもWindow寿命内で行う。
- イメージ一覧のimmutable shared state・runtime ownerとnative dialogの境界は [`docs/design/images-view.md`](images-view.md) を参照。
- ボリューム一覧のimmutable shared state・runtime ownerの詳細は [`docs/design/volumes-view.md`](volumes-view.md) を参照。
- ネットワーク一覧のReactor表示と共有状態の詳細は [`docs/design/networks-view.md`](networks-view.md) を参照。
- 設定のimmutable shared state・runtime owner・Reactor hostとWSL設定の永続化の詳細は
  [`docs/design/settings-view.md`](settings-view.md) を参照。

## テスト戦略との対応

- Domain / Application 層: MSTestによる高速な単体テスト（[ADR-0003](../adr/0003-select-mstest-as-unit-test-framework.md)）が主戦場。変更する振る舞いはTDD（[ADR-0022](../adr/0022-use-built-in-independent-review.md)）で検証する。
- Infrastructure層: 実際のWSL/コンテナランタイムとの結合部分。フェイク/モックを介した単体テストに加え、必要に応じ結合テストを検討する。
- Presentation層: ナビゲーション制御、immutable state/reducerとruntime ownerはMSTestの単体テストで検証する。
  6画面と補助Windowは、既存runner上のnative UIテストで
  実コントロールの入力・更新・host寿命も検証する。
  実際の画面切り替え・起動/終了の挙動は`winui-ui-testing` skill（既存のwinui pluginが提供）による
  UIオートメーションテストで検証する。

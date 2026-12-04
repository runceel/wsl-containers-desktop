# Hakonexa - WSL Containers Manager

[English README](README.md)

Hakonexa - WSL Containers Manager は、WSL (Windows Subsystem for Linux) 上のコンテナを管理するための
WinUI / .NET デスクトップアプリケーションです。新しい **WSL Containers**
（`wslc` CLI / WSL Container API, Public Preview）を対象に、コンテナ、イメージ、ボリューム、
ネットワーク、ログ、シェル、WSLリソース設定をWindowsネイティブのUIから扱える体験を目指しています。

また、本リポジトリは .NET の Agents skill と WinUI の Agents skill を組み合わせて、GitHub Copilot app
で実際のデスクトップアプリを開発する実験的なプロジェクトでもあります。

## スクリーンショット

![Hakonexa ダッシュボードのスクリーンショット](docs/assets/screenshots/hakonexa-dashboard.png)

## 現状

このアプリは単なるスキャフォールドではなく、クリーンアーキテクチャの各プロジェクトとWinUIの主要画面を
実装済みです。

- ダッシュボードのサマリ表示と稼働中コンテナのリソース使用量表示
- コンテナ一覧、起動、停止、再起動、削除、詳細表示、ログ表示、対話的execシェル
- イメージ一覧、pull、イメージからの起動、削除
- ボリューム一覧、作成、削除
- ネットワーク一覧、作成、削除
- WSL連携状態とWSLリソース制限を扱う設定画面

管理対象のWSL ContainersはPublic Preview中のため、ランタイムの挙動やAPIは変わる可能性があります。
現在の仕様サマリと一次情報源は
[`docs/reference/wsl-containers-platform.md`](docs/reference/wsl-containers-platform.md)
を参照してください。

## コンテナー端末

Shellは既存の`wslc` backendを維持し、`exec -it`のコンテナーTTY、ConPTY、
ローカル同梱xterm.jsで表示します。**Microsoft Edge WebView2 Evergreen Runtime**が必要です。
不足時は明示的にエラーを表示し、旧入力欄へ無言で切り替えません。CDNやNode.js runtimeは不要です。
renderer/runtime異常時はexecを切断します。原因を解消してアプリを再起動してから再接続してください。

端末面へ直接入力し、矢印・Tab・履歴はコンテナー内shellが扱います。
Ctrl+Cは割込み、Ctrl+DはEOF、Ctrl+Shift+Cは選択範囲のコピー、
Ctrl+Shift+Vは確認付き貼付け、Ctrl+Shift+Escapeは端末からのフォーカス移動です。
inlineとpopoutは同じ端末を共有します。popoutを閉じてもexecは維持し、
**Close shell**で切断します。アプリはコマンド履歴を記録しませんが、
shell自身がコンテナー内に保存する可能性があります。

固定版xterm.js/fit addonとMITライセンスは
`src\WslContainersDesktop.App\Terminal\vendor`へcommitし、MSIXへ同梱します。
通常の.NETビルドはoffline assetsを使います。依存変更をレビューした上で更新する場合は
`src\WslContainersDesktop.App\Terminal`で`npm ci --ignore-scripts`、
`node vendor.mjs`を実行し、lockfile・assets・ライセンスを一緒に更新します。

## アーキテクチャ

クリーンアーキテクチャを意識した4層構成を採用しています。

| 層 | 責務 |
|---|---|
| Domain | エンティティ、値オブジェクト、ドメインルール |
| Application | ユースケース、外部依存の抽象(interface) |
| Infrastructure | `wslc` CLI連携、具体的なシステムI/O |
| Presentation | 全画面のReactor Component/Hooks、immutable共有状態とruntime owner、WinUI host/interop、ナビゲーション、ローカライズ、DI構成 |

現在の構成スナップショットは
[`docs/design/architecture-overview.md`](docs/design/architecture-overview.md)、
採用理由は [ADR-0005](docs/adr/0005-adopt-clean-architecture-layering.md) を参照してください。

## ドキュメント

| ディレクトリ | 内容 |
|---|---|
| [`docs/specs/`](docs/specs/README.md) | 個別機能の仕様書（何を作るか） |
| [`docs/design/`](docs/design/README.md) | 現在の設計の最新スナップショット |
| [`docs/adr/`](docs/adr/README.md) | 設計判断・プロセス決定の記録 (Architecture Decision Record) |
| [`docs/reference/`](docs/reference/README.md) | WSL Containers等、外部プラットフォームの仕様参照資料 |
| [`docs/privacy-policy.md`](docs/privacy-policy.md) | Microsoft Store提出用のプライバシーポリシー |

## AIコーディングエージェントでの開発

本リポジトリは GitHub Copilot CLI 等のAIコーディングエージェントを用いた開発を前提としています。
軽量なTDD・ADR・設計原則とruntime優先のモデル運用は[`AGENTS.md`](AGENTS.md)にまとめています。
リポジトリ専用agentは定義せず、重要な変更は必要に応じて組み込みagentを使い、
実装とは別contextで読み取り専用レビューを行います。専用skillはStoreリリース手順だけです。

## ビルドとテスト

対象アーキテクチャと同じネイティブWindowsホストでビルドとテストを実行します。追加のMSBuildプロパティは不要です。

```powershell
# ARM64
dotnet build WslContainersDesktop.slnx -p:Platform=ARM64
dotnet test tests\WslContainersDesktop.App.Tests\WslContainersDesktop.App.Tests.csproj -p:Platform=ARM64

# x64
dotnet build WslContainersDesktop.slnx -p:Platform=x64
dotnet test tests\WslContainersDesktop.App.Tests\WslContainersDesktop.App.Tests.csproj -p:Platform=x64
```

## セットアップ（Copilot CLIでの開発に必要なplugin）

このリポジトリのCopilot運用には、以下のplugin/marketplaceが必要です。未導入の環境では以下を
実行してください（Copilot CLIのユーザー設定に対する変更のため、リポジトリのクローンだけでは
再現されません）。

```powershell
copilot plugin marketplace add dotnet/skills
copilot plugin install dotnet@dotnet-agent-skills
copilot plugin install dotnet-test@dotnet-agent-skills
copilot plugin install dotnet-msbuild@dotnet-agent-skills
copilot plugin install dotnet-nuget@dotnet-agent-skills
copilot plugin install microsoftdocs/mcp
```

複数の `copilot plugin install` を同時並行で実行すると、marketplaceのgit clone処理が競合し破損する
ことがあります。必ず1つずつ順番に実行してください。

`winui`/`dotnet`（awesome-copilot marketplace）は個々の開発環境で別途導入済みである前提です。

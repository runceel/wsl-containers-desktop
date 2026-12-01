# 設計ドキュメント運用ルール

`docs/design/` 配下のドキュメントは、**現時点のシステムの姿を示す最新スナップショット**である。

## 原則

- **過去の経緯・検討の変遷・却下した代替案は書かない。** それらは [`docs/adr/`](../adr/README.md) に記録する。
- ドキュメントは常に「今この瞬間の設計はどうなっているか」だけを説明する。
  実装が変わったら、そのつどこのドキュメントを**上書き更新**する（追記して履歴を残すのではない）。
- 「なぜこの設計になったか」を説明したくなったら、本文には理由を書かず、
  該当するADRへのリンク（例: `詳細は ADR-0005 を参照`）を1行添えるだけにする。
- Gitの差分・PR履歴が経緯の記録であり、ドキュメント自体に経緯を持たせる必要はない。

## ドキュメント構成

| ドキュメント | 内容 |
|---|---|
| [`architecture-overview.md`](architecture-overview.md) | システム全体のレイヤー構成・依存関係の現在のスナップショット |
| [`design-policy.md`](design-policy.md) | WinUI / Fluent Design に基づくUI・ビジュアルデザイン方針の現在のスナップショット |
| [`presentation-navigation.md`](presentation-navigation.md) | Presentation層のナビゲーション基盤・ローカライズ基盤・DI構成の現在のスナップショット |
| [`dashboard-view.md`](dashboard-view.md) | DashboardのReactor表示・immutable stateとruntime所有・部分失敗・共有ナビゲーション |
| [`containers-view.md`](containers-view.md) | コンテナ一覧・詳細・ログ・シェルのReactor表示、immutable shared sessionとnative popoutの所有境界 |
| [`images-view.md`](images-view.md) | イメージ一覧のReactor表示・immutable shared state・runtime ownerとnative dialogの境界 |
| [`volumes-view.md`](volumes-view.md) | ボリューム一覧のReactor表示・immutable shared state・runtime ownerの現在のスナップショット |
| [`networks-view.md`](networks-view.md) | ネットワーク一覧のReactor表示・共有状態・system/in-use保護と非同期操作の所有境界 |
| [`settings-view.md`](settings-view.md) | SettingsのReactor表示・immutable shared state・runtime ownerとWSL設定永続化の現在のスナップショット |
| (機能追加に応じて追加) | 個別機能の設計ドキュメントは `docs/design/<feature-name>.md` として追加していく |

## 更新のタイミング

- 設計・実装が確定した時点で、関連ドキュメントを実際の構成へ追随させる。
- 文書更新に専用agentや形式的なフェーズを要求しない。
  [`AGENTS.md`](../../AGENTS.md)の文書・ADR契約に従う。

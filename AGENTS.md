# AGENTS.md — Hakonexa 開発ガイド

プロジェクト・セットアップ・ビルドコマンドは[`README.md`](README.md)を参照。
現在の運用は[ADR-0022](docs/adr/0022-use-built-in-independent-review.md)による。

## 設計原則

- 依存は外側から内側へ。Domainは独立、ApplicationはDomain、
  InfrastructureとPresentationはApplication/Domainに依存する
  （[ADR-0005](docs/adr/0005-adopt-clean-architecture-layering.md)）。
- Infrastructureの具象型はComposition Rootの`App.xaml.cs`で組み立て、
  画面・状態処理はApplicationの抽象を使う。既存backendとDIは実装済み。
- 責務・副作用境界を分け、既存機能・UXを維持する。Reactor移行では共有状態と
  runtime ownerを分離し、WinUI host/theme/interop、MSIX、既存CLIを保持する。
  WSL設定先やCI/CD新設をUI移行へ混ぜない。
- WSL ContainersはPublic Preview。実装前に
  [`docs/reference/wsl-containers-platform.md`](docs/reference/wsl-containers-platform.md)と
  Microsoft Learn等の一次情報で対象仕様を確認する。

## TDD

- 変更する振る舞いは、意図した失敗テスト→最小実装→外部挙動不変のRefactorで進める。
  通常は同じ実装contextで行い、6フェーズ・担当agent・形式的な承認待ちを強制しない。
- 入力・期待値を具体化し、Redは意図したアサーションの失敗を確認する。
  コンパイル・環境エラーはRedの証拠にしない。必要な最小シグネチャ・決定済み固定値スタブだけは許可する。
- Greenでは期待値を実装に合わせて変えず、対象のテストを通す最小実装だけを行う。
  Refactorでも外部挙動と期待値を維持する。仕様不足や反復失敗は証拠に基づき再評価する。
- 既存のMSTest runnerで対象・影響範囲を検証する。広範囲の変更は全suite、
  UI変更は既存`winui-ui-testing`で必要なE2Eを行う。未実行・失敗を成功扱いにしない。
  機械的修正や文書更新だけのためにTDDサイクルを作らない。

## ADRと文書

- 重要な設計判断・既存方針の変更は[`docs/adr/`](docs/adr/README.md)へ記録する。
  軽微な修正は不要。最大番号+1の`NNNN-kebab-case-title.md`を使い、索引も更新する。
- 過去ADRのContext/Decision/Consequencesは不変。覆す場合は新ADRを追加し、
  旧ADRのStatusと索引だけを`Superseded by ADR-XXXX`へ更新する。
- [`docs/design/`](docs/design/README.md)は実装と一致する現在の姿へ上書きする。
  経緯は書かずADRへリンクする。外部仕様は`docs/reference/`に置く。

## Agentとモデル

- リポジトリ専用agentは定義しない。重要な変更は、実装とは別contextの
  読み取り専用レビューを行う。必要時にCopilot組み込みrubber-duck等を使い、
  編集・shell・再委譲・再帰レビューを禁止し、重大な指摘は解消する。
- 通常の実装・TDD・ADR執筆・小修正は直接行う。汎用agentは調査隔離、
  独立並列作業、大量build/test出力の隔離が必要な場合だけ使い、作業の種類で必須にしない。
  委譲時は仕様・規約・変更範囲・実行証拠を渡し、実際の登録とtool制限を確認する。
- 固定モデルとGPT-only制約は設けない。`task`の`model`・`reasoning_effort`・`context_tier`は
  通常省略し、runtimeのユーザー設定を優先する。明示指定と管理者ポリシーを尊重する。
- Fusionは許容するがID/tierを固定・推測せず、内部critiqueを独立レビューと同一視しない。
  親モデルや個人・外部資産を無断で変更せず、利用不能を別モデルへの無断変更で隠さない。

## 技術固有の手順と規約

- C#/Reactor: [`.github/instructions/csharp.instructions.md`](.github/instructions/csharp.instructions.md)
- 残存XAML: [`.github/instructions/xaml.instructions.md`](.github/instructions/xaml.instructions.md)
- MSTest: [`.github/instructions/tests.instructions.md`](.github/instructions/tests.instructions.md)
- リポジトリ固有skillは[Storeリリース手順](.github/skills/store-release-workflow/SKILL.md)のみ。
  ビルド・起動・UI検証・package生成は既存の`winui-dev-workflow`、`winui-ui-testing`、
  `winui-packaging`、`run-tests`等を必要時に再利用し、重複skill/toolを作らない。

## 安全境界

- ユーザーの既存変更・共有環境を壊さない。破壊的操作、admin権限が必要な導入、
  WSL/他利用者のcontainer停止は承認なしに行わない。
- push・PR作成・公開・mergeは依頼と承認の範囲を守る。merge前に人間へ知らせて
  レビュー機会を確保し、リリース公開は別途確認する。秘密情報をcommit・公開しない。

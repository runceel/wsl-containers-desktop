# 0020. モデル選択をruntimeへ委ねてワークフロー契約を維持する

## Status

Superseded by ADR-0021

## Context

- [ADR-0019](0019-adopt-gpt-role-routing-and-workflow-contracts.md)はGPTモデル名・推論強度・
  エスカレーション順と、厳密なTDD・独立レビューの契約を一体で規定していた。
- 固定モデルの一部が現在の実行環境で利用できず、agents・skills・instructionsの重複指定が
  作業再開を妨げた。Reactor移行ではMVVM前提の規約とも整合する必要がある。
- ユーザーはモデル固定とGPT-only制約を外し、runtimeのユーザー設定を優先する方針を承認した。
  Fusionは許容するが、特定ID・tierの固定や実行中の親モデル切り替えは要求していない。
- 2026-11-30に確認した[custom agents設定](https://docs.github.com/en/copilot/reference/custom-agents-configuration)
  は、`model`未指定時に既定モデルを継承すると説明している。
  [CLIのモデル選択](https://docs.github.com/en/copilot/how-tos/copilot-cli/use-copilot-cli/choose-a-model)では
  セッション選択と既定設定が区別され、project・管理者・明示呼び出しの設定が優先する場合がある。
- [Copilot Fusion](https://docs.github.com/en/copilot/concepts/models/copilot-fusion)は単一モデルではなく
  runtime router/orchestratorで、モデル構成・推論強度・実行パターンが変わり得る。
  GPT-onlyを保証するものでも、リポジトリの独立レビュー契約を保証するものでもない。
- 固定名を別のGPTへ置き換える案は利用環境への依存を残す。全役割を特定Fusion ID/tierへ固定する案は
  ユーザー設定を妨げ、表示名とホストAPI IDの未確認の対応にも依存する。

## Decision

- ADR-0019を置き換え、リポジトリ内のモデル選択をruntimeのユーザー設定へ委ねる一方、
  6フェーズ・厳密なTDD・役割分離・独立レビューの契約は維持する。
- 6つの専用agentの固定`model`と、skills/instructionsの固定モデル・GPT-only規則を撤去する。
  `task`の`model`・`reasoning_effort`・`context_tier`は通常省略する。
  ユーザーの明示指定と管理者ポリシーを尊重し、個人・外部資産や親モデルを無断で変更しない。
  Fusionは使用可能だが、特定ID/tierや表示名との対応を推測して固定しない。
- 機能設計、詳細設計、テスト設計、Red→Green→Refactor、全体テスト（UIはE2Eを含む）、
  振り返りの順序とDoDを維持する。1サイクルは1振る舞いとする。
  Redはレビュー済みの具体的アサーションで失敗する証拠を必要とし、
  コンパイル用のレビュー済み最小シグネチャ・固定値スタブだけを例外とする。
  Greenではテストを変更せず、Refactorでは外部挙動・期待値を変えない。
- 同じ失敗の修正が2回失敗したら反復を止め、証拠を親へ返して設計・実装方針・環境を再評価する。
  固定モデル順で昇格しない。仕様不足は設計へ戻し、未実行・利用不能・失敗を成功扱いにしない。
  明示指定や専用agentが利用不能なら停止して対応を確認する。
- 詳細設計・テスト設計・振り返りは、作成担当とは別contextの読み取り専用reviewerが確認する。
  編集・shell・再委譲・再帰レビューを禁止し、Fusion内部のcritiqueで代替しない。
  未登録時だけ明示的な読み取り専用制約付き代替を使い、専用tool制限と同等とは扱わない。
- 機械的な独立バッチだけをquick-fixの対象とし、直接2回以内で済む小修正は委譲を強制しない。
  この例外をTDDフェーズ分離に適用しない。確定仕様・規約・変更範囲・実行証拠を各agentへ渡す。
- 4層の依存方向、MSTest、ADR本文不変、現在の設計スナップショット、
  既存テスト/packaging skills再利用、公開・mergeのユーザー承認は維持する。
  Reactor用Presentation規約はComponent/Hooks・immutable共有状態・runtime owner・
  WinUI interopの責務とUIアクセシビリティ/resourcesを明記し、残存XAMLと既存backend/DIを維持する。
  このADR自体はReactor移行が完了したことを意味しない。

## Consequences

- 利用不能な固定モデルによる作業停止を避け、モデル運用を変更しても品質契約を維持できる。
  運用の正は[`AGENTS.md`](../../AGENTS.md)とし、個々のskillは方針を再定義しない。
- 役割別コスト・使用モデルは固定されない。Fusionの追加呼び出しが遅延や消費量を増やす場合があり、
  品質・費用最適とは断定せず、完了品質・手戻り・時間・実消費で比較する。
- ホストや個人profileの優先順位により、リポジトリ編集だけではモデル/規約/tool制限の適用を保証できない。
  実際のagent登録・権限・実行結果を確認し、未確認のruntime固有frontmatterを無条件に追加しない。
- ADR-0019のContext/Decision/Consequencesは保持し、StatusとADR索引だけを更新する。
  現行UIの設計文書は、移行実装に追随して更新する。

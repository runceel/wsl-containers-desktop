# 0022. 専用agentを定義せず組み込みagentで独立レビューを行う

## Status

Accepted

## Context

- [ADR-0021](0021-simplify-agent-workflow.md)は軽量な運用へ変更したが、
  リポジトリ専用の読み取り専用rubber-duckを残していた。
- ユーザーは、現用途では独自review profileを維持する価値がないとして、
  専用agentをゼロにし、必要時にCopilot組み込みagentを利用する構成を要求した。
- レビューの独立性と読み取り専用の制約は、リポジトリ専用profileの有無と分離できる。
  モデル固定や再帰的レビューを再導入する要求ではない。

## Decision

- ADR-0021を置き換え、リポジトリ専用agentを定義しない。
  必要なレビューには、利用可能なCopilot組み込みrubber-duck等を使う。
- 重要な変更は実装とは別contextの読み取り専用レビューを行う。
  編集・shell・再委譲・再帰レビューを禁止し、重大な指摘を解消する。
  Fusion内部critiqueを独立レビューと同一視しない。
- その他のADR-0021の軽量TDD・ADR記録・設計原則・runtime優先・技術規約・
  安全境界を維持する。親モデルや個人・外部資産は変更しない。
  現在の運用は短い[`AGENTS.md`](../../AGENTS.md)へ反映する。

## Alternatives considered

- 専用rubber-duckを維持する: 共通のreview profileを配布できるが、
  現用途ではAGENTSの契約と組み込みagentで足り、独自資産の維持を増やすため採用しない。
- 独立レビューも撤去する: 資産は減るが、重要な変更の別contextによる確認を失うため採用しない。

## Consequences

- 専用profileの重複と保守をなくし、レビューの目的・制約・証拠に集中する。
- 組み込みagentの利用可能性とtool制限を確認し、読み取り専用の依頼を明示する必要がある。
  agent名や内部critiqueだけで品質を保証せず、未実行の検証を成功扱いにしない。
- 過去ADR本文は維持し、ADR-0021のStatusと索引だけを更新する。
  承認済みReactor移行の範囲と互換性ゲートは変更しない。

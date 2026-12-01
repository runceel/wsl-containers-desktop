# 0021. TDDとADRの契約を残してagent運用を軽量化する

## Status

Superseded by ADR-0022

## Context

- [ADR-0019](0019-adopt-gpt-role-routing-and-workflow-contracts.md)のモデル固定は、
  [ADR-0020](0020-delegate-model-selection-to-runtime.md)でruntime優先へ変更した。
  ただし6フェーズ・フェーズ専用agent・重複する手順skillは残っていた。
- ユーザーは、専用agentを独立した読み取り専用rubber-duckだけにし、
  TDD・ADR・設計原則を短いAGENTSへまとめる軽量構成を要求した。
  モデル固定/GPT-only解除とruntime優先は維持する。
- フェーズごとにcontextを切り替える運用は、通常の小さなTDDサイクルでも
  引き継ぎと形式的承認を増やす。agentやskillの存在自体を品質証拠にすることはできない。
- 重要な判断の記録、意図したRed証拠、責務・副作用境界、独立した確認、
  公開や破壊的操作の承認は、モデルや担当agentの固定とは分離して維持できる。

## Decision

- ADR-0020を置き換え、リポジトリの必須運用を短い[`AGENTS.md`](../../AGENTS.md)へ集約する。
  6フェーズ、フェーズ別agent、固定モデル昇格、形式的な承認待ちを強制しない。
- 変更する振る舞いは、具体的な期待値で意図した失敗を確認してから最小実装し、
  外部挙動・期待値を維持してRefactorする。通常は同じ実装contextで行う。
  コンパイル用の決定済み最小シグネチャ・固定値スタブ以外を先に実装せず、
  コンパイル/環境エラーをRedの証拠にしない。既存runnerで対象・影響範囲を検証する。
  未実行・失敗を成功扱いにせず、仕様不足や反復失敗は証拠に基づき再評価する。
- リポジトリ専用agentは読み取り専用rubber-duckだけにする。
  独立した確認が必要なレビューは作成担当とは別contextで行い、
  編集・shell・再委譲・再帰レビューを禁止する。Fusion内部critiqueで代替しない。
  通常の実装/TDD/ADR/小修正は直接行い、汎用agentは調査・並列作業・大量出力の隔離が必要な場合だけ使う。
- TDD Red/Green/Refactor、ADR Writer、Quick Fixの5 profilesと、
  feature-workflow、adr-workflow、design-doc-maintenanceの重複skillを削除する。
  具体的なStoreリリース手順は残し、build/test/UI/packageの既存手段を必要時に再利用する。
  巨大な代替skillや新tool/pluginは追加しない。
- 重要な設計判断・既存方針変更はADRで記録し、軽微な修正には要求しない。
  旧本文は不変で、superseding ADRとStatus/索引更新を使う。
  現在の設計は実装に追随し、経緯はADR、外部仕様はreferenceへ分離する。
- clean architectureの依存方向、責務分離、副作用境界、既存機能/UXを維持する。
  Reactorのresources/localization/UIA/keyboard/theme/WinUI interop規約と
  残存XAMLの規約は小さい技術別instructionsに残す。
- モデルと推論設定はruntimeのユーザー設定を優先し、呼び出しのmodel/reasoning_effort/context_tierは通常省略する。
  Fusionを許容するが特定ID/tierを推測・固定せず、親モデルや個人・外部資産を無断で変更しない。
  ユーザー制約・管理者ポリシー・公開/merge・破壊的操作の承認境界を維持する。

## Consequences

- 引き継ぎや重複ルールを減らし、必要な品質証拠と具体的な実装へ集中できる。
  全変更へ独立レビューを強制しないため、独立した確認が必要なリスクは担当が明示する。
- 担当agentやモデル名は品質保証ではない。Red/Green結果、影響範囲、独立レビューの指摘、
  未確認事項を根拠に判断し、runtimeの利用不能や制約を隠さない。
- ADR-0019→ADR-0020→本ADRの置換関係を索引に反映し、過去本文を変更しない。
  [ADR-0001](0001-record-architecture-decisions.md)のADR運用、
  [ADR-0010](0010-adopt-di-container-for-presentation.md)のDI方針は、
  支援skillへの歴史的な言及を除去するためだけに覆さない。
  過去ADRに残る廃止済profile/skillへの参照は当時の記録として保持する。
- この運用変更はReactorの互換性や移行完了を意味しない。承認済みの移行範囲・互換性ゲートは維持する。

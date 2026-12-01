---
description: 'C# コーディング規約とクリーンアーキテクチャの層間依存ルール'
applyTo: '**/*.cs'
---

# C# コーディング規約

## 基本方針

- `Nullable` を有効にする。`string?` 等のnull許容を明示し、`!`（null forgiving演算子）の濫用を避ける。
- 非同期メソッドは `Async` サフィックスを付け、`Task`/`Task<T>` を返す。UIスレッドをブロックする
  同期待機（`.Result`, `.Wait()`）は使わない。
- `var` は右辺から型が自明な場合のみ使う。
- 例外は「本当に例外的な状況」でのみ使い、通常の制御フローに使わない。
- パブリックAPI（クラス・メソッド）にはXMLドキュメントコメントを付ける。

## クリーンアーキテクチャの層間依存ルール（[ADR-0005](../../docs/adr/0005-adopt-clean-architecture-layering.md)）

プロジェクトは Domain / Application / Infrastructure / Presentation の4層に分割する方針。
詳細は [`docs/design/architecture-overview.md`](../../docs/design/architecture-overview.md) を参照。

コードを書く・変更する際は、必ず以下を守ること。

| 層 | 依存してよいもの | 依存してはいけないもの |
|---|---|---|
| Domain | なし | Application, Infrastructure, Presentation, WinUI/フレームワーク全般 |
| Application | Domain | Infrastructure, Presentation, WinUI |
| Infrastructure | Application, Domain | Presentation |
| Presentation (Component/Hooks/状態/WinUI interop) | Application, Domain | Composition Root以外からInfrastructureの具象クラスを直接参照・生成すること |

- 新しいクラスを追加するときは、まずどの層に属するかを判断してから配置する。
- Application層に置くべきインターフェース（例: `IContainerRuntimeClient`）を
  Infrastructure層やPresentation層に定義しない。
- 画面・状態処理からInfrastructureの具象型を直接参照するコードを見つけたら、それは設計違反。
  Application層の抽象を経由するよう修正する。

## Reactor (Presentation層)

- UI構築はComponent/Hooks、共有する表示状態はimmutable snapshotとpure reducerで扱う。
  新しいViewModel・`ObservableObject`・`RelayCommand`へ置き換えて移行済みとしない。
- 入力・選択・busy/error/statusは画面を越えて必要な寿命に保持する。複数Windowへ同一sessionを渡し、
  `UseExternalStore`にはstable subscribeと変更時だけidentityが変わるsnapshot getterを渡す。
- render/reducer中にI/Oを実行しない。Applicationの抽象経由の非同期操作、CTS・reader・queue、
  request/session世代はruntime ownerが管理する。stale結果と二重実行を排除し、失敗は明示する。
- WinUI型とcontrol/window参照はhost/interop ownerに限定し、pure state/reducerに持たせない。
  terminalなhost破棄では明示Disposeで購読を解放する。一時Unloadedとterminal破棄を区別する。
  Hookの同期cleanupへ非同期終了の同期待機を押し込まず、ownerが終了taskを追跡する。
- C#で構築するUIも既存のAutomationId/AutomationName、keyboard操作、focus、IME・caretを維持する。
  表示文字列は既存`.resw`とResourceLoaderを使い、title/tooltip/header/placeholderを欠落させない。
- 既存theme resources、Light/Default/HighContrast、列幅・固定アクション領域・仮想化を維持する。
  WinUI Window/App.xaml/themeと必要な独自control interopは残してよい。残存XAMLには
  [`xaml.instructions.md`](xaml.instructions.md)を適用する。

## 命名規則

- クラス・メソッド・プロパティ: `PascalCase`
- ローカル変数・パラメーター: `camelCase`
- プライベートフィールド: `_camelCase`
- インターフェース: `I` プレフィックス（例: `IContainerRuntimeClient`）

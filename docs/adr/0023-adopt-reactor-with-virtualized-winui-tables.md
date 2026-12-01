# 0023. Reactorと仮想化WinUI表でPresentationを構築する

## Status

Accepted

## Context

- ユーザーは全画面と共有状態をMicrosoft.UI.Reactor/Hooksへ移し、ViewModelを撤去することを承認した。
  既存backend、WinUI/MSIX、既存機能/UXとアーキテクチャ境界を維持する。
- 表は[ADR-0018](0018-adopt-resizable-table-layouts-with-fixed-action-rails.md)の列幅保持、
  Star/最小幅、固定アクションレール、keyboard/UIA、仮想化の契約を持つ。
- ユーザーは独立調査を依頼し、TableViewへ置換するか従来表を移すか、
  既存機能/UXを保てる中で簡単な方式の選択を委任した。
- [公式TableView](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/table-view)は
  Experimental SDKで公開される。[2.6.6-experimentalのIDL](https://github.com/microsoft/microsoft-ui-xaml/blob/winui3/release/2.6.6-experimental/src/controls/dev/TableView/TableView.idl)では
  trailing freezeが未実装で、標準resizeはStarをPixelへ変えるため、既存契約には追加工事が必要である。
- Reactor preview.18は現行WinUI/Runtimeと整合する。typed ListViewには遅延mount/recycleと
  stable keyed差分が実装されているが、guideの記載だけで仮想化を判断できない。

## Decision

- PresentationのUIは固定版Microsoft.UI.Reactor preview.18のComponent/Hooksで構築し、
  画面・行ViewModelとMVVM binding/commandsを撤去する。
  共有する入力・選択・busy/error/statusはimmutable session snapshotとpure reducerに保持する。
  I/O・reader・cancel/終了はruntime ownerが担い、Applicationの抽象を使う。
- 表は従来ListView＋GridのUXを保持し、Reactorのtyped仮想化ListViewと最小typed WinUI interopへ移す。
  headerは一覧外、列幅は共有UI機構のプロセス寿命とし、ADR-0018の契約を維持する。
  immutable row identityをstable keyにし、操作・busy/sessionをrow寿命へ閉じ込めない。
- App/Window/theme/resourcesと必要なWinUI interop、既存backend・DI・MSIXを維持する。
  別Windowにも同じsessionを渡し、一時Unloadedとterminalな明示Disposeを区別する。
  共有readerの非同期終了をHookの同期cleanupでブロックしない。
- TableView/Advanced.DataGrid/third-party表control、および表目的のExperimental SDKへの変更は行わない。
  実体化/差分/recycle/cleanup、UX、x64/ARM64配布と任意x86は既存probeで検証する。
  重大な非対応を実測した場合は範囲を拡大せず判断を戻す。

## Alternatives considered

- TableViewへ置換する: 列機構を標準controlへ寄せられるが、SDK切替、固定rail/Star保持、
  immutable identityとcell lifecycleの追加工事があり、今回の最小移行として採用しない。
  Experimental SDKがStoreで必ず拒否されるという判断ではない。
- 既存Pageを丸ごとhostする: 一時bridgeには使えるが、ViewModel撤去とComponent/Hooks移行を満たさない。
- table adapterや表controlを新規に全面実装する: 既存の列機構を再使用できるため不要。

## Consequences

- backendと表の操作性を保ち、UI宣言と共有状態、副作用の所有を分離できる。
- Preview APIの変更リスクとtyped interopの保守は引き受ける。source実装だけを実動作保証とせず、
  keyed更新/仮想化/再利用/解放、focus/UIA/themeと配布を実測する。
- このADRは方式の決定であり、移行完了を意味しない。現在の設計文書は実装に追随して更新し、
  旧MVVM専用の決定は実際に置換する範囲を確認して履歴不変で扱う。ADR-0018のUX契約は覆さない。

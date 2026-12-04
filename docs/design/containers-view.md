# Presentation層: コンテナの共有状態と表示host

## 責務と依存方向

コンテナの一覧・詳細・ログ・シェルは、Reactor Component/Hooksによる表示、
immutable session snapshotとpure reducer、非同期操作を所有するruntimeで構成する。
共有runtimeはComposition Rootで個別のsingletonとして登録し、Application層の
コンテナ管理ポートとUI dispatcherの抽象だけに依存する。採用判断は
[ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md)を参照。

| session | 所有する状態と副作用 |
|---|---|
| 一覧 | authoritative行と検索・状態filter・表示順のprojection、可視ID選択、単一batchと個別結果、ID単位のbusy、取得と起動・停止・再起動・削除 |
| 詳細 | 選択中の詳細snapshot、表示、取得と選択世代 |
| ログ | 選択、表示・pause・error、bounded出力、snapshot取得とlive reader |
| 簡易シェル | 選択・入力・メモリ履歴・busy・接続状態、非TTY execと行送信・結果reader |
| ターミナル | 独立した選択・接続状態、PTY exec・raw入力・resize・順序付き出力reader |

Page、Dashboardからの導線、popoutは同じsessionを共有する。
Reactor hostとnative controlをsessionに含めず、行のrecycleや画面の再生成に
業務操作・reader・busyの寿命を結び付けない。ログやシェルの出力更新は一覧の表示から分離する。

## 表と操作の同一性

従来のListView＋Gridと共有の列レイアウト機構を使用し、headerは一覧外に置く。
名前列のStar、最小幅、固定アクション領域、keyboard/UIAとページ再訪時の幅を維持する。
共通契約は[デザイン方針](design-policy.md#表形式一覧)と
[ADR-0018](../adr/0018-adopt-resizable-table-layouts-with-fixed-action-rails.md)を参照。

行のstable identityと操作対象のIDを区別する。実状態とbusyの変化でrow keyを変えず、
同keyの更新でsource Resetや全行の再生成を行わない。
検索・状態filter・並べ替えはPresentationだけで適用し、backendの取得契約と元の順序を変えない。
表示条件は一覧sessionに属し、画面再生成やrefreshで失わない。
非同期操作の結果は捕捉済みの古い行ではなく、共有sessionの対象IDへ反映する。
取得世代とmutationの境界によって、古い取得結果による削除済み行の復活や新しい失敗の消去を防ぐ。
操作成功後の再取得失敗では、受理した操作結果を巻き戻さない。

確認ダイアログはPageが所有する。確認後もhostが有効であることを要求し、
破棄後の承認で削除を開始しない。native menuの購読とUIAはrowの再利用時も最新の対象を使う。

## 一括起動・停止の安全境界

一括対象は可視行の明示的なID選択だけであり、検索・状態filter変更で解除する。
refreshや操作で非表示・消失した対象を除き、並べ替えでは選択の同一性を保持する。
選択は共有一覧sessionに属し、共通ListViewのSelectionMode=Noneや固定アクション領域を変更しない。
判断は[ADR-0024](../adr/0024-bound-container-batches-to-explicit-visible-selection.md)を参照。

停止の確認はPageが所有し、対象名とIDを提示する。承認を選択世代に限定し、
host破棄・対象identityや可視性の変化を越えて操作しない。runtimeは各対象の操作可能状態と
ID単位の排他を再検証する。一括実行中は追加batchと行のライフサイクル操作を抑止する。
処理済みの成功・失敗・対象外は行から独立した一覧sessionに保持し、部分失敗で残りを打ち切らない。
最後に一覧を再同期するが、成功済み操作をtransactionとして巻き戻さない。
対象操作は起動・停止だけで、削除・再起動や非表示の暗黙選択へ拡張しない。

## 共有readerと入力

ログは既存snapshotとlive readerを区別し、実行中の対象だけを追跡する。
表示・pause・反映待ちの出力は上限付きで、同文面にも別のstable identityを与える。
pause、clear、選択変更、closeで古い出力が再表示されない。
末尾追従はnative WinUIのinverted-list契約を使用する。

ログの検索文字はinline/popoutで共有し、大文字小文字を区別しないリテラル部分一致で
保持中の出力の表示だけを絞り込む。検索はsnapshot取得、live reader、pause buffer、
5000行の保持上限とstable identityに影響しない。検索解除で保持中の全行を再表示する。
表示ログのコピーは操作時の絞り込み済み全行を順序どおり改行結合したsnapshotが対象で、
空表示では無効化し、成功とclipboard失敗をreaderのstatusとは別に共有表示する。
clipboardのWinUI/WinRT処理はComponent側のhost境界に置き、runtimeへ渡すdelegateをfakeに
差し替えて、テストでホストのclipboardを変更しない。

簡易シェルとターミナルは独立したruntime/sessionであり、open、hide、Disconnectは他方を変更しない。
同一対象のlive execを再利用する。各モードの別対象への切替は、現在と変更先の名前/IDを提示して
明示的な切断・切替承認を必要とする。キャンセルはexec、入力と出力を維持する。
最新一覧で対象の実行状態を承認前後に確認し、事前拒否では現在の接続を終了しない。
承認後は旧readerと接続の終了を待つ。新規接続失敗を旧接続の復旧として扱わない。
古い接続・reader・送信の結果を新しい選択へ混入させず、失敗と通常の切断を区別する。

メインの簡易シェルは既存のtextbox、Enter送信、結果一覧とメモリ履歴を使用する。
行終端追加とIME-safe Enterの契約を維持し、非TTY execへ送る。
送信コマンドは同じ上限付きメモリ出力へ時系列に混在させ、送信中・送信済み・送信失敗を区別する。
書き込み前に表示位置を確保し、その送信による出力が先行しないようにする。
完了境界・終了コード・実作業ディレクトリは推測しない。コマンド行はexec寿命に限定し、
接続終了時に除去する。履歴の消去とは独立して扱い、disk/log/telemetryへ保存しない。
ターミナルとはcd、環境変数、実行中コマンドを共有せず、両画面でこの境界を案内する。
簡易シェルは対象名と短い接続状態を固定見出しに表示し、完全な名前/IDはtooltipで参照する。
入力・送信は親から有限高を受け取る操作面のfooterに固定し、出力だけをスクロールさせる。
簡易シェルの送信受理は共有sessionから各hostへの末尾表示要求となるが、閲覧位置と追従の
一時停止はhostごとに所有し、readerや出力保持を停止しない。保持中の閲覧対象を安定した
出力identityで扱い、対象変更やhost破棄を越えて古いスクロール要求を適用しない。
この閲覧制御はログとターミナルの追従契約から独立する。
Details/Logsのスクロール領域とは分離し、狭い高さでは補足側を折り畳む。
履歴、切断、接続を維持するpanel非表示と非共有/privacyの説明は標準Flyoutへまとめる。
長いエラーは短い表示と全文を読める操作を残し、入力領域を押し出さない。
native端末titleは対象名、短いIDと用途を維持して現在対象へ追従する。

ターミナルの操作面はWebView2上の単一xterm.jsであり、Applicationの端末ポートを通じて
raw入力と文字単位resizeを送る。line editing、矢印キー、Tab、制御キーと履歴は
コンテナー側TTY/shellへ委ね、行終端追加やアプリ独自履歴への記録を行わない。
アプリの非保存とshell自身のコンテナー内履歴保存を区別して案内する。
出力は上限付きで順序を保ち、parserの受理まで次の配送を待つ。ログのDropOldestを流用しない。
非表示・低速なrendererはbackpressureを発生させ得るが、VTの一部を捨てて追いつかない。

端末操作は専用Window内の標準WinUI WebView2だけで提供する。
一覧のShell操作でメインの簡易シェルを表示し、固定見出しから独立接続の端末を開く。
モード切替tabにはせず、簡易シェルの表示だけで端末接続を開始しない。
同じWindow/control/DOM/parserと画面bufferを保持し、跨Window reparentやsnapshot/replayは行わない。
Reactorにはopaqueなhost境界を渡し、route再表示で端末を再生成しない。
focus、入力、clipとaccessibilityのframework統合は標準WinUI controlを使い、
keyboard退出先は端末WindowのXamlRoot内に限定する。最終解放はUI threadで行う。
WebView2はprivate profileとローカル同梱assetsを使う。端末内容をHTMLとして評価せず、
navigation、出力によるclipboard操作や外部link起動を許可しない。貼付けはnative確認後、
同じ接続世代に限って実行する。renderer起動・通信の失敗を接続成功として扱わない。
renderer異常時はexecを終了し、修復とアプリ再起動まで新規接続を成功扱いしない。
判断は[ADR-0028](../adr/0028-separate-simple-shell-and-terminal-connections.md)を参照。

## hostと終了の境界

Pageの置換とWindowの終了では、対応するhostとnative購読を明示的に解放する。
一時的なUnloadedとは区別し、同期cleanupで非同期終了をブロックしない。
page/dialogの破棄を共有runtime全体の終了へ置き換えない。

補助Window managerはPageから独立したsingletonである。
Logsは単一popoutを生成・再activateし、Closed後は再生成する。
Logsのpopout表示後はinlineログを隠し、Closeでreaderを切断しない。
ShellのWindowは他の表示Windowが残る間Close/Hideで非表示にし、同じ端末を再表示する。
明示的なDisconnectはそのモードのexecだけを終了・joinする。
最後の表示Window終了では、全UIを解放して全runtimeのcancel/joinを待ち、
非表示端末Windowも含めてnative Windowを閉じる。
各runtimeはterminalな停止要求と完了待機を追跡し、終了後の新規作業を拒否する。
native Windowのtitlebar、Mica、icon、XamlRoot確定後のDPI設定はWinUI hostに属する。

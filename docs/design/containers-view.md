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
| シェル | 選択、共有入力・出力・busy・接続状態、exec・送信・reader |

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

シェルは同一対象のlive execを再利用し、対象変更では旧readerと接続の終了を待つ。
共有の詳細で対象が停止中と分かっている場合はexecを開始・再利用しない。
入力はWindowではなくsessionに属し、送信中の新しい編集を古い送信完了で消さない。
古い接続・reader・送信の結果を新しい選択へ混入させず、失敗と通常の切断を区別する。

通常のEnterはキー解放時に既存の送信境界へ渡す。native compositionの開始・終了で
送信を無効化し、変換確定に使ったEnterを送信へ転用しない。時間差の推測に依存せず、
上下キー・caret・IMEの標準操作を維持する。native editorのイベント購読はhostが解放する。
配送に成功したコマンドだけを、コンテナーID別に各50件・最大20対象のLRUとして
プロセス内メモリへ保持し、inline/popoutで共有する。永続化・ログ・テレメトリへ出力しない。
履歴は秘密情報を含み得ると案内し、明示的なrecall・recall前のdraft復元・対象履歴のclearを提供する。
hide/closeでは履歴を保持し、terminal shutdownで全履歴を消去する。
clear前に始まった送信が遅れて成功しても、消去済み履歴を再生成しない。

## hostと終了の境界

Pageの置換とWindowの終了では、対応するhostとnative購読を明示的に解放する。
一時的なUnloadedとは区別し、同期cleanupで非同期終了をブロックしない。
page/dialogの破棄を共有runtime全体の終了へ置き換えない。

popout managerはPageから独立したsingletonで、Logs/Shellそれぞれを単一生成・再activateし、
native Closed後は再生成する。popoutを表示してから対応するinline panelだけを隠す。
popoutのCloseはhostだけを閉じ、reader、exec、未送信入力を保持する。
inlineの明示Closeは対応するreader/execを終了・joinする。
各runtimeはterminalな停止要求と完了待機を追跡し、終了後の新規作業を拒否する。
native Windowのtitlebar、Mica、icon、XamlRoot確定後のDPI設定はWinUI hostに属する。

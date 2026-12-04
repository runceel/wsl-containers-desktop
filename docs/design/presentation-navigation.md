# Presentation層: ナビゲーション基盤とローカライズ

## 概要

PresentationはMicrosoft.UI.ReactorのComponent/HooksでShellと6画面を構築する。
共有状態と非同期操作の所有は、mounted UIから独立している。
採用理由は[ADR-0023](../adr/0023-adopt-reactor-with-virtualized-winui-tables.md)を参照。

## ナビゲーションと所有

- トップレベルの選択は型付きキーを持つimmutable sessionを唯一の情報源とする。
  Dashboardが先頭かつ既定の起動画面である
  （[ADR-0014](../adr/0014-dashboard-as-default-landing-and-first-nav-item.md)）。
  同じrouteの再選択は通知も画面の再生成もしない。Back stackは持たない。
- Reactor Shellがnative NavigationViewを制御し、選択とadaptive/light-dismissを含むpane状態を
  sessionへ同期する。native TitleBarのpane toggleも同じsessionを使う。
  wrapper APIの文字列tagは固定した型付き対応表のinterop境界だけに限定し、
  画面や業務処理へ文字列routingを広げない。Enum.Parseは使わない。
- Composition Rootが型付きrouteからComponentへのlazy factoryを構成する。
  Frame、Page派生型とPage型registryには依存しない。
  route identityの変更で前のUIを解放し、pane変更では同じ画面を維持する。
- 画面のnative ContentControl hostは、Reactor本文とダイアログのXamlRoot、Loadedを所有する。
  routeのHook cleanupはこのhostの購読とUI資源だけを解放する。
  確認中のroute破棄ではダイアログを閉じ、確認後の業務実行を許可しない。
  一時Unloadedはterminal破棄ではない。
- MainWindowはMica、48px TitleBar、iconとReactor rootを保持するWinUI hostである。
  Window終了時はrootの購読を解放する。画面hostやpopoutの破棄を、
  shared runtime/reader/execの終了と同一視しない。
- Logsのpopoutはログsessionを共有する。Shell専用Windowには、メインの簡易シェルとは独立した
  terminal sessionを渡す。各モードの対象切替には名前/IDを示す明示承認を必要とする。
  補助Window managerはroute寿命と独立したsingletonである
  （[ADR-0028](../adr/0028-separate-simple-shell-and-terminal-connections.md)）。
  非同期終了はruntime ownerが追跡し、Hookの同期cleanupでは待機しない。
- Application寿命のownerが通常のnative Closeとpopout内Closeを一元管理する。
  他の表示Windowが残る間、ShellのClose/Hideは同じWindowを非表示にして端末状態を保持する。
  最後でない通常Windowの終了では共有runtimeを停止しない。最後の表示Windowは新規表示を拒否し、
  全UIと確認dialogを解放してから全runtimeのcancel/joinを待ち、非表示Windowも含めてnative Windowを閉じる。
  終了失敗は通知のackまでWindowを保持する。XAML通知が失敗した場合は独立したnative通知を使い、
  元の失敗と通知失敗を保持する。native通知も失敗した場合は記録し、終了の再試行を可能にする。

## DIと副作用境界

Composition RootはAppに置く。Infrastructureの具象型はここでApplicationの抽象へ登録し、
画面・状態処理から直接生成しない
（[ADR-0010](../adr/0010-adopt-di-container-for-presentation.md)）。
navigation sessionと画面runtimeはDI singletonとし、typed factoryからnative hostへ明示注入する。
hostからサービスロケーターで依存を解決しない。

共有する入力・選択・busy/error/statusはimmutable snapshot/pure reducerに置く。
I/O、refresh競合、CTS・reader・request世代と終了taskはruntime ownerが管理する。
コンテナは一覧・詳細・ログ・シェルのownerを分離し、Dashboardのdeep actionと
画面・popoutに同じownerを渡す。Settingsのpackage情報は画面mount時に取得する。

## ローカライズとnative metadata

- 既定言語は英語。表示文字列は既存の`Strings/en-US/Resources.resw`から取得する。
  Reactorのlabel、title、tooltip、placeholderとAutomationNameも同じproperty付きキーを維持する。
  残存Window/theme XAMLでは必要に応じてx:Uidを使う。
- Window.TitleはDependencyPropertyではないためコードから明示設定し、
  native TitleBarのtitleとも同期する。
- C#で生成する独自WinUI controlも、nativeの型・style階層のXAML metadataを必要とする。
  列splitterは実際に利用するtheme内のnative templateを通して生成し、
  画面XAMLの有無に依存させない。
- MSIXのDisplayName/Descriptionは既存のms-resource参照を保持する。
  言語追加は同じキーのculture別reswで行う。

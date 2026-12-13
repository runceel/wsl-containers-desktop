# 0028. 簡易シェルとターミナルを独立した接続として提供する

## Status

Accepted

Supersedes ADR-0027. 専用Windowと標準WinUI WebView2の制約を継承する。

## Context

- 利用者はメイン画面で短いコマンドを入力して結果を読む操作と、
  対話的な端末操作の両方を必要としている。
- 標準WinUI WebView2を専用Windowへ固定する入力・状態保持の境界は維持する必要がある。
  行入力とraw端末入力を同じexecへ並行に送ると、入力と出力の所有が曖昧になる。
- 別対象の選択だけで実行中execを終了する挙動は、対象を誤認した際の影響が大きい。
- 利用者は両モード間で作業ディレクトリ、環境変数、実行中コマンドを共有しない
  独立した接続方式を選択した。

## Decision

- メインの簡易シェルと専用Windowのターミナルは、別々のruntime、接続、出力と終了所有を持つ。
  Composition RootがそれぞれをApplicationの同じ抽象へ配線し、具象backendを画面へ渡さない。
- 簡易シェルは既存の非TTY stdin接続と行入力、結果表示、IME-safe Enterとメモリ履歴を使う。
  ターミナルはコンテナーTTY、ConPTYと単一の標準WinUI WebView2/xterm.jsを使う。
  二つのrendererで同じexecを読み合ったり、一方の障害で他方へ自動fallbackしたりしない。
- 対象名、短いIDと用途を各操作面に表示し、ターミナルのnative titleにも反映する。
  接続状態と操作エラーを区別し、拒否された切替要求で既存接続を切断済みと表示しない。
- 各モードの別対象への接続は、現在と変更先を示した明示的な切断・切替承認を必要とする。
  承認前は既存exec、入力と出力を保持する。同対象のlive接続は再利用する。
  対象の実行状態は承認前後に確認し、事前拒否で既存接続を終了しない。
  承認後の新規接続失敗は明示し、終了した旧execが復旧したとは見なさない。
- ターミナルの非表示・再表示では同じWindow、control、DOM、parser、画面とexecを保持する。
  跨Window reparent、独自native入力hostとsnapshot/replayを導入しない。
  最後の表示Window終了では、非表示端末を含む全UIを解放し、両モードのcancel/join後にnative Windowを閉じる。
- 明示的なDisconnectは当該モードだけを終了する。PTYのraw入力、resize、
  lossless ordered backpressureとlocal bridge/clipboardの安全境界は継承する。Logsは変更しない。

## Alternatives considered

- **専用ターミナルだけを提供する**: メイン画面内で短いコマンドを扱う要望を満たさない。
- **一つのPTYを簡易入力と端末で共有する**: raw入力、line editingと出力の所有が競合する。
- **操作ごとにプロセスを作る簡易runner**: 簡易シェル内でもcd等が維持されず、既存の継続sessionと異なる。
- **タブや複数対象の同時端末**: 今回必要な二つの用途と対象保護を越えるため導入しない。

## Consequences

- 簡易シェルを復帰しながら、端末の標準入力hostと状態保持の境界を維持できる。
- 両モードの接続先とshell内状態は独立しており、短い説明を両画面で提示する。
- 二つのexecのリソースと終了待機が必要になる。単一モードにつき接続対象は一つに限定する。
- 各モードの独立性、切替キャンセル、事前拒否、承認後失敗、対象title更新と全owner終了を回帰試験に含める。

## References

- [現在のコンテナー画面設計](../design/containers-view.md)
- [wslc 3.0.5 ContainerExecCommand](https://github.com/microsoft/WSL/blob/3.0.5/src/windows/wslc/commands/ContainerExecCommand.cpp)

---
description: 'MSTestによる単体テストの規約とTDDでの許可/禁止事項'
applyTo: '**/*Tests.cs'
---

# テストコード規約 (MSTest)

単体テストフレームワークは MSTest を採用している（[ADR-0003](../../docs/adr/0003-select-mstest-as-unit-test-framework.md)）。
変更する振る舞いは[`AGENTS.md`](../../AGENTS.md)のTDD契約に従う。

## 構造: Arrange-Act-Assert (AAA)

```csharp
[TestMethod]
public async Task StartAsync_ContainerIsStopped_TransitionsToRunning()
{
    // Arrange
    var container = ContainerBuilder.Stopped().Build();
    var sut = new ContainerLifecycleService(container);

    // Act
    await sut.StartAsync();

    // Assert
    Assert.AreEqual(ContainerState.Running, container.State);
}
```

- 1テスト1アサーション対象（1つの振る舞い）を原則とする。関連する複数のアサーションは許容するが、
  無関係な検証を1つのテストメソッドに詰め込まない。
- テストメソッド名は `対象メソッド_条件_期待結果` の形式にする。

## 検証

- 入力・期待値・エッジケースを具体化し、対象の振る舞いを観測する。
  意図したRed失敗と、最小実装後のGreenを既存runnerで確認する。
- 未実装部分のコンパイル用スタブは決定済み最小シグネチャと固定値に限る。
  `NotImplementedException`や環境エラーをRedの証拠にしない。
- 最小実装中にテストを変更してGreenにせず、Refactorでも期待値を変えない。
  通常は同じ実装contextで行い、担当agent/modelを固定しない。
- 関連selectorは同じrunnerでまとめ、実行command・結果・未実行範囲を記録する。

## モック・スタブ

- Application層のユースケーステストでは、Application層で定義された外部依存の抽象（インターフェース）をテストダブルに
  差し替える。Infrastructureの実クライアントに依存するテストは書かない。
- モックライブラリを追加する場合は、選定をADRとして記録する
  （テストダブルの方針自体がプロジェクトの重要な決定であるため）。

## 命名規則

- テストプロジェクト: `<対象プロジェクト名>.Tests`
- テストクラス: `<対象クラス名>Tests`
- テストファイル: `applyTo` の対象となるよう `*Tests.cs` で終える。

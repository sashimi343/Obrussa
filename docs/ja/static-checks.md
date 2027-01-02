# 静的チェック

`obrussa check` は `tests` と `src` 配下の C# ソースファイルを読み、テストの問題を報告する。ビルドは不要。
コマンドラインについては [コマンド](commands.md#obrussa-check) を参照。

チェックは構文木だけを見る簡易的な判定（ヒューリスティック）で、型やメソッドの実体までは解決せず、型・メソッド・属性の名前で判定する。
そのため、誤検知も見逃しも起こりうる。指摘はソースを読んで確かめてから対応し、誤検知はコメントで[抑制](#指摘の抑制)する。
誤検知を見つけたら、Issue での報告にも協力してほしい。

## 対象

- `tests` と `src` 配下のすべての `*.cs` ファイル。ただし `bin` と `obj` ディレクトリの中は除く
- **テストメソッド**は、名前が `Fact` か `Theory` で終わる属性を持つメソッド。`[Fact]`、`[Theory]`、`[StaFact]`、`[SkippableTheory]` など

## チェック一覧

| チェック | 報告先 | 検出するもの |
|---|---|---|
| [`NoAssertion`](#noassertion) | `tests` | アサーションに到達しないテストメソッド |
| [`FixedDelay`](#fixeddelay) | `tests` | テストコード中の `Thread.Sleep` と `Task.Delay` |
| [`ConditionalLogic`](#conditionallogic) | `tests` | テストメソッド内の `if` や `for` などの制御文 |
| [`Skipped`](#skipped) | `tests` | スキップされたテストメソッド |
| [`TautologicalAssertion`](#tautologicalassertion) | `tests` | モックに設定した戻り値を確かめるだけのアサーション |
| [`DiagnosticUntested`](#diagnosticuntested) | `src` | テストのないアナライザの診断 ID |
| [`NoDiagnosticCaseUntested`](#nodiagnosticcaseuntested) | `src` | 診断が出ないコードのテストがないアナライザ |
| [`CodeFixUntested`](#codefixuntested) | `src` | どのテストからも参照されないコード修正プロバイダ |
| [`PublicTypeUntested`](#publictypeuntested) | `src` | どのテストからも参照されない public 型 |
| [`ExclusionWithoutReason`](#exclusionwithoutreason) | `src` | 理由のない、カバレッジやミューテーションテストからの除外 |

「報告先」は、指摘が示すファイルのある場所。抑制コメントもこの場所のファイルに書く。

### NoAssertion

アサーションに到達しないテストメソッドは、テスト対象のコードがどう動いても合格する。

次の呼び出しをアサーションとみなす。

- 名前が `Assert` で終わるレシーバーに対する呼び出し。`Assert.Equal(...)` や `Assert.Throws(...)` など
- 名前が `Assert`、`Verify`（Moq、スナップショットテスト、Roslyn アナライザのテスト）、`Should`（FluentAssertions、Shouldly）、`Received`（NSubstitute）で始まるメソッドの呼び出し
- `RunAsync`（Roslyn アナライザのテスト）
- 上のいずれかに直接または別のメソッド経由で到達する、同じファイル内のメソッドの呼び出し（名前で照合する）

```csharp
[Fact]
public void Parses_a_number()
{
    Parser.Parse("42");   // NoAssertion: 結果を確かめていない
}
```

例外が出ないことだけを確かめるテストも、アサーションがないとみなされる。その旨をコメントに書いて抑制する。

### FixedDelay

`Thread.Sleep` や `Task.Delay` を使うと、テストは遅くなる。負荷の高いマシンで待ち時間が足りないと、結果が不安定にもなる。
待機するなら条件そのものを待つか、時計を偽物（`TimeProvider` など）に差し替える。

`tests` 配下のファイルにある呼び出しはすべて報告する。ヘルパーメソッドなど、テストメソッド以外のコードにある呼び出しも対象になる。

```csharp
await service.StartAsync();
await Task.Delay(500);   // FixedDelay
Assert.True(service.IsReady);
```

### ConditionalLogic

分岐やループのあるテストは毎回同じことを確かめるとは限らず、テスト自体にもテストが必要になる。
別々のテストに分けるか、`[Theory]` でデータを渡す形にする。

テストメソッドの本体にある `if`、`for`、`foreach`、`while`、`do`、`switch` 文を報告する。
ラムダ式やローカル関数の中の文（偽のハンドラーなど）は報告しない。switch 式と条件演算子（`?:`）も報告しない。

```csharp
[Fact]
public void Formats_every_value()
{
    foreach (var value in Values)   // ConditionalLogic
    {
        Assert.NotEmpty(Formatter.Format(value));
    }
}
```

### Skipped

スキップされたテストは何も確かめず、そのまま忘れられやすい。属性に `Skip = ...` 引数を持つテストメソッドを報告する。

```csharp
[Fact(Skip = "flaky")]   // Skipped
public void Sends_a_message() { ... }
```

### TautologicalAssertion

モックから来た値だけに対するアサーションは、テスト対象のコードではなく、モックの設定を確かめているにすぎない。
Moq（`new Mock<T>()`、`Mock.Of<T>()`）、NSubstitute（`Substitute.For<T>()`）、FakeItEasy（`A.Fake<T>()`）のモックを認識する。

```csharp
[Fact]
public void Returns_the_user()
{
    var repo = new Mock<IUserRepository>();
    repo.Setup(r => r.Find(1)).Returns(new User("alice"));

    Assert.Equal("alice", repo.Object.Find(1).Name);   // TautologicalAssertion: テスト対象のコードが動いていない
}
```

次の条件をすべて満たすアサーションを報告する。

- アサーションの値がモック（と定数）だけから来ている。ローカル変数や、テストクラスのフィールド・プロパティを経由して代入された値も含む
- それらのモックがほかのコードに渡っていない。テストメソッド、コンストラクター、フィールド初期化子、クラス内のヘルパーメソッドのどこかで次のいずれかをすると、ほかのコードに渡ったとみなす
  - 引数として渡す（モックの API とアサーションへの引数は除く）
  - メンバーに代入する
  - オブジェクト初期化子に入れる
- アサーションの値を求める式が、ほかのコードの実行、モック以外のオブジェクトの生成、テストのパラメーターの参照のどれも含まない

次のものは報告しない。

- `Verify`（Moq）や `Received` / `DidNotReceive`（NSubstitute）などの呼び出しの検証
- `CallBase` を設定した Moq のモック。設定していないメンバーを呼ぶと本物のコードが動くため

### DiagnosticUntested

Roslyn アナライザが報告する診断 ID ごとに、その ID が出ることを確かめるテストが必要になる。

- **アナライザ**は、基底型の名前が `DiagnosticAnalyzer` で終わる `src` 内のクラス
- アナライザの**診断 ID** は、クラス内の識別子のうち `diagnosticIdPattern`（既定は `^[A-Z]+\d{3,}$`）に一致するもの。`ABC001` という名前の定数や、`DiagnosticIds.ABC001` のような参照が該当する。文字列リテラル（`"ABC001"`）としてだけ書かれた ID は認識しない
- **アナライザのテスト**は、名前が `Verifier` で終わり、型引数にそのアナライザを取るジェネリック型を使うファイルにあるテストメソッド。`CSharpAnalyzerVerifier<MyAnalyzer, DefaultVerifier>` など

アナライザのテストのどれにも識別子として出てこない ID があれば、アナライザのクラスの位置に報告する。

ID 以外の識別子を ID とみなさないように、[`obrussa.json`](configuration.md) の `diagnosticIdPattern` を自分の ID の形式（`^ABC\d+$` など）に合わせる。

### NoDiagnosticCaseUntested

アナライザが誤検知しないことを確かめるために、問題のないコードで診断が出ないことのテストも必要になる。
アナライザのテストがすべて `diagnosticIdPattern` に一致する識別子を含んでいる場合、つまり診断が出ないことを確かめるテストがない場合に、そのアナライザを報告する。テストが 1 つもない場合も報告する。アナライザのテストの範囲は [`DiagnosticUntested`](#diagnosticuntested) と同じ。

### CodeFixUntested

基底型の名前が `CodeFixProvider` で終わる `src` 内のクラスのうち、テストのどこにも名前が出てこないものを報告する。

### PublicTypeUntested

どのテストからも参照されない public 型は、間接的にしかテストされていないか、まったくテストされていない可能性が高い。

`src` 内のトップレベルの public 型（クラス、レコード、構造体、インターフェイス、列挙型）のうち、テストのどこにも名前が出てこないものを報告する。ただし次の例外がある。

- static クラス（拡張メソッドなど）とインターフェイスは、メソッドかプロパティの名前がテストに出てくれば、テスト済みとみなす
- 属性クラス `FooAttribute` は、`Foo` がテストに出てくれば、テスト済みとみなす
- `src` 内に派生型がある抽象型は対象外。派生型を通してテストされるため
- 入れ子の型、アナライザ、コード修正プロバイダは対象外

あるプロジェクトをほかのプロジェクトのテストを通してだけテストしている場合（ユースケースのテストを通してテストするデータアクセス層など）は、[`obrussa.json`](configuration.md) の `projects.*.disabledChecks` でそのプロジェクトだけチェックを無効にする。

### ExclusionWithoutReason

計測から除外したコードは何にも検査されないので、除外する理由を書く必要がある。`src` 内の次のものを報告する。

- `:` の後に理由のない `// Stryker disable` コメント（`/* */` で書いたものも含む）
- `Justification` がないか、空の `[ExcludeFromCodeCoverage]` 属性

```csharp
// Stryker disable once all                      // ExclusionWithoutReason
// Stryker disable once all : ログの文言は動作に影響しない

[ExcludeFromCodeCoverage]                        // ExclusionWithoutReason
[ExcludeFromCodeCoverage(Justification = "OS の API を呼ぶだけ")]
```

.NET Standard 2.0（Roslyn アナライザなど）と .NET Framework には `Justification` がない。その場合は[抑制コメント](#指摘の抑制)で `// obrussa disable once ExclusionWithoutReason : <reason>` のように理由を書く。
同じ `#if` のほかの分岐か、同じ宣言の属性に並ぶ別の `#if` の中に `Justification` があれば、`Justification` のない属性は報告しない。

次のものは報告しない。

- 設定ファイル（`stryker-config.json`、プロジェクトファイル、ReportGenerator のフィルター）での除外
- `#if NET` の中など、シンボルを何も定義しないと `#if` で無効になるコードの中の除外。その中の属性は `coverage exclusions` の数にも入らない
- 空の文字列リテラルと `null` 以外で書いた空の理由（`Justification = string.Empty` など）と、属性の角括弧の中に挟んだ `#if` の中の空の理由
- `tests` ディレクトリが `src` の中にある場合の、`tests` の中のファイル。`tests` と `src` が同じディレクトリだと、このチェックは何も報告せず、`coverage exclusions` も数えない

## 指摘の抑制

誤検知は Stryker.NET と同じ形式のコメントで抑制できる。コメントには抑制する理由を必ず書く。

```csharp
// obrussa disable once NoAssertion : 例外が出ないことだけを確かめるテスト
[Fact]
public void Parses_an_empty_file() => Parser.Parse("");

// obrussa disable ConditionalLogic, FixedDelay : 外部プロセスの起動を待つ
// ...
// obrussa restore all
```

- `// obrussa disable <checks> : <reason>` は、その行から `// obrussa restore <checks>` の行までの指摘を抑制する。restore がなければファイルの末尾まで抑制する。ファイルの先頭に書けば、ファイル全体の指摘を抑制する
- `// obrussa disable once <checks> : <reason>` は、直後のコードの行の指摘だけを抑制する。コードの行末に書けば、その行の指摘を抑制する
- `<checks>` にはチェック名をカンマ区切りで書く。`all` と書けばすべてのチェックが対象になる
- 指摘の行は出力に表示される行番号で確かめる。テストメソッドへの指摘はメソッドの最初の属性の行に、型への指摘は最初の属性か修飾子の行に表示される
- 報告先が `src` のチェック（[一覧](#チェック一覧)を参照）は `src` 配下のファイルに対して報告されるので、抑制コメントも `src` 側に書く
- `// obrussa` で始まるコメントの形式が正しくない場合、未知のチェック名がある場合、理由がない場合は、エラー（終了コード 2）になる
- 抑制した指摘の数は出力の最終行に `suppressed: N` として表示される

## チェックの無効化

プロジェクトで採用しないチェックは、コメントではなく [`obrussa.json`](configuration.md) の `disabledChecks` で無効にする。
一部のプロジェクトだけで無効にするなら `projects.*.disabledChecks` を使う。
無効にしたチェックは出力の最終行に `disabled: FixedDelay; MyLib.Data: PublicTypeUntested` のように表示される。

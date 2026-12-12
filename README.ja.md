# Obrussa

[![NuGet](https://img.shields.io/nuget/v/Sashimi343.Obrussa.svg)](https://www.nuget.org/packages/Sashimi343.Obrussa)
[![CI](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

[English](README.md)

.NET + xUnit のテストの品質を測り、基準に届かなければ CI を失敗させるためのツール群。
次の 3 つを提供する。

- テストを静的にチェックし、分岐カバレッジとミューテーションスコア（Stryker.NET）をプロジェクトごとに閾値と比べる dotnet tool
- それらを CI で実行する GitHub Actions
- テスト品質の改善を AI エージェントに案内するスキル

*Obrussa* はラテン語で「金を火で精錬して純度を確かめること」、転じて「品質の試験」を意味する。

## 検査する内容

| コマンド | 検査する内容 | 入力 |
|---|---|---|
| `obrussa check` | アサーションのないテスト、`Skip` されたテスト、`Thread.Sleep` / `Task.Delay` を使うテスト、テストメソッド内の `if` や `for` などの制御文、モック（Moq、NSubstitute、FakeItEasy）をテスト対象に渡さずにモックの設定値だけを確かめるアサーション、どのテストからも参照されない public 型、テストのないアナライザの診断 ID とコード修正を検出する | ソースファイル（ビルド不要） |
| `obrussa coverage` | `src` 配下の各プロジェクトの分岐カバレッジを閾値と比べる。計測結果に含まれないプロジェクトは不合格にする | ReportGenerator の `Summary.json` |
| `obrussa mutation` | プロジェクトごとのミューテーションスコアを閾値と比べる。次のミュータントはスコアの計算から除く（除く前のスコアも表示する）<br>・`ConfigureAwait(false)` を `true` にしたもの（テストでは同期コンテキストがなく、動作が変わらない）<br>・static 初期化子の中のもの（Stryker が変異を有効にできない） | Stryker.NET の JSON レポート |
| `obrussa matrix` | プロジェクトとその設定を JSON で出力する（CI の matrix を作るときなどに使う） | `obrussa.json` |

終了コードは、0 が合格、1 が不合格、2 が使い方か入力の誤り。

静的チェックは型やメソッドの名前をもとに判定する簡易的な検査なので、誤検知が起こりうる。指摘はソースを読んで確かめてから対応する。

### 指摘の抑制

誤検知は Stryker.NET と同じ形式のコメントで抑制できる。コメントには抑制する理由を必ず書く。

```csharp
// obrussa disable once NoAssertion : 例外が出ないことだけを確かめるテスト
[Fact]
public void Parses_an_empty_file() => Parser.Parse("");

// obrussa disable ConditionalLogic, FixedDelay : 外部プロセスの起動を待つ
// ...
// obrussa restore all
```

- `// obrussa disable <チェック> : <理由>` は、その行から `// obrussa restore <チェック>` の行までの指摘を抑制する。restore がなければ、ファイルの末尾まで抑制する。ファイルの先頭に書けば、ファイル全体の指摘を抑制できる。
- `// obrussa disable once <チェック> : <理由>` は、直後にあるコードの行の指摘だけを抑制する。コードの行末に書いた場合は、その行の指摘を抑制する。
- 指摘の行は出力に表示される行番号で確かめる。テストメソッドの指摘はメソッドの最初の属性の行に表示される。
- `<チェック>` には出力に表示されるチェック名（`NoAssertion`、`FixedDelay`、`ConditionalLogic`、`Skipped`、`TautologicalAssertion`、`DiagnosticUntested`、`NoDiagnosticCaseUntested`、`CodeFixUntested`、`PublicTypeUntested`）をカンマ区切りで書くか、すべてのチェックを表す `all` を書く。
- `// obrussa` で始まるコメントの形式が誤っている場合、未知のチェック名がある場合、理由がない場合は、終了コード 2 で失敗する。
- 抑制した指摘の件数は出力の最後の行に `suppressed: N` として表示する。

`DiagnosticUntested`、`NoDiagnosticCaseUntested`、`CodeFixUntested`、`PublicTypeUntested` は `src` 側のファイルで報告されるため、抑制コメントも `src` 側に書く。誤検知を見つけたら、Issue でも報告してほしい。

プロジェクトとして採用しないチェックは、コメントではなく `obrussa.json` の `disabledChecks` で丸ごと無効にできる（[設定](#設定)を参照）。一部のプロジェクトだけで無効にしたいときは、代わりに `projects.*.disabledChecks` を使う。たとえば、型をユースケースのテストを通してテストしているデータアクセス層のプロジェクトで `PublicTypeUntested` を無効にする場合だ。無効にしたチェックは出力の最後の行に `disabled: FixedDelay; MyLib.Data: PublicTypeUntested` のように表示する。

### JSON 出力

`obrussa check --format json` を使うと、結果をテキストではなく 1 行の JSON で出力する。指摘を絞り込んだり、AI エージェントに渡したりするときに使う。終了コードはテキスト出力と同じで、エラー（終了コード 2）はテキストで標準エラー出力に書く。

```json
{"testMethods":3,"suppressed":1,"disabled":["FixedDelay"],"disabledByProject":{"MyLib.Data":["PublicTypeUntested"]},"findings":[{"kind":"NoAssertion","file":"tests/Lib.Tests/SampleTests.cs","line":3,"message":"SampleTests.A"}]}
```

- `testMethods`: テストメソッドの数
- `suppressed`: 抑制した指摘の件数
- `disabled`: `disabledChecks` で無効にしたチェック
- `disabledByProject`: `projects.*.disabledChecks` で無効にしたチェック（プロジェクトごと）
- `findings`: 指摘の一覧。並び順はテキスト出力と同じ。`kind` はチェック名、`file` はルートからの相対パス、`line` は行番号、`message` はテキスト出力と同じ文字列

## インストール

.NET 10 SDK 以上が必要。ツールは .NET 11 など新しいランタイムしかない環境でも動く。

```bash
dotnet tool install Sashimi343.Obrussa   # ローカルツールとして入れる（dotnet obrussa ... で実行）
dotnet tool exec Sashimi343.Obrussa -- check   # インストールせずに1回だけ実行する
```

カバレッジとミューテーションテストには、`dotnet-coverage`、`dotnet-reportgenerator-globaltool`、`dotnet-stryker` も必要。

## 設定

リポジトリのルートに `obrussa.json` を置く。どのプロパティも省略できる。未知のプロパティ（綴りの誤りなど）はエラーになる。

```jsonc
{
  "src": "src",
  "tests": "tests",
  "diagnosticIdPattern": "^ABC\\d+$",
  "defaults": { "branchCoverage": 80, "mutationScore": 70 },
  "ignoreProjects": ["MyLib.Package"],
  "disabledChecks": ["ConditionalLogic"],
  "projects": {
    "MyLib.CodeFixes": { "testDir": "MyLib.Analyzers.Tests", "branchCoverage": 70, "mutationScore": 60 },
    "MyLib.Web": { "testProjects": ["MyLib.Web.Tests.csproj", "../MyLib.Integration.Tests/MyLib.Integration.Tests.csproj"] },
    "MyLib.Data": { "disabledChecks": ["PublicTypeUntested"] }
  }
}
```

| プロパティ | 既定値 | 意味 |
|---|---|---|
| `src` / `tests` | `src` / `tests` | 製品コードとテストのディレクトリ（ルートからの相対パス） |
| `diagnosticIdPattern` | `^[A-Z]+\d{3,}$` | `src` にある Roslyn アナライザの診断 ID の形式（正規表現） |
| `defaults` | 80 / 70 | 全プロジェクトに適用する閾値（%） |
| `ignoreProjects` | なし | 計測しない `src` 配下のプロジェクト（csproj 名）。コードのないパッケージ用プロジェクトなど |
| `disabledChecks` | なし | 実行しない静的チェックの名前（`all` は書けない。未知の名前はエラー） |
| `projects` | なし | 既定と異なる設定（csproj 名ごと） |
| `projects.*.testDir` | `<name>.Tests` | Stryker を実行するテストプロジェクトのディレクトリ（`tests` からの相対パス） |
| `projects.*.testProjects` | なし | Stryker に渡すテストプロジェクト（`testDir` からの相対パス） |
| `projects.*.disabledChecks` | なし | そのプロジェクトのファイルで実行しない静的チェック。`disabledChecks` に追加される（下記を参照） |

`src` 側のファイルは、最も近いディレクトリにある csproj のプロジェクトに属する。`tests` 側のファイルは、そのファイルを含む `testDir` を持つプロジェクトに属する。複数のプロジェクトが同じ `testDir` を共有している場合は、そのすべてで無効になっているチェックだけを無効にする。どのプロジェクトにも属さないファイルには `disabledChecks` だけが効く。

計測の対象は `src` 配下のすべての csproj から `ignoreProjects` に書いたものを除いたもの。そのため、プロジェクトを追加したときに設定を忘れても、検査から漏れない。

ミューテーションのレポートがどのプロジェクトのものかは、レポートにある `projectRoot`（テスト対象のプロジェクトのディレクトリ）の名前で判断する。ディレクトリ名と csproj 名が違う場合は、そのプロジェクトの設定ではなく既定の閾値が使われる。

## GitHub Actions

composite action はツールをビルドせず、action のコミットにある `Directory.Build.props` のバージョンの `Sashimi343.Obrussa` を NuGet からインストールして実行する。そのため、リリースしたコミットで action を固定すれば、action とツールのバージョンは一致する。

action を使うには、次の準備が必要。

- .NET 10 SDK 以上
- 上記の `dotnet-coverage` などを、リポジトリのツールマニフェストに入れておく（action はマニフェストにあるバージョンを使う）。action より前のステップで `dotnet tool restore` を実行する

action の参照はタグそのものではなく、リリースタグ（`v*`）のコミットの SHA で固定することを推奨する。リリースとリリースの間のコミットで固定すると、前回リリースのツールがインストールされるため、action とツールが合わないことがある。

v1.0.0 以降は、メジャータグ（`@v1` など）でも指定できる。メジャータグは、そのメジャーバージョンの最新の安定版リリース（プレリリースは除く）を指すように移動する。そのため、参照を更新しなくても新しい minor や patch のバージョンが使われる。タグは後から別のコミットを指すことがあるため、SHA で固定した方が安全である。

```yaml
- run: dotnet tool restore
- run: dotnet build MySolution.slnx -c Debug

- uses: sashimi343/Obrussa/actions/coverage@<sha>
  with:
    test-command: dotnet test -c Debug --no-build
    assembly-filters: +MyLib*;-*.Tests

- uses: sashimi343/Obrussa/actions/static-check@<sha>
  if: ${{ !cancelled() }}
```

```yaml
mutation:
  strategy:
    matrix:
      project: [MyLib, MyLib.Web]
  steps:
    # checkout, setup-dotnet, dotnet tool restore
    - uses: sashimi343/Obrussa/actions/mutation@<sha>
      id: mutation
      with:
        project: ${{ matrix.project }}
    - if: ${{ !cancelled() }}
      uses: actions/upload-artifact@v7
      with:
        name: mutation-${{ matrix.project }}
        path: ${{ steps.mutation.outputs.report-dir }}
        if-no-files-found: ignore
```

| Action | 入力 | 書き出すファイル |
|---|---|---|
| `actions/coverage` | `test-command`、`assembly-filters`（どちらも必須）、`class-filters`、`root`、`config`、`output-dir`、`version`、`package-source` | `output-dir`（既定 `TestResults`）に `test.log`、`coverage.cobertura.xml`、`coverage/`、`coverage-check.txt` |
| `actions/static-check` | `root`、`config`、`output-dir`、`version`、`package-source` | `output-dir` に `static-check.txt` |
| `actions/mutation` | `project`（必須）、`stryker-config`（既定 `stryker-config.json`）、`root`、`config`、`version`、`package-source` | action の出力 `report-dir` が示すディレクトリに、Stryker のレポートと `summary.txt` |

`version` はインストールするツールのバージョンを上書きし、`package-source` はツールのインストールに使う NuGet ソース（nupkg を置いたディレクトリなど）を追加する。自分でパッケージにしたツールを試すときに使う。

どの action も結果を Job Summary にも書き出す。

`project` の matrix は `obrussa matrix` を使えば `obrussa.json` から作れる。

## バージョン番号の方針

Obrussa は [セマンティック バージョニング](https://semver.org/lang/ja/) に従う。チェックの追加などがあると、リポジトリを何も変えていなくても、ツールを新しいバージョンにするだけで CI が落ちることがある。そうした更新かどうかは、バージョン番号で判断できる。

| バージョン | 変更内容 |
|---|---|
| major | 互換性のない変更。対象はチェック名、`obrussa.json` のプロパティと既定値、終了コード、コマンドライン引数、JSON 出力、`obrussa matrix` の出力、action の入力と出力 |
| minor | チェックの追加、見逃しを減らすチェックの改善、互換性のある機能追加。更新すると CI が落ちることがある |
| patch | 誤検知の修正など、指摘が増えないバグ修正 |

action はそのコミットに書かれたバージョンのツールをインストールする（[GitHub Actions](#github-actions) を参照）。そのため、action を commit SHA で固定すれば、ツールのバージョンも固定される。新しいバージョンにするときは SHA を更新する。メジャータグ（`@v1` など）で指定すると新しい minor バージョンが自動で使われるため、CI が落ちることがある。action がツールの知らない引数を渡すことがあるため、`version` 入力で action と違うバージョンのツールを入れるのは避ける。

## AI エージェント用のスキル

[`plugins/obrussa/skills/obrussa`](plugins/obrussa/skills/obrussa) は、AI エージェントに次の作業を案内するスキル。

- Obrussa を使ったテスト品質の計測
- 生き残ったミュータントの分類（本物の穴か、等価か、など）
- 足りないテストの追加

Claude Code では、このリポジトリのマーケットプレイスから `obrussa` プラグインとしてインストールする。

```
/plugin marketplace add sashimi343/Obrussa
/plugin install obrussa@obrussa
```

ほかのエージェントでは、スキルのディレクトリをエージェントのスキル用ディレクトリにコピーするか、リンクして使う。

## ライセンス

[MIT](LICENSE)

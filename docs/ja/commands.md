# コマンド

```
obrussa <command> [options]
```

| コマンド | 処理内容 |
|---|---|
| [`obrussa check`](#obrussa-check) | xUnit のテストの静的チェック（ビルド不要） |
| [`obrussa coverage`](#obrussa-coverage) | 各プロジェクトの分岐カバレッジを閾値と比べる |
| [`obrussa mutation`](#obrussa-mutation) | 各プロジェクトのミューテーションスコア（Stryker.NET）を閾値と比べる |
| [`obrussa matrix`](#obrussa-matrix) | プロジェクトとその設定を JSON で出力する |

`obrussa --help` で使い方を表示する。

## 共通オプション

| オプション | 既定値 | 意味 |
|---|---|---|
| `--root <dir>` | カレントディレクトリ | リポジトリのルート |
| `--config <file>` | `<root>/obrussa.json`（存在する場合） | [設定ファイル](configuration.md) |

ほかのオプションと引数に相対パスを書くと、`--root` からの相対パスとして扱う。`--config` のパスだけはカレントディレクトリからの相対パスとして扱う。

オプションは 1 つの値を取り、特に断りがなければ 1 回しか指定できない。未知のオプションはエラーになる。

## 終了コード

| コード | 意味 |
|---|---|
| 0 | 合格 |
| 1 | 不合格。指摘がある、または閾値を下回るスコアがある |
| 2 | 使い方か入力の誤り。未知のオプション、ファイルがない、`obrussa.json` が正しくない、など。メッセージは標準エラーに出力する |

## obrussa check

```
obrussa check [--src <dir>] [--tests <dir>] [--diagnostic-id-pattern <regex>] [--format <text|json>]
```

`src` と `tests` 配下のソースファイルに[静的チェック](static-checks.md)を実行する。ビルドは不要。抑制されていない指摘が 1 つでもあれば不合格になる。

| オプション | 既定値 | 意味 |
|---|---|---|
| `--src <dir>` | `obrussa.json` の `src` | 製品コードのディレクトリ |
| `--tests <dir>` | `obrussa.json` の `tests` | テストのディレクトリ |
| `--diagnostic-id-pattern <regex>` | `obrussa.json` の `diagnosticIdPattern` | Roslyn アナライザの診断 ID の形式 |
| `--format <text\|json>` | `text` | 出力形式 |

### テキスト出力

指摘をチェックごとにまとめて出力する。各行には、ルートからの相対パス、行番号、検出した内容が並ぶ。
最終行にはテストメソッドの数、指摘の数、抑制した指摘の数を表示する。`src` 内の `[ExcludeFromCodeCoverage]` 属性の数（`coverage exclusions`）と[無効にしたチェック](static-checks.md#チェックの無効化)も、あれば表示する。

```
## NoAssertion (1)
  tests/MyLib.Tests/ParserTests.cs:12  ParserTests.Parses_a_number
## FixedDelay (1)
  tests/MyLib.Tests/ServiceTests.cs:30  Task.Delay
Test methods: 42, findings: 2, suppressed: 1, coverage exclusions: 3, disabled: FixedDelay; MyLib.Data: PublicTypeUntested
```

### JSON 出力

`--format json` を指定すると、結果を 1 行の JSON で出力する。指摘を絞り込むときや、AI エージェントに渡すときに使う。終了コードはテキスト出力と同じ。エラー（終了コード 2）はテキストで標準エラーに出力する。

```json
{"testMethods":3,"suppressed":1,"coverageExclusions":0,"disabled":["FixedDelay"],"disabledByProject":{"MyLib.Data":["PublicTypeUntested"]},"findings":[{"kind":"NoAssertion","file":"tests/Lib.Tests/SampleTests.cs","line":3,"message":"SampleTests.A"}]}
```

| プロパティ | 意味 |
|---|---|
| `testMethods` | テストメソッドの数 |
| `suppressed` | 抑制した指摘の数 |
| `coverageExclusions` | `src` 内の `[ExcludeFromCodeCoverage]` 属性の数。理由の有無は問わない |
| `disabled` | `disabledChecks` で無効にしたチェック |
| `disabledByProject` | `projects.*.disabledChecks` で無効にしたチェック（プロジェクトごと） |
| `findings` | 指摘の一覧。順序はテキスト出力と同じ |
| `findings[].kind` | チェック名 |
| `findings[].file` | ルートからの相対パス（区切り文字は `/`） |
| `findings[].line` | 行番号 |
| `findings[].message` | テキスト出力と同じ文字列 |

## obrussa coverage

```
obrussa coverage <Summary.json>
```

[計測するプロジェクト](configuration.md#計測するプロジェクト)それぞれの分岐カバレッジを、閾値（`obrussa.json` の `branchCoverage`）と比べる。
入力には、ReportGenerator が `-reporttypes:JsonSummary` で書き出す `Summary.json` を渡す。

- レポートにない計測対象のプロジェクトは不合格になる。新しく追加したプロジェクトが検査から漏れないようにするため
- 分岐のないアセンブリは 100% とみなす
- `[ExcludeFromCodeCoverage]` や ReportGenerator のフィルターで除外したコードはレポートに含まれないので、その量はここには表示されない。属性の数は `obrussa check` が表示する

コンパイラの最適化で分岐が消えないように、入力は Debug ビルドから作る。

```bash
dotnet build -c Debug
dotnet dotnet-coverage collect "dotnet test -c Debug --no-build" -f cobertura -o TestResults/coverage.cobertura.xml
dotnet reportgenerator -reports:TestResults/coverage.cobertura.xml -targetdir:TestResults/coverage -reporttypes:JsonSummary "-assemblyfilters:+MyLib*;-*.Tests" "-classfilters:-System.*;-Microsoft.*"
obrussa coverage TestResults/coverage/Summary.json
```

クラスフィルターは、ソースジェネレーターが生成したコード（`System.Text.RegularExpressions.Generated` など）を除くために指定する。

出力は次のようになる。

```
MyLib: 85.3% (threshold 80%: passed)
MyLib.Web: 72% (threshold 80%: FAILED)
MyLib.Cli: not measured (FAILED)
```

## obrussa mutation

```
obrussa mutation <mutation-report.json | directory>... [--threshold <0-100>]
```

Stryker.NET の JSON レポートごとに、ミューテーションスコアを閾値と比べる。レポートのファイルかディレクトリを 1 つ以上渡す。ディレクトリ（`StrykerOutput` など）を渡すと、その配下で最も新しい `mutation-report.json` を使う。

| オプション | 既定値 | 意味 |
|---|---|---|
| `--threshold <0-100>` | `obrussa.json` にあるそのプロジェクトの `mutationScore` | すべてのレポートに適用する閾値（%） |

スコアは (Killed + Timeout) / (Killed + Timeout + Survived + NoCoverage) で計算する。次のミュータントは計算から除く。

- `ConfigureAwait(false)` を `true` にしたもの。テストには同期コンテキストがないので、動作が変わらない
- static 初期化子など、static なコンテキストにあるもの。Stryker.NET はこれらの変異を有効にできない。生き残ったものは `(static)` を付けて一覧に出すので、手で変異を加えて確かめる

除外する前のスコア（Stryker.NET 自身が計算するスコア）も表示する。

Stryker.NET が無視した（Ignored の）ミュータントは、どちらのスコアにも含まれない。その数は、除外の方法ごとに `Ignored` の行に表示する。

| 表示 | 除外の方法 |
|---|---|
| `comment "<reason>"` | その理由を書いた `// Stryker disable` コメント（理由は 50 文字まで表示） |
| `comment without a reason` | 理由のない `// Stryker disable` コメント |
| `[ExcludeFromCodeCoverage]` | 属性 |
| `mutate`、`ignore-methods`、`ignore-mutations` | その名前の Stryker.NET のオプション（`linq.*` も含む） |
| `by Stryker itself` | 利用者による除外ではないもの。重複するミュータントや、`since` で実行したときに変更のないミュータントなど |

計測するミュータントが 1 つも残らない場合は、スコアの行の末尾に `(no mutants measured)` と表示する。

- 上の方法（`by Stryker itself` を除く）で除外したミュータントが 1 つでもあれば、品質を何も保証できないので、スコアは 0% になる。ただし、`since` によって変更なしとして除かれたミュータントがある場合は除く。意図したものなら、そのプロジェクトの `mutationScore` を `0` にする
- それ以外の場合（インターフェイスしかないプロジェクトや、`since` で変更のないプロジェクトなど）は、スコアは 100% になる

レポートがどのプロジェクトのものかは、レポートにある `projectRoot` の名前で判断する（[計測するプロジェクト](configuration.md#計測するプロジェクト)を参照）。

出力は次のようになる。スコアの後に、生き残ったミュータントが並ぶ。

```
== MyLib (tests/MyLib.Tests/StrykerOutput/2026-01-01.12-00-00/reports/mutation-report.json)
Killed 120, Survived 10, NoCoverage 5; excluded: ConfigureAwait equivalents 3, static 1
Ignored 8: mutate 6, comment "logging only" 2; by Stryker itself: 14
Score: 88.9% (before exclusions: 87.1%), threshold 70.0%: passed
  [Survived] Parser.cs:42 Equality mutation -> '<=' | if (index < length)
```

Stryker.NET はテストプロジェクトのディレクトリで実行する。`ConfigureAwait` を除くために Stryker.NET の `ignore-methods` を使ってはいけない。await している呼び出しの中にあるミュータントまで、すべて除かれてしまう。

```bash
cd tests/MyLib.Tests
dotnet dotnet-stryker --project MyLib.csproj --reporter json --reporter html
cd ../..
obrussa mutation tests/MyLib.Tests/StrykerOutput
```

## obrussa matrix

```
obrussa matrix [--project <name>]...
```

[計測するプロジェクト](configuration.md#計測するプロジェクト)とその設定を、1 行の JSON で出力する。CI の matrix を作るときなどに使う。`--project` を繰り返し指定すると、そのプロジェクトだけを出力する。未知のプロジェクトや `ignoreProjects` にあるプロジェクトを指定するとエラーになる。

```json
[{"name":"MyLib","testDir":"tests/MyLib.Tests","testProjects":[],"branchCoverage":80,"mutationScore":70}]
```

| プロパティ | 意味 |
|---|---|
| `name` | csproj 名 |
| `testDir` | テストディレクトリ。`tests` と `projects.*.testDir` をつないだ、ルートからの相対パス（区切り文字は `/`） |
| `testProjects` | `projects.*.testProjects`（`testDir` からの相対パス）。設定がなければ空 |
| `branchCoverage` | 分岐カバレッジの閾値（%） |
| `mutationScore` | ミューテーションスコアの閾値（%） |

プロジェクトは名前順に並ぶ。

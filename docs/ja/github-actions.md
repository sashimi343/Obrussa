# GitHub Actions

Obrussa は 3 つの composite action を提供する。

| Action | 処理内容 |
|---|---|
| [`actions/coverage`](#actionscoverage) | カバレッジを取りながらテストを実行し、`obrussa coverage` を実行する |
| [`actions/static-check`](#actionsstatic-check) | `obrussa check` を実行する |
| [`actions/mutation`](#actionsmutation) | 1 つのプロジェクトに Stryker.NET を実行し、`obrussa mutation` を実行する |

どの action も、コマンドが失敗するとステップを失敗させ、結果を Job Summary に書き出す。

## 事前の準備

- .NET 10 SDK 以上をセットアップする（`actions/setup-dotnet` など）
- action が使うツールを、リポジトリのツールマニフェストに入れておく。action より前のステップで `dotnet tool restore` を実行する。action はマニフェストにあるバージョンを使う
  - `actions/coverage`: `dotnet-coverage` と `dotnet-reportgenerator-globaltool`
  - `actions/mutation`: `dotnet-stryker`
- `actions/coverage` を使う場合は、コンパイラの最適化で分岐が消えないように、action より前にソリューションを Debug でビルドしておく

Obrussa のツールは action が自分でインストールする（[ツールのバージョン](#ツールのバージョン)を参照）。マニフェストに入れる必要はない。

## 参照の固定

action の参照はタグそのものではなく、リリースタグ（`v*`）のコミットの SHA で固定することを推奨する。
リリースとリリースの間のコミットで固定すると、前回リリースのツールがインストールされるため、action とツールが合わないことがある。

v1.0.0 以降はメジャータグ（`@v1` など）でも指定できる。メジャータグはそのメジャーバージョンの最新の安定版リリース（プレリリースは除く）を指すように移動する。そのため、参照を更新しなくても新しい minor や patch のバージョンが使われる。タグは後から別のコミットを指すことがあるため、SHA で固定した方が安全である。

## 使用例

```yaml
jobs:
  test:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
      - run: dotnet tool restore
      - run: dotnet build MySolution.slnx -c Debug

      - uses: sashimi343/Obrussa/actions/coverage@<sha>
        with:
          test-command: dotnet test -c Debug --no-build
          assembly-filters: +MyLib*;-*.Tests

      - uses: sashimi343/Obrussa/actions/static-check@<sha>
        if: ${{ !cancelled() }}

  mutation:
    runs-on: ubuntu-latest
    strategy:
      fail-fast: false
      matrix:
        project: [MyLib, MyLib.Web]
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
      - run: dotnet tool restore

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

`if: ${{ !cancelled() }}` を付けると、カバレッジの検査が失敗しても静的チェックが実行される。

## 共通の入力

どの action にも次の入力がある。

| 入力 | 既定値 | 意味 |
|---|---|---|
| `root` | `.` | リポジトリのルート。ツールに `--root` として渡す |
| `config` | `<root>/obrussa.json`（存在する場合） | 設定ファイル。ツールに `--config` として渡す |
| `version` | action のコミットのバージョン | インストールするツールのバージョン。[ツールのバージョン](#ツールのバージョン)を参照 |
| `package-source` | なし | ツールのインストールに使う NuGet ソースを追加する（nupkg を置いたディレクトリなど） |

## actions/coverage

dotnet-coverage の下でテストを実行し、ReportGenerator でレポートを作る。その後、[`obrussa coverage`](commands.md#obrussa-coverage) で `src` 配下の全プロジェクトの分岐カバレッジを検査する。

処理の流れは次のとおり。

1. ツールをインストールする
2. `dotnet dotnet-coverage collect` の下で `test-command` を実行し、カバレッジを Cobertura 形式で書き出す。テストの出力は `test.log` にも書き出す
3. `assembly-filters` と `class-filters` を指定して `dotnet reportgenerator` を実行し、テキスト、JSON、GitHub 用 Markdown、HTML のサマリーを `coverage/` に書き出す
4. `coverage/Summary.json` に対して `obrussa coverage` を実行し、その出力を `coverage-check.txt` に書き出す。この出力と ReportGenerator のサマリーを Job Summary に書き出す

| 入力 | 必須 | 既定値 | 意味 |
|---|---|---|---|
| `test-command` | はい | | テストを実行するコマンド。`dotnet test -c Debug --no-build` など |
| `assembly-filters` | はい | | ReportGenerator のアセンブリフィルター。`+MyLib*;-*.Tests` など。テストのアセンブリと、`src` 配下にないアセンブリはすべて除く |
| `class-filters` | いいえ | `-System.*;-Microsoft.*` | ReportGenerator のクラスフィルター。既定値は、ソースジェネレーターが生成したコードを除く |
| `output-dir` | いいえ | `TestResults` | ファイルを書き出すディレクトリ |

`output-dir` には次のファイルを書き出す。

| ファイル | 内容 |
|---|---|
| `test.log` | テストの出力 |
| `coverage.cobertura.xml` | Cobertura 形式のカバレッジ |
| `coverage/` | ReportGenerator のレポート（`Summary.txt`、`Summary.json`、`SummaryGithub.md`、HTML） |
| `coverage-check.txt` | `obrussa coverage` の出力 |

## actions/static-check

[`obrussa check`](commands.md#obrussa-check) を実行し、その出力を `output-dir` の `static-check.txt` と Job Summary に書き出す。ビルドは不要。

| 入力 | 必須 | 既定値 | 意味 |
|---|---|---|---|
| `output-dir` | いいえ | `TestResults` | `static-check.txt` を書き出すディレクトリ |

## actions/mutation

`src` 配下の 1 つのプロジェクトに Stryker.NET を実行し、[`obrussa mutation`](commands.md#obrussa-mutation) でミューテーションスコアを検査する。
テストディレクトリ、テストプロジェクト、閾値は [`obrussa.json`](configuration.md) から読む。

処理の流れは次のとおり。

1. ツールをインストールする
2. `obrussa matrix --project` で `project` の設定を読み、出力 `report-dir` にテストディレクトリの `StrykerOutput` を設定する。後のステップが失敗してもログをアップロードできるように、この時点で設定する
3. テストディレクトリで、テストプロジェクトと `testProjects` のプロジェクトをビルドする。チェックアウトした直後の状態で複数のテストプロジェクトを渡すと、Stryker.NET の解析がときどき失敗する。失敗したテストプロジェクトはエラーを出さずに除外され、そのテストはスコアに数えられない。これを防ぐために先にビルドする
4. `dotnet dotnet-stryker -f <stryker-config> --project <project>.csproj` を実行する。`testProjects` があれば、それぞれを `--test-project` で渡す
5. `report-dir` に対して `obrussa mutation` を実行し、その出力を `report-dir` の `summary.txt` と Job Summary に書き出す

| 入力 | 必須 | 既定値 | 意味 |
|---|---|---|---|
| `project` | はい | | `src` 配下のプロジェクト（csproj 名） |
| `stryker-config` | いいえ | `stryker-config.json` | Stryker.NET の設定ファイル（作業ディレクトリからの相対パス）。レポーターに `json` を含める |

| 出力 | 意味 |
|---|---|
| `report-dir` | Stryker.NET のレポートと `summary.txt` がある `StrykerOutput` ディレクトリ。アーティファクトとしてアップロードするときに使う |

Stryker.NET の設定では `thresholds.break` を 0 のままにする。Stryker.NET 自身のスコアには `obrussa mutation` が除くミュータントも含まれるので、合否の判定は action に任せる。

### obrussa.json から matrix を作る

プロジェクトを手で並べる代わりに、[`obrussa matrix`](commands.md#obrussa-matrix) で matrix を作れる。こうすると、新しく追加したプロジェクトも自動で対象になる。次の例は、ツールがツールマニフェストに入っていることを前提にしている。

```yaml
jobs:
  projects:
    runs-on: ubuntu-latest
    outputs:
      names: ${{ steps.matrix.outputs.names }}
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
      - run: dotnet tool restore
      - id: matrix
        run: echo "names=$(dotnet obrussa matrix | jq -c 'map(.name)')" >> "$GITHUB_OUTPUT"

  mutation:
    needs: projects
    strategy:
      fail-fast: false
      matrix:
        project: ${{ fromJSON(needs.projects.outputs.names) }}
    # ...
```

## ツールのバージョン

action はツールをビルドしない。action のコミットにある `Directory.Build.props` のバージョンの `Sashimi343.Obrussa` を NuGet からインストールする。そのため、リリースしたコミットで action を固定すれば、action とツールのバージョンは一致する。
同じジョブで複数の Obrussa の action を実行しても、ツールのインストールは 1 回だけ行う。

`version` を指定すると別のバージョンをインストールし、`package-source` を指定するとインストールに使う NuGet ソースを追加する。自分でパッケージにしたツールを試すときに使う。
リリース済みの別のバージョンを `version` で入れるのは避ける。そのバージョンのツールが知らない引数を、action が渡すことがあるため。

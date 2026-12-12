# 設定（obrussa.json）

どのコマンドもリポジトリのルート（`--root`）にある `obrussa.json` か、`--config` で指定したファイルを読む。
ファイルは省略でき、その中のプロパティもすべて省略できる。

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

## プロパティ

| プロパティ | 型 | 既定値 | 意味 |
|---|---|---|---|
| `src` | string | `src` | 製品コードのディレクトリ（ルートからの相対パス） |
| `tests` | string | `tests` | テストのディレクトリ（ルートからの相対パス） |
| `diagnosticIdPattern` | string | `^[A-Z]+\d{3,}$` | `src` にある Roslyn アナライザの診断 ID の形式（正規表現）。`DiagnosticUntested` と `NoDiagnosticCaseUntested` で使う。自分のプレフィックスに絞る（`^ABC\d+$` など）と誤検知が減る |
| `defaults` | object | | 全プロジェクトに適用する閾値 |
| `defaults.branchCoverage` | number | `80` | `obrussa coverage` の分岐カバレッジの下限（%） |
| `defaults.mutationScore` | number | `70` | `obrussa mutation` のミューテーションスコアの下限（%）。[コマンド](commands.md#obrussa-mutation) で説明する除外を適用した後の値と比べる |
| `ignoreProjects` | string[] | `[]` | 計測しない `src` 配下のプロジェクト（拡張子を除いた csproj 名）。コードのないパッケージ用プロジェクトなど |
| `disabledChecks` | string[] | `[]` | 実行しない[静的チェック](static-checks.md)。`all` は書けない |
| `projects` | object | `{}` | 既定と異なる設定（キーは csproj 名） |
| `projects.<name>.testDir` | string | `<name>.Tests` | そのプロジェクトをテストするテストプロジェクトのディレクトリ（`tests` からの相対パス）。mutation の action は、このディレクトリで Stryker.NET を実行する。`projects.*.disabledChecks` は、このディレクトリのファイルにも適用される |
| `projects.<name>.testProjects` | string[] | なし | `--test-project` で Stryker.NET に渡すテストプロジェクト（`testDir` からの相対パス）。省略すると、Stryker.NET は `testDir` にあるテストプロジェクトを使う |
| `projects.<name>.branchCoverage` | number | `defaults.branchCoverage` | そのプロジェクトの分岐カバレッジの下限（%） |
| `projects.<name>.mutationScore` | number | `defaults.mutationScore` | そのプロジェクトのミューテーションスコアの下限（%） |
| `projects.<name>.disabledChecks` | string[] | `[]` | そのプロジェクトのファイルで実行しない静的チェック。`disabledChecks` に追加される。[プロジェクトに属するファイル](#プロジェクトに属するファイル)を参照 |

スコアが閾値以上なら合格になる。

## 検証

ファイルに次の誤りがあると、どのコマンドも終了コード 2 で失敗する。

- JSON として正しくない。ただしコメントと末尾のカンマは書ける
- 未知のプロパティ（スペルミスなど）
- `null` の値
- `disabledChecks` と `projects.*.disabledChecks` にある未知のチェック名
- `--config` で指定したファイルが存在しない

`projects` と `ignoreProjects` に書く名前は、`src` 配下にある csproj の名前でなければならない。そうでなければ `obrussa coverage` と `obrussa matrix` は終了コード 2 で失敗する。`projects.*.disabledChecks` を設定したプロジェクトの名前が誤っている場合は、`obrussa check` も失敗する。

## 計測するプロジェクト

計測の対象は `src` 配下のすべての csproj（`bin` と `obj` の中は除く）から `ignoreProjects` に書いたものを除いたもの。
そのため、プロジェクトを追加したときに設定を忘れても、検査から漏れない。

- `obrussa coverage` は、カバレッジのレポートにあるアセンブリを名前でプロジェクトと対応付ける。そのため、アセンブリ名は csproj 名と同じでなければならない。レポートにないプロジェクトは不合格になる。
  `src` 配下にないアセンブリがレポートにあると、それも既定の閾値で検査されるので、ReportGenerator のアセンブリフィルターで除く。
- `obrussa mutation` は、Stryker.NET のレポートにある `projectRoot`（テスト対象のプロジェクトのディレクトリ）の名前でプロジェクトと対応付ける。ディレクトリ名と csproj 名が違う場合は、そのプロジェクトの閾値ではなく既定の閾値が使われる。
- `obrussa matrix` は、計測するプロジェクトとその設定を出力する。

## プロジェクトに属するファイル

`projects.*.disabledChecks` は、そのプロジェクトに属するファイルに効く。

- `src` 配下のファイルは最も近いディレクトリにある csproj のプロジェクトに属する
- `tests` 配下のファイルはそのファイルを含む `testDir` を持つプロジェクトに属する。複数のプロジェクトが同じ `testDir` を共有している場合は、そのすべてで無効になっているチェックだけを無効にする。共有しているテストディレクトリで、ほかのプロジェクトの指摘が隠れないようにするため
- どのプロジェクトにも属さないファイルには、`disabledChecks` だけが効く

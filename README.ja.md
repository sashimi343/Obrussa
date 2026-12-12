# Obrussa

[![NuGet](https://img.shields.io/nuget/v/Sashimi343.Obrussa.svg)](https://www.nuget.org/packages/Sashimi343.Obrussa)
[![CI](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

[English](README.md)

Obrussa は .NET + xUnit の単体テストの品質を保つための部品を、再利用できる形で提供する。

AI エージェントにコードを書かせると、合格はするがほとんど何も確かめていない単体テストが大量に作られることがよくある。アサーションのないテストや、モックに設定した戻り値を確かめるだけのテストなどである。
Obrussa はこの問題に 2 つの方法で対処する。AI エージェントにはよいテストを書けるように手順を案内する。CI にはテストの品質が基準に届かなければ失敗させる品質ゲートを用意する。

品質ゲートで検査するのは次の 3 つ。

- **静的チェック**: アサーションのないテスト、スキップされたテスト、固定時間の待機、モックの設定値だけを確かめるアサーション、どのテストからも参照されない public 型など
- プロジェクトごとの**分岐カバレッジ**
- プロジェクトごとの**ミューテーションスコア**（Stryker.NET）

これらの部品は dotnet tool、それを CI で実行する GitHub Actions、AI エージェント用のスキルとして提供する。

*Obrussa* はラテン語で「金を火で精錬して純度を確かめること」、転じて「品質の試験」を意味する。

## クイックスタート

.NET 10 SDK 以上が必要。リポジトリのツールマニフェストにツールを入れ、静的チェックを実行する。

```bash
dotnet new tool-manifest   # マニフェストがない場合
dotnet tool install Sashimi343.Obrussa
dotnet obrussa check
```

インストールせずに試すなら `dotnet tool exec Sashimi343.Obrussa -- check` を実行する。このツールは、.NET 11 など新しいランタイムだけが入った環境でも動く。

終了コードは、0 が合格、1 が不合格、2 が使い方か入力の誤り。

カバレッジとミューテーションスコアも検査するなら、`dotnet-coverage`、`dotnet-reportgenerator-globaltool`、`dotnet-stryker` を入れて次を実行する。

```bash
# 分岐カバレッジ（分岐が残るように Debug でビルドする）
dotnet build -c Debug
dotnet dotnet-coverage collect "dotnet test -c Debug --no-build" -f cobertura -o TestResults/coverage.cobertura.xml
dotnet reportgenerator -reports:TestResults/coverage.cobertura.xml -targetdir:TestResults/coverage -reporttypes:JsonSummary "-assemblyfilters:+MyLib*;-*.Tests"
dotnet obrussa coverage TestResults/coverage/Summary.json

# 1 つのプロジェクトのミューテーションスコア（テストプロジェクトのディレクトリで Stryker.NET を実行する）
cd tests/MyLib.Tests
dotnet dotnet-stryker --project MyLib.csproj --reporter json
cd ../..
dotnet obrussa mutation tests/MyLib.Tests/StrykerOutput
```

閾値の既定値は、分岐カバレッジが 80%、ミューテーションスコアが 70%。閾値やディレクトリは [`obrussa.json`](docs/ja/configuration.md) で変更できる。

## CI での利用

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

action はリリースタグのコミットの SHA で固定する。ミューテーションテストの設定や詳しい説明は [GitHub Actions](docs/ja/github-actions.md) を参照。

## ドキュメント

| ドキュメント | 内容 |
|---|---|
| [コマンド](docs/ja/commands.md) | 各コマンドのオプションと出力、終了コード |
| [静的チェック](docs/ja/static-checks.md) | 各チェックが検出する内容と、指摘の抑制方法 |
| [設定](docs/ja/configuration.md) | `obrussa.json` の全プロパティ |
| [GitHub Actions](docs/ja/github-actions.md) | 各 action の処理内容と入出力 |

## AI エージェント用のスキル

[`plugins/obrussa/skills/obrussa`](plugins/obrussa/skills/obrussa) は、AI エージェントに次の作業を案内するスキル。

- Obrussa を使ったテスト品質の計測
- 生き残ったミュータントの分類（本物の穴か、等価か、など）
- 足りないテストの追加

Claude Code ではこのリポジトリのマーケットプレイスから `obrussa` プラグインとしてインストールする。

```
/plugin marketplace add sashimi343/Obrussa
/plugin install obrussa@obrussa
```

ほかのエージェントではスキルのディレクトリをエージェントのスキル用ディレクトリにコピーするか、リンクして使う。

## バージョン番号の方針

Obrussa は [セマンティック バージョニング](https://semver.org/lang/ja/) に従う。チェックの追加などがあると、リポジトリを何も変えていなくても、ツールを新しいバージョンにするだけで CI が落ちることがある。そうした更新かどうかはバージョン番号で判断できる。

| バージョン | 変更内容 |
|---|---|
| major | 互換性のない変更。対象はチェック名、`obrussa.json` のプロパティと既定値、終了コード、コマンドライン引数、JSON 出力、`obrussa matrix` の出力、action の入力と出力 |
| minor | チェックの追加、見逃しを減らすチェックの改善、互換性のある機能追加。更新すると CI が落ちることがある |
| patch | 誤検知の修正など、指摘が増えないバグ修正 |

action はそのコミットに書かれたバージョンのツールをインストールする。そのため、action を commit SHA で固定すれば、ツールのバージョンも固定される。新しいバージョンにするときは SHA を更新する。メジャータグ（`@v1` など）で指定すると新しい minor バージョンが自動で使われるため、CI が落ちることがある。

## ライセンス

[MIT](LICENSE)

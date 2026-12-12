# Obrussa

[![NuGet](https://img.shields.io/nuget/v/Sashimi343.Obrussa.svg)](https://www.nuget.org/packages/Sashimi343.Obrussa)
[![CI](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

[日本語](README.ja.md)

Obrussa provides reusable parts that keep the quality of .NET + xUnit unit tests from slipping.

Coding with AI agents often produces unit tests in bulk that pass but verify little, such as tests without assertions, or assertions that only check what a mock was set up to return.
Obrussa counters this in two ways: it guides AI agents through writing better tests, and it adds a quality gate that fails CI when the tests fall short of your thresholds.

The quality gate checks three things:

- **Static checks**: tests without assertions, skipped tests, fixed delays, assertions that only check a mock's setup, public types that no test references, and more
- **Branch coverage** of each project
- **Mutation score** of each project, with Stryker.NET

These parts come as a dotnet tool, GitHub Actions that run it in CI, and a skill for AI agents.

*Obrussa* is Latin for the assay of gold by fire, and by extension a test of quality.

## Quick start

Requires the .NET 10 SDK or later. Install the tool in your repository's tool manifest and run the static checks:

```bash
dotnet new tool-manifest   # if the repository has none
dotnet tool install Sashimi343.Obrussa
dotnet obrussa check
```

To try it without installing, run `dotnet tool exec Sashimi343.Obrussa -- check`. The tool also runs where only a newer runtime, such as .NET 11, is installed.

The exit code is 0 when the checks pass, 1 when they fail and 2 for invalid usage or input.

To check the coverage and the mutation score as well, install `dotnet-coverage`, `dotnet-reportgenerator-globaltool` and `dotnet-stryker`, then:

```bash
# Branch coverage (build in Debug so that branches are kept)
dotnet build -c Debug
dotnet dotnet-coverage collect "dotnet test -c Debug --no-build" -f cobertura -o TestResults/coverage.cobertura.xml
dotnet reportgenerator -reports:TestResults/coverage.cobertura.xml -targetdir:TestResults/coverage -reporttypes:JsonSummary "-assemblyfilters:+MyLib*;-*.Tests"
dotnet obrussa coverage TestResults/coverage/Summary.json

# Mutation score of one project (run Stryker.NET in its test project)
cd tests/MyLib.Tests
dotnet dotnet-stryker --project MyLib.csproj --reporter json
cd ../..
dotnet obrussa mutation tests/MyLib.Tests/StrykerOutput
```

By default, the thresholds are 80% for the branch coverage and 70% for the mutation score. Change them, and the directories, in [`obrussa.json`](docs/en/configuration.md).

## In CI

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

Pin the actions to the commit SHA of a release tag. For mutation testing and the details, see [GitHub Actions](docs/en/github-actions.md).

## Documentation

| Document | Content |
|---|---|
| [Commands](docs/en/commands.md) | The commands, their options and output, and the exit codes |
| [Static checks](docs/en/static-checks.md) | What each check finds, and how to suppress findings |
| [Configuration](docs/en/configuration.md) | Every property of `obrussa.json` |
| [GitHub Actions](docs/en/github-actions.md) | What each action does, and its inputs and outputs |

## AI agent skill

[`plugins/obrussa/skills/obrussa`](plugins/obrussa/skills/obrussa) is a skill that guides an AI agent through:

- Measuring the test quality with Obrussa
- Triaging the surviving mutants (a real hole, an equivalent mutant, and so on)
- Adding the missing tests

In Claude Code, install it as the `obrussa` plugin from the marketplace in this repository:

```
/plugin marketplace add sashimi343/Obrussa
/plugin install obrussa@obrussa
```

For other agents, copy or link the skill directory into the agent's skill directory.

## Versioning

Obrussa follows [Semantic Versioning](https://semver.org/). A new version can fail your CI even if you change nothing in your repository, for example by adding a check. The version number tells you which updates can do that.

| Version | Changes |
|---|---|
| major | Incompatible changes to the check names, the properties and defaults of `obrussa.json`, the exit codes, the command-line arguments, the JSON output, the output of `obrussa matrix`, or the inputs and outputs of the actions |
| minor | New checks, checks that find more problems, and compatible new features. These can fail your CI |
| patch | Bug fixes that add no findings, such as a fix of a false positive |

The actions install the version of the tool in their commit, so pinning an action to a commit SHA also pins the tool. To take a new version, update the SHA. With the major tag (e.g. `@v1`), new minor versions are taken automatically, so they can fail your CI.

## License

[MIT](LICENSE)

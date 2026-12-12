# Obrussa

[![NuGet](https://img.shields.io/nuget/v/Sashimi343.Obrussa.svg)](https://www.nuget.org/packages/Sashimi343.Obrussa)
[![CI](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/sashimi343/Obrussa/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

[日本語](README.ja.md)

Tools that measure the quality of .NET + xUnit tests and fail CI when it falls short of your thresholds.
Obrussa provides three things:

- A dotnet tool that runs static checks of the tests and compares the branch coverage and the mutation score (Stryker.NET) of each project with its threshold
- GitHub Actions that run these checks in CI
- A skill that guides an AI agent through improving the test quality

*Obrussa* is Latin for the assay of gold by fire, and by extension a test of quality.

## What it checks

| Command | What it checks | Input |
|---|---|---|
| `obrussa check` | Detects tests without assertions, skipped tests (`Skip`), tests that use `Thread.Sleep` / `Task.Delay`, control statements such as `if` and `for` in test methods, assertions that only check what a mock (Moq, NSubstitute, FakeItEasy) was set up to return without passing the mock to the code under test, public types that no test references, and analyzer diagnostic IDs and code fixes without tests | Source files (no build needed) |
| `obrussa coverage` | Compares the branch coverage of each project under `src` with its threshold. A project missing from the coverage results fails | ReportGenerator `Summary.json` |
| `obrussa mutation` | Compares the mutation score of each project with its threshold. These mutants are left out of the score (the score before leaving them out is shown too):<br>・`ConfigureAwait(false)` changed to `true` (tests have no synchronization context, so the behavior does not change)<br>・Mutants in static initializers (Stryker cannot activate them) | Stryker.NET JSON reports |
| `obrussa matrix` | Prints the projects and their settings as JSON (e.g. to build a CI matrix) | `obrussa.json` |

Exit codes: 0 passed, 1 failed, 2 invalid usage or input.

The static checks are simple checks based on the names of types and methods, so false positives can occur. Read the source to confirm each finding before acting on it.

### Suppressing findings

False positives can be suppressed with comments in the same format as Stryker.NET. Always write the reason for the suppression in the comment.

```csharp
// obrussa disable once NoAssertion : checks only that no exception is thrown
[Fact]
public void Parses_an_empty_file() => Parser.Parse("");

// obrussa disable ConditionalLogic, FixedDelay : waits for the external process
// ...
// obrussa restore all
```

- `// obrussa disable <checks> : <reason>` suppresses the findings from that line to the line of `// obrussa restore <checks>`. Without a restore, it suppresses them to the end of the file. Written at the top of a file, it suppresses the findings of the whole file.
- `// obrussa disable once <checks> : <reason>` suppresses only the findings on the line of code right after it. Written at the end of a line of code, it suppresses the findings on that line.
- Check the line of a finding by the line number shown in the output. A finding on a test method is shown at the line of the method's first attribute.
- For `<checks>`, write the check names shown in the output (`NoAssertion`, `FixedDelay`, `ConditionalLogic`, `Skipped`, `TautologicalAssertion`, `DiagnosticUntested`, `NoDiagnosticCaseUntested`, `CodeFixUntested`, `PublicTypeUntested`) separated by commas, or `all` for every check.
- If a comment starting with `// obrussa` is malformed, names an unknown check or has no reason, the command fails with exit code 2.
- The number of suppressed findings is shown in the last line of the output as `suppressed: N`.

`DiagnosticUntested`, `NoDiagnosticCaseUntested`, `CodeFixUntested` and `PublicTypeUntested` are reported in files under `src`, so write their suppression comments in `src` as well. If you find a false positive, please also report it as an issue.

To turn off a check that your project does not adopt, disable it as a whole with `disabledChecks` in `obrussa.json` instead of comments (see [Configuration](#configuration)). To turn it off only for some projects, use `projects.*.disabledChecks` instead, e.g. `PublicTypeUntested` for a data access project whose types are tested through the use case tests. The disabled checks are shown in the last line of the output as `disabled: ...`, e.g. `disabled: FixedDelay; MyLib.Data: PublicTypeUntested`.

### JSON output

`obrussa check --format json` prints the result as one line of JSON instead of text, e.g. to filter the findings or to pass them to an AI agent. The exit codes are the same as for the text output, and errors (exit code 2) are written to the standard error as text.

```json
{"testMethods":3,"suppressed":1,"disabled":["FixedDelay"],"disabledByProject":{"MyLib.Data":["PublicTypeUntested"]},"findings":[{"kind":"NoAssertion","file":"tests/Lib.Tests/SampleTests.cs","line":3,"message":"SampleTests.A"}]}
```

- `testMethods`: the number of test methods
- `suppressed`: the number of suppressed findings
- `disabled`: the checks turned off by `disabledChecks`
- `disabledByProject`: the checks turned off by `projects.*.disabledChecks`, by project
- `findings`: the findings, in the same order as the text output. `kind` is the check name, `file` is the path relative to the root, `line` is the line number and `message` is the same text as in the text output

## Install

Requires the .NET 10 SDK or later. The tool also runs where only a newer runtime, such as .NET 11, is installed.

```bash
dotnet tool install Sashimi343.Obrussa   # as a local tool (run with dotnet obrussa ...)
dotnet tool exec Sashimi343.Obrussa -- check   # run once without installing
```

Coverage and mutation testing also need `dotnet-coverage`, `dotnet-reportgenerator-globaltool` and `dotnet-stryker`.

## Configuration

Put `obrussa.json` at the repository root. Every property is optional. Unknown properties (misspellings, for example) are errors.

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

| Property | Default | Meaning |
|---|---|---|
| `src` / `tests` | `src` / `tests` | Directories of the product code and the tests (relative to the root) |
| `diagnosticIdPattern` | `^[A-Z]+\d{3,}$` | Form of the diagnostic IDs of Roslyn analyzers in `src` (a regular expression) |
| `defaults` | 80 / 70 | Thresholds (%) applied to every project |
| `ignoreProjects` | none | Projects under `src` (csproj names) that are not measured, e.g. a packaging project without code |
| `disabledChecks` | none | Names of static checks that are not run (`all` is not allowed; unknown names are errors) |
| `projects` | none | Settings that differ from the defaults, by csproj name |
| `projects.*.testDir` | `<name>.Tests` | Directory of the test project to run Stryker in (relative to `tests`) |
| `projects.*.testProjects` | none | Test projects to pass to Stryker (relative to `testDir`) |
| `projects.*.disabledChecks` | none | Static checks that are not run on the files of the project, in addition to `disabledChecks` (see below) |

A file in `src` belongs to the csproj in its nearest directory. A file in `tests` belongs to the projects whose `testDir` contains it; when several projects share a `testDir`, a check is turned off there only if all of them disable it. A file that belongs to no project follows only `disabledChecks`.

The measured projects are every csproj under `src` except those listed in `ignoreProjects`. So a project you add is checked even if you forget to configure it.

A mutation report is matched to its project by the name of `projectRoot` in the report (the directory of the project under test). If the directory name differs from the csproj name, the default thresholds apply instead of that project's settings.

## GitHub Actions

The composite actions install the tool from NuGet (`Sashimi343.Obrussa`) with the version in `Directory.Build.props` of the action's commit, and do not build it. So the action and the tool versions match when the action is pinned to a released commit.

Before using the actions, prepare the following:

- The .NET 10 SDK or later
- `dotnet-coverage` and the other tools above in your repository's tool manifest (the actions use the versions in the manifest). Run `dotnet tool restore` in a step before the actions

We recommend pinning the actions to the commit SHA of a release tag (`v*`) instead of the tag itself. If you pin a commit between two releases, the previous release of the tool is installed, and the tool may not match the action.

From v1.0.0 on, you can also use the major tag (e.g. `@v1`). It moves to the latest stable release of that major version (prereleases excluded), so you get new minor and patch versions without updating the reference. Because a tag can point to another commit later, pinning to a SHA is safer.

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

| Action | Inputs | Files written |
|---|---|---|
| `actions/coverage` | `test-command`, `assembly-filters` (both required), `class-filters`, `root`, `config`, `output-dir`, `version`, `package-source` | `test.log`, `coverage.cobertura.xml`, `coverage/` and `coverage-check.txt` in `output-dir` (default `TestResults`) |
| `actions/static-check` | `root`, `config`, `output-dir`, `version`, `package-source` | `static-check.txt` in `output-dir` |
| `actions/mutation` | `project` (required), `stryker-config` (default `stryker-config.json`), `root`, `config`, `version`, `package-source` | Stryker reports and `summary.txt` in the directory given by the action's `report-dir` output |

`version` overrides the version of the tool to install, and `package-source` adds a NuGet source (e.g. a directory of nupkg files) to install it from. Use them to try a tool you packed yourself.

Every action also writes its result to the job summary.

You can build the `project` matrix from `obrussa.json` with `obrussa matrix`.

## Versioning

Obrussa follows [Semantic Versioning](https://semver.org/). A new version can fail your CI even if you change nothing in your repository, for example by adding a check. The version number tells you which updates can do that.

| Version | Changes |
|---|---|
| major | Incompatible changes to the check names, the properties and defaults of `obrussa.json`, the exit codes, the command-line arguments, the JSON output, the output of `obrussa matrix`, or the inputs and outputs of the actions |
| minor | New checks, checks that find more problems, and compatible new features. These can fail your CI |
| patch | Bug fixes that add no findings, such as a fix of a false positive |

Pinning an action to a commit SHA also pins the tool, because the action installs the version of the tool in that commit (see [GitHub Actions](#github-actions)). To take a new version, update the SHA. With the major tag (e.g. `@v1`), new minor versions are taken automatically, so they can fail your CI. Do not use the `version` input to install a version of the tool that differs from the action's, because the action may pass arguments that the tool does not know.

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

## License

[MIT](LICENSE)

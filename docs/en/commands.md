# Commands

```
obrussa <command> [options]
```

| Command | What it does |
|---|---|
| [`obrussa check`](#obrussa-check) | Static checks of the xUnit tests (no build needed) |
| [`obrussa coverage`](#obrussa-coverage) | Compares the branch coverage of each project with its threshold |
| [`obrussa mutation`](#obrussa-mutation) | Compares the mutation score (Stryker.NET) of each project with its threshold |
| [`obrussa matrix`](#obrussa-matrix) | Prints the projects and their settings as JSON |

`obrussa --help` prints the usage.

## Common options

| Option | Default | Meaning |
|---|---|---|
| `--root <dir>` | The current directory | Repository root |
| `--config <file>` | `<root>/obrussa.json` if it exists | [Configuration file](configuration.md) |

Relative paths in the other options and arguments are relative to `--root`. The path of `--config` is relative to the current directory.

Each option takes one value, and can be given only once unless noted. Unknown options are errors.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Passed |
| 1 | Failed: findings, or a score below its threshold |
| 2 | Invalid usage or input, e.g. an unknown option, a missing file or an invalid `obrussa.json`. The message is written to the standard error |

## obrussa check

```
obrussa check [--src <dir>] [--tests <dir>] [--diagnostic-id-pattern <regex>] [--format <text|json>]
```

Runs the [static checks](static-checks.md) on the source files under `src` and `tests`. No build is needed. Fails when there is any finding that is not suppressed.

| Option | Default | Meaning |
|---|---|---|
| `--src <dir>` | `src` in `obrussa.json` | Directory of the product code |
| `--tests <dir>` | `tests` in `obrussa.json` | Directory of the tests |
| `--diagnostic-id-pattern <regex>` | `diagnosticIdPattern` in `obrussa.json` | Form of the diagnostic IDs of Roslyn analyzers |
| `--format <text\|json>` | `text` | Output format |

### Text output

The findings are grouped by check. Each line has the path relative to the root, the line number and what was found.
The last line shows the number of test methods, findings and suppressed findings. If there are any, it also shows the number of `[ExcludeFromCodeCoverage]` attributes in `src` (`coverage exclusions`) and the [disabled checks](static-checks.md#turning-off-checks).

```
## NoAssertion (1)
  tests/MyLib.Tests/ParserTests.cs:12  ParserTests.Parses_a_number
## FixedDelay (1)
  tests/MyLib.Tests/ServiceTests.cs:30  Task.Delay
Test methods: 42, findings: 2, suppressed: 1, coverage exclusions: 3, disabled: FixedDelay; MyLib.Data: PublicTypeUntested
```

### JSON output

`--format json` prints the result as one line of JSON, e.g. to filter the findings or to pass them to an AI agent. The exit codes are the same as for the text output, and errors (exit code 2) are written to the standard error as text.

```json
{"testMethods":3,"suppressed":1,"coverageExclusions":0,"disabled":["FixedDelay"],"disabledByProject":{"MyLib.Data":["PublicTypeUntested"]},"findings":[{"kind":"NoAssertion","file":"tests/Lib.Tests/SampleTests.cs","line":3,"message":"SampleTests.A"}]}
```

| Property | Meaning |
|---|---|
| `testMethods` | The number of test methods |
| `suppressed` | The number of suppressed findings |
| `coverageExclusions` | The number of `[ExcludeFromCodeCoverage]` attributes in `src`, with or without a reason |
| `disabled` | The checks turned off by `disabledChecks` |
| `disabledByProject` | The checks turned off by `projects.*.disabledChecks`, by project |
| `findings` | The findings, in the same order as the text output |
| `findings[].kind` | The check name |
| `findings[].file` | The path relative to the root, with `/` as the separator |
| `findings[].line` | The line number |
| `findings[].message` | The same text as in the text output |

## obrussa coverage

```
obrussa coverage <Summary.json>
```

Compares the branch coverage of each [measured project](configuration.md#measured-projects) with its threshold (`branchCoverage` in `obrussa.json`).
The input is the `Summary.json` that ReportGenerator writes with `-reporttypes:JsonSummary`.

- A measured project that is not in the report fails, so that a new project is not left out.
- An assembly without branches counts as 100%.
- Code excluded with `[ExcludeFromCodeCoverage]` or a ReportGenerator filter is not in the report, so its amount is not shown here. `obrussa check` shows the number of the attributes.

Produce the input from a Debug build, so that the compiler does not optimize branches away:

```bash
dotnet build -c Debug
dotnet dotnet-coverage collect "dotnet test -c Debug --no-build" -f cobertura -o TestResults/coverage.cobertura.xml
dotnet reportgenerator -reports:TestResults/coverage.cobertura.xml -targetdir:TestResults/coverage -reporttypes:JsonSummary "-assemblyfilters:+MyLib*;-*.Tests" "-classfilters:-System.*;-Microsoft.*"
obrussa coverage TestResults/coverage/Summary.json
```

The class filters leave out code made by source generators (e.g. `System.Text.RegularExpressions.Generated`).

Output:

```
MyLib: 85.3% (threshold 80%: passed)
MyLib.Web: 72% (threshold 80%: FAILED)
MyLib.Cli: not measured (FAILED)
```

## obrussa mutation

```
obrussa mutation <mutation-report.json | directory>... [--threshold <0-100>]
```

Compares the mutation score in each Stryker.NET JSON report with its threshold. Give one or more report files or directories; for a directory (e.g. `StrykerOutput`), the newest `mutation-report.json` under it is used.

| Option | Default | Meaning |
|---|---|---|
| `--threshold <0-100>` | `mutationScore` of the project in `obrussa.json` | Threshold (%) for every report |

The score is (Killed + Timeout) / (Killed + Timeout + Survived + NoCoverage). These mutants are left out of it:

- `ConfigureAwait(false)` changed to `true`: tests have no synchronization context, so the behavior does not change.
- Mutants in a static context, such as static initializers: Stryker.NET cannot activate them. Their survivors are listed with `(static)`; verify them by applying the mutation by hand.

The score before the exclusions, which is Stryker.NET's own score, is shown as well.

Mutants that Stryker.NET ignored are not in either score. Their number is shown in the `Ignored` line, by how they were excluded:

| Shown as | Excluded by |
|---|---|
| `comment "<reason>"` | A `// Stryker disable` comment with that reason (cut to 50 characters) |
| `comment without a reason` | A `// Stryker disable` comment without a reason |
| `[ExcludeFromCodeCoverage]` | The attribute |
| `mutate`, `ignore-methods`, `ignore-mutations` | The Stryker.NET option of that name (`linq.*` included) |
| `by Stryker itself` | No exclusion of yours: e.g. mutants that are redundant, or unchanged when run with `since` |

When no mutant is left to measure, the score line ends with `(no mutants measured)`:

- If you excluded any mutant in one of the ways above (other than `by Stryker itself`), the score is 0%, because nothing assures the quality. If mutants were left out as unchanged by `since`, this does not apply. If that is intended, set the `mutationScore` of the project to `0`.
- Otherwise (e.g. a project with only interfaces, or without changes under `since`), the score is 100%.

The project of a report is the name of `projectRoot` in it (see [Measured projects](configuration.md#measured-projects)).

Output (the surviving mutants follow the score):

```
== MyLib (tests/MyLib.Tests/StrykerOutput/2026-01-01.12-00-00/reports/mutation-report.json)
Killed 120, Survived 10, NoCoverage 5; excluded: ConfigureAwait equivalents 3, static 1
Ignored 8: mutate 6, comment "logging only" 2; by Stryker itself: 14
Score: 88.9% (before exclusions: 87.1%), threshold 70.0%: passed
  [Survived] Parser.cs:42 Equality mutation -> '<=' | if (index < length)
```

Run Stryker.NET in the directory of the test project. Do not use Stryker.NET's `ignore-methods` for `ConfigureAwait`: it also ignores every mutant inside the awaited call.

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

Prints the [measured projects](configuration.md#measured-projects) and their settings as one line of JSON, e.g. to build a CI matrix. `--project` can be repeated to print only some projects; an unknown or ignored project is an error.

```json
[{"name":"MyLib","testDir":"tests/MyLib.Tests","testProjects":[],"branchCoverage":80,"mutationScore":70}]
```

| Property | Meaning |
|---|---|
| `name` | The csproj name |
| `testDir` | The test directory, relative to the root (`tests` and `projects.*.testDir` combined), with `/` as the separator |
| `testProjects` | `projects.*.testProjects`, relative to `testDir` (empty when not set) |
| `branchCoverage` | The branch coverage threshold (%) |
| `mutationScore` | The mutation score threshold (%) |

The projects are in name order.

# GitHub Actions

Obrussa provides three composite actions:

| Action | What it does |
|---|---|
| [`actions/coverage`](#actionscoverage) | Runs the tests with coverage and runs `obrussa coverage` |
| [`actions/static-check`](#actionsstatic-check) | Runs `obrussa check` |
| [`actions/mutation`](#actionsmutation) | Runs Stryker.NET for one project and runs `obrussa mutation` |

Each action fails the step when the command fails, and writes the result to the job summary.

## Before you use them

- Set up the .NET 10 SDK or later (e.g. with `actions/setup-dotnet`).
- Put the tools that the actions use in your repository's tool manifest, and run `dotnet tool restore` in a step before the actions. The actions use the versions in the manifest.
  - `actions/coverage`: `dotnet-coverage` and `dotnet-reportgenerator-globaltool`
  - `actions/mutation`: `dotnet-stryker`
- For `actions/coverage`, build the solution in Debug before the action, so that the compiler does not optimize branches away.

The actions install the Obrussa tool themselves (see [Tool version](#tool-version)), so it does not need to be in the manifest.

## Pinning

We recommend pinning the actions to the commit SHA of a release tag (`v*`) instead of the tag itself.
If you pin a commit between two releases, the previous release of the tool is installed, and the tool may not match the action.

From v1.0.0 on, you can also use the major tag (e.g. `@v1`). It moves to the latest stable release of that major version (prereleases excluded), so you get new minor and patch versions without updating the reference. Because a tag can point to another commit later, pinning to a SHA is safer.

## Example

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

`if: ${{ !cancelled() }}` runs the static checks even when the coverage check fails.

## Common inputs

Every action has these inputs:

| Input | Default | Meaning |
|---|---|---|
| `root` | `.` | Repository root, passed to the tool as `--root` |
| `config` | `<root>/obrussa.json` if it exists | Configuration file, passed to the tool as `--config` |
| `version` | The version of the action's commit | Version of the tool to install. See [Tool version](#tool-version) |
| `package-source` | none | Additional NuGet source (e.g. a directory of nupkg files) to install the tool from |

## actions/coverage

Runs the tests under dotnet-coverage, makes a report with ReportGenerator, and checks the branch coverage of every project under `src` with [`obrussa coverage`](commands.md#obrussa-coverage).

Steps:

1. Installs the tool.
2. Runs `test-command` under `dotnet dotnet-coverage collect` and writes the coverage in Cobertura format. The test output is also written to `test.log`.
3. Runs `dotnet reportgenerator` with `assembly-filters` and `class-filters`, and writes the text, JSON, GitHub Markdown and HTML summaries to `coverage/`.
4. Runs `obrussa coverage` on `coverage/Summary.json`, writes its output to `coverage-check.txt`, and writes it and the ReportGenerator summary to the job summary.

| Input | Required | Default | Meaning |
|---|---|---|---|
| `test-command` | yes | | Command that runs the tests, e.g. `dotnet test -c Debug --no-build` |
| `assembly-filters` | yes | | ReportGenerator assembly filters, e.g. `+MyLib*;-*.Tests`. Leave out the test assemblies and every assembly that is not under `src` |
| `class-filters` | no | `-System.*;-Microsoft.*` | ReportGenerator class filters. The default leaves out code made by source generators |
| `output-dir` | no | `TestResults` | Directory to write the files to |

Files written to `output-dir`:

| File | Content |
|---|---|
| `test.log` | Output of the tests |
| `coverage.cobertura.xml` | Coverage in Cobertura format |
| `coverage/` | ReportGenerator report (`Summary.txt`, `Summary.json`, `SummaryGithub.md`, HTML) |
| `coverage-check.txt` | Output of `obrussa coverage` |

## actions/static-check

Runs [`obrussa check`](commands.md#obrussa-check), writes its output to `static-check.txt` in `output-dir`, and writes it to the job summary. No build is needed.

| Input | Required | Default | Meaning |
|---|---|---|---|
| `output-dir` | no | `TestResults` | Directory to write `static-check.txt` to |

## actions/mutation

Runs Stryker.NET for one project under `src` and checks its mutation score with [`obrussa mutation`](commands.md#obrussa-mutation).
The test directory, the test projects and the threshold come from [`obrussa.json`](configuration.md).

Steps:

1. Installs the tool.
2. Reads the settings of `project` with `obrussa matrix --project`, and sets the `report-dir` output to `StrykerOutput` in the test directory. The output is set at this point, so that the logs can be uploaded even when a later step fails.
3. In the test directory, builds the test project and the projects in `testProjects`. On a fresh checkout, Stryker.NET's analysis of several test projects intermittently fails and leaves the failed one out without an error, so that its tests do not count. Building them first prevents this.
4. Runs `dotnet dotnet-stryker -f <stryker-config> --project <project>.csproj`, with `--test-project` for each of `testProjects`.
5. Runs `obrussa mutation` on `report-dir`, writes its output to `summary.txt` in `report-dir`, and writes it to the job summary.

| Input | Required | Default | Meaning |
|---|---|---|---|
| `project` | yes | | Project under `src` (csproj name) |
| `stryker-config` | no | `stryker-config.json` | Stryker.NET configuration file, relative to the working directory. Include the `json` reporter in it |

| Output | Meaning |
|---|---|
| `report-dir` | The `StrykerOutput` directory with the Stryker.NET reports and `summary.txt`, to upload as an artifact |

Keep `thresholds.break` in the Stryker.NET configuration at 0. Stryker.NET's own score includes the mutants that `obrussa mutation` leaves out, so let the action decide the result.

### Building the matrix from obrussa.json

Instead of listing the projects by hand, you can build the matrix with [`obrussa matrix`](commands.md#obrussa-matrix), so that a new project is included automatically. This example assumes the tool is in your tool manifest.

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

## Tool version

The actions do not build the tool. They install `Sashimi343.Obrussa` from NuGet with the version in `Directory.Build.props` of the action's commit, so the action and the tool versions match when the action is pinned to a released commit.
When several Obrussa actions run in the same job, the tool is installed only once.

`version` installs another version, and `package-source` adds a NuGet source to install it from. Use them to try a tool you packed yourself.
Do not use `version` to install a released version that differs from the action's, because the action may pass arguments that the tool does not know.

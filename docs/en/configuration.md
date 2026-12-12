# Configuration (obrussa.json)

Every command reads `obrussa.json` at the repository root (`--root`), or the file given with `--config`.
The file is optional, and so is every property in it.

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

## Properties

| Property | Type | Default | Meaning |
|---|---|---|---|
| `src` | string | `src` | Directory of the product code, relative to the root |
| `tests` | string | `tests` | Directory of the tests, relative to the root |
| `diagnosticIdPattern` | string | `^[A-Z]+\d{3,}$` | Regular expression for the diagnostic IDs of the Roslyn analyzers in `src`, used by `DiagnosticUntested` and `NoDiagnosticCaseUntested`. Narrow it to your prefix (e.g. `^ABC\d+$`) to reduce false positives |
| `defaults` | object | | Thresholds applied to every project |
| `defaults.branchCoverage` | number | `80` | Minimum branch coverage (%) for `obrussa coverage` |
| `defaults.mutationScore` | number | `70` | Minimum mutation score (%) for `obrussa mutation`, after the exclusions described in [Commands](commands.md#obrussa-mutation) |
| `ignoreProjects` | string[] | `[]` | Projects under `src` (csproj names without the extension) that are not measured, e.g. a packaging project without code |
| `disabledChecks` | string[] | `[]` | [Static checks](static-checks.md) that are not run. `all` is not allowed |
| `projects` | object | `{}` | Settings that differ from the defaults, keyed by csproj name |
| `projects.<name>.testDir` | string | `<name>.Tests` | Directory of the test project that tests the project, relative to `tests`. The mutation action runs Stryker.NET there, and `projects.*.disabledChecks` applies to the files in it |
| `projects.<name>.testProjects` | string[] | none | Test projects to pass to Stryker.NET with `--test-project`, relative to `testDir`. Without it, Stryker.NET uses the test project in `testDir` |
| `projects.<name>.branchCoverage` | number | `defaults.branchCoverage` | Minimum branch coverage (%) of the project |
| `projects.<name>.mutationScore` | number | `defaults.mutationScore` | Minimum mutation score (%) of the project |
| `projects.<name>.disabledChecks` | string[] | `[]` | Static checks that are not run on the files of the project, in addition to `disabledChecks`. See [Files of a project](#files-of-a-project) |

A score passes when it is greater than or equal to its threshold.

## Validation

Errors in the file make every command fail with exit code 2:

- Invalid JSON. Comments and trailing commas are allowed.
- Unknown properties, e.g. misspellings
- `null` values
- Unknown check names in `disabledChecks` and `projects.*.disabledChecks`
- With `--config`, a file that does not exist

Names in `projects` and `ignoreProjects` must be csproj names under `src`. `obrussa coverage` and `obrussa matrix` fail with exit code 2 otherwise, and so does `obrussa check` for the projects that have `disabledChecks`.

## Measured projects

The measured projects are every csproj under `src` (except those in `bin` and `obj`) minus `ignoreProjects`.
So a project you add is measured even if you forget to configure it.

- `obrussa coverage` matches the assemblies in the coverage report to the projects by name, so the assembly name must equal the csproj name. A measured project missing from the report fails.
  An assembly in the report that is not under `src` is checked with the default thresholds too, so leave it out with the assembly filters of ReportGenerator.
- `obrussa mutation` matches a Stryker.NET report to a project by the name of `projectRoot` in the report, the directory of the project under test. If the directory name differs from the csproj name, the default threshold applies instead of the project's.
- `obrussa matrix` prints the measured projects with their settings.

## Files of a project

`projects.*.disabledChecks` applies to the files of the project:

- A file under `src` belongs to the csproj in its nearest directory.
- A file under `tests` belongs to the projects whose `testDir` contains it. When several projects share a `testDir`, a check is turned off there only if all of them disable it, so that a shared test directory does not hide the findings of the other projects.
- A file that belongs to no project follows only `disabledChecks`.

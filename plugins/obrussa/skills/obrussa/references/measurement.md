# Measurement commands

The full reference of the commands, the static checks, `obrussa.json` and the actions is in the [Obrussa docs](https://github.com/sashimi343/Obrussa/tree/main/docs/en).

`<out>` is a working directory for the results. Inside the repository, use a git-ignored location such as `TestResults/`.
`obrussa` below stands for `dotnet obrussa` (in the tool manifest) or `dotnet tool exec Sashimi343.Obrussa --`.

## Tools

```bash
dotnet tool install Sashimi343.Obrussa
dotnet tool install dotnet-coverage
dotnet tool install dotnet-reportgenerator-globaltool
dotnet tool install dotnet-stryker
```

These are added to the tool manifest (`dotnet-tools.json` / `.config/dotnet-tools.json`), so ask the user first.
Without a manifest, `dotnet new tool-manifest` is needed.

## Configuration (obrussa.json)

Optional, at the repository root. Every property is optional; misspelled properties are rejected.

```jsonc
{
  "src": "src",                                // product code (default)
  "tests": "tests",                            // tests (default)
  "diagnosticIdPattern": "^ABC\\d+$",          // diagnostic IDs of analyzers (default ^[A-Z]+\d{3,}$)
  "defaults": { "branchCoverage": 80, "mutationScore": 70 },
  "ignoreProjects": ["MyLib.Package"],         // csproj under src that are not measured (e.g. no code)
  "disabledChecks": ["ConditionalLogic"],      // static checks that are not run
  "projects": {                                // only what differs from the defaults, by csproj name
    "MyLib.CodeFixes": { "testDir": "MyLib.Analyzers.Tests", "branchCoverage": 70, "mutationScore": 60 },
    "MyLib.Web": { "testProjects": ["MyLib.Web.Tests.csproj", "../MyLib.Integration.Tests/MyLib.Integration.Tests.csproj"] },
    "MyLib.Data": { "disabledChecks": ["PublicTypeUntested"] }
  }
}
```

- The measured projects are every csproj under `src` except `ignoreProjects`.
- `testDir` is relative to `tests` (default `<name>.Tests`); `testProjects` are relative to the test directory.
- `obrussa matrix` prints the resolved projects as JSON (useful for a CI matrix).

## Test runner

| Condition | Runner |
|---|---|
| `global.json` has `"test": { "runner": "Microsoft.Testing.Platform" }` | MTP |
| Otherwise | VSTest |

- With MTP, `dotnet test --collect "XPlat Code Coverage"` (coverlet.collector) fails with an argument error (exit code 5).
- With MTP, `dotnet test` takes a project with `--project <path>`.

## Coverage

dotnet-coverage measures from outside the process: it works with any runner and needs no project changes.
Measure a Debug build so that the optimizer does not remove branches.

```bash
dotnet build <solution> -c Debug
dotnet dotnet-coverage collect "dotnet test <solution> -c Debug --no-build" -f cobertura -o <out>/coverage.cobertura.xml
dotnet reportgenerator -reports:<out>/coverage.cobertura.xml -targetdir:<out>/coverage \
  -reporttypes:"TextSummary;JsonSummary;Html" \
  -assemblyfilters:"+<product assembly prefix>*;-*.Tests" \
  -classfilters:"-System.*;-Microsoft.*"
obrussa coverage <out>/coverage/Summary.json
```

- `-classfilters` excludes classes made by source generators (`System.Text.RegularExpressions.Generated`,
  `Microsoft.AspNetCore.OpenApi.Generated`, ...). Without it the numbers are badly skewed.
- `obrussa coverage` checks every project under src against its threshold and fails a project that was not measured.
  Exit code 0 passed / 1 failed / 2 invalid input.
- Per class values are in `Summary.json` (`coverage.assemblies[].classesinassembly[]`).
- Uncovered lines: see the Html report, or read the cobertura file directly:

```python
# python uncovered.py <coverage.cobertura.xml> <file name 1,file name 2,...>
import collections, re, sys, xml.etree.ElementTree as ET
want = set(sys.argv[2].split(','))
hits = collections.defaultdict(dict)
name = lambda fn: re.split(r'[\\/]', fn)[-1]  # also splits Windows paths
for c in ET.parse(sys.argv[1]).iter('class'):
    fn = c.get('filename')
    if name(fn) not in want:
        continue
    for l in c.iter('line'):
        n, h, br = int(l.get('number')), int(l.get('hits')), l.get('condition-coverage', '')
        prev = hits[fn].get(n, (0, ''))
        hits[fn][n] = (max(prev[0], h), br or prev[1])
for fn in sorted(hits):
    src = open(fn, encoding='utf-8-sig').read().splitlines()
    print('=====', name(fn))
    for n, (h, br) in sorted(hits[fn].items()):
        if h == 0 or (br and not br.startswith('100%')):
            print(f"  {n:4} {'MISS' if h == 0 else 'PART ' + br.split(' ')[0]:10} {src[n - 1].strip()[:110]}")
```

## Static checks

```bash
obrussa check [--root <dir>] [--src <dir>] [--tests <dir>] [--diagnostic-id-pattern <regex>] [--format <text|json>]
```

- `--format json` prints one line of JSON (`testMethods`, `suppressed`, `coverageExclusions`, `disabled`, `disabledByProject`, `findings` with `kind`, `file`, `line`, `message`), which is easier to filter than the text.
- The checks: `NoAssertion`, `FixedDelay`, `ConditionalLogic`, `Skipped`, `TautologicalAssertion` (reported in tests) and
  `DiagnosticUntested`, `NoDiagnosticCaseUntested`, `CodeFixUntested`, `PublicTypeUntested`, `ExclusionWithoutReason` (reported in src).
  What each one finds and skips: [static checks](https://github.com/sashimi343/Obrussa/blob/main/docs/en/static-checks.md).
- Defaults come from `obrussa.json` (`src`, `tests`, `diagnosticIdPattern`). Narrowing the pattern to the project's prefix reduces false positives.
- Exit code 0 (no finding) / 1 (findings) / 2 (invalid input, e.g. a missing directory). No build needed.
- The checks are syntax (name) based heuristics. Lambdas, local functions and abstract bases tested through derived types are handled,
  but always read the source before acting on a finding.
- Findings can be suppressed with `// obrussa disable [once] <checks|all> : <reason>` / `// obrussa restore <checks|all>` (see [suppressing findings](https://github.com/sashimi343/Obrussa/blob/main/docs/en/static-checks.md#suppressing-findings)).
  Add one only with the user's agreement; existing ones show up as `suppressed: N` in the last line of the output.
- Whole checks can be disabled with `"disabledChecks": ["<check>", ...]` in `obrussa.json`, or only for one project with
  `projects.<name>.disabledChecks`; they show up as `disabled: ...` in the last line (per project as `<name>: <checks>`).
  This hides real problems too, so add one only with the user's agreement.

## Mutation testing (Stryker.NET)

Run per src project, in the directory of the test project that tests it.

```bash
cd tests/<Foo.Tests>
dotnet dotnet-stryker --project <Foo>.csproj --output <out>/stryker/<Foo> --reporter json --reporter html [--test-runner mtp]
```

To keep measuring with the same settings, propose a configuration file at the repository root (with the user's agreement).
Do not put `project` in it: it changes per run.

```json
{
  "stryker-config": {
    "test-runner": "mtp",
    "reporters": [ "html", "json", "progress" ],
    "thresholds": { "high": 80, "low": 70, "break": 0 }
  }
}
```

```bash
cd tests/<Foo.Tests>
dotnet dotnet-stryker -f ../../stryker-config.json --project <Foo>.csproj
```

- `-f` is relative to the working directory. Without `--output`, reports go to `StrykerOutput/` in the test project: git-ignore it.
- Keep `break` at 0: Stryker's own score includes equivalent mutants, so gate with `obrussa mutation` instead.
- **Do not use `ignore-methods: ["ConfigureAwait"]`.** It excludes not only the argument of `ConfigureAwait` but every mutant in the awaited call
  (e.g. removing `await unitOfWork.SaveChangesAsync(...).ConfigureAwait(false)`, a real mutation).
  Likewise, excluding boolean mutations with `ignore-mutations` removes mutants that may be real holes.
- `--project` is required when the test project references several src projects.
- With MTP use `--test-runner mtp`. Running MTP tests with the VSTest runner fails to collect coverage and kills nothing.
  **High coverage with zero kills means a runner mismatch.**
- Several test projects can be given with `--test-project` (build them first: on a fresh checkout, Stryker's analysis of several test projects
  intermittently fails and silently leaves one out). Otherwise the score covers only the tests in that test project; say so in the report.
- The report JSON has `files[].mutants[]` with `status` (Killed / Survived / NoCoverage / Timeout / CompileError / Ignored),
  `mutatorName`, `location` and `static` (a mutant in a static context).

Summarize with Obrussa:

```bash
obrussa mutation <mutation-report.json | directory>... [--threshold 70]
```

- A directory is searched for its newest `mutation-report.json` (pass `StrykerOutput/`). Several inputs can be given.
- Score = (Killed + Timeout) / (Killed + Timeout + Survived + NoCoverage), without
  `ConfigureAwait(false → true)` equivalents and mutants in a static context (Stryker cannot activate them).
  The score before the exclusions (Stryker's own value) is shown too.
- The project is named after Stryker's `projectRoot` directory; its threshold is the `mutationScore` in `obrussa.json`, unless `--threshold` is given.
- Survivors are listed with their source line; static ones are marked `(static)` (candidates to verify by hand).
- The `Ignored` line counts the mutants excluded by comments, `[ExcludeFromCodeCoverage]` and Stryker options, by reason.
  Those `by Stryker itself` (redundant or unchanged mutants) are not a problem.
- `(no mutants measured)`: 0% when the user excluded any mutant (and `since` left out none), otherwise 100%. Neither says anything about the tests; say so in the report.
- Exit code 1 when any score is below its threshold.

Report both the score before and after the exclusions, and anything else excluded as equivalent or not measured
(triage in [mutant-triage.md](mutant-triage.md)).

## Flaky test detection

```bash
dotnet build <solution> -c Release
for i in $(seq 1 10); do dotnet test <solution> -c Release --no-build; done
```

Record the failures of each run and report any test whose result changed at least once. Do not run it alongside Stryker.

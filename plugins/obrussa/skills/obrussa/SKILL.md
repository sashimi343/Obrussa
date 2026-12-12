---
name: obrussa
description: >
  Evaluates the quality of a .NET (xUnit) unit test suite with branch coverage, mutation testing (Stryker.NET),
  static checks and flaky test detection using the Obrussa tool, then fills the gaps it finds by adding tests.
  Use it without being named when asked to evaluate, diagnose or improve test quality, measure coverage,
  run mutation testing or Stryker, find holes in the tests, check whether the tests are good enough before a release,
  or make test quality a CI gate.
  Not for advice on how to write an individual test (csharp-xunit) or for investigating why a single test fails.
---

# .NET Test Quality

Evaluate the existing tests with reproducible metrics before improving them.
The goal is not more tests but fewer bugs that the tests cannot detect.

## Scope and prerequisites

- Target: .NET + xUnit (v2 / v3), with either the VSTest or the Microsoft.Testing.Platform (MTP) runner.
- Tools: the .NET 10 SDK or later, and these dotnet tools: `Sashimi343.Obrussa` (command `obrussa`),
  `dotnet-coverage`, `dotnet-reportgenerator-globaltool`, `dotnet-stryker`.
  If the repository's tool manifest lacks them, ask the user before adding them; until then run Obrussa with
  `dotnet tool exec Sashimi343.Obrussa -- <command> ...` (nothing is installed).
  Python 3 is used only for the manual mutant check. Docker if the tests use Testcontainers or similar.
- General advice on writing tests belongs to the csharp-xunit skill. This skill covers evaluation, finding the holes and filling them.
- **Do not change the product code (src).** Report bugs or ambiguous specifications found while writing tests instead of fixing them.
  Change src only when the user asks for it separately, after agreeing on the approach.
- Explain the plan and get the user's agreement before adding tests, moving files or committing.
- Run slow jobs (Stryker, repeated test runs) in the background, one at a time
  (competing for the CPU breaks Stryker's timeout detection).

## Metrics and default thresholds

Use the thresholds agreed with the user. Without any, propose these (judged per project under src):

| Metric | Default threshold | How |
|---|---|---|
| Branch coverage | 80% or more | dotnet-coverage + ReportGenerator + `obrussa coverage` (generated code excluded) |
| Mutation score | 70% or more | Stryker.NET + `obrussa mutation` (equivalent and static mutants excluded; the score before the exclusions is shown too) |
| Tests without assertion, Skip, fixed delays (Thread.Sleep / Task.Delay), conditional logic in tests, tautological assertions on mocks | 0 | `obrussa check` |
| Untested public types, untested diagnostic IDs (if there are analyzers) | 0 | `obrussa check` |
| Flaky tests | 0 | Run every test N times (default 10) |

Coverage tells what ran; mutation testing tells whether mistakes are detected. Never judge by coverage alone.

If the repository has `obrussa.json`, its thresholds and exceptions are the agreed ones: read it first,
and record new agreements there instead of in documents (see [references/measurement.md](references/measurement.md)).

## Steps

### 1. Agree on the goal and scope

- A one-off diagnosis, or a CI gate kept in operation? For a gate, propose running Stryker only for the changed projects,
  with the composite actions of Obrussa (`actions/coverage`, `actions/static-check`, `actions/mutation`).
- Agree on the target (whole repository or some projects) and the thresholds.

### 2. Understand the current state

- Solution layout, which test project covers which src project, number of tests, size.
- The test runner: MTP if `global.json` has `"test": { "runner": "Microsoft.Testing.Platform" }`.
  With MTP, `coverlet.collector` (`--collect`) does not work; report it as an unused dependency if referenced.
- Test projects with external dependencies such as Docker.
- Make sure the build and a normal test run pass first. Do not measure otherwise.

### 3. Measure

Commands are in [references/measurement.md](references/measurement.md).

1. Coverage (line and branch, per project and per class, uncovered lines) and `obrussa coverage`
2. Static checks: `obrussa check`
3. Mutation: run Stryker per src project and summarize with `obrussa mutation`.
   Try a small project first: **zero kills with high coverage means a runner mismatch** (with MTP, `--test-runner mtp`).
4. Flaky test detection

The static checks are heuristics on names. Read the source to rule out false positives before reporting a finding.
**Never add `// obrussa disable` comments or `disabledChecks` entries in `obrussa.json` without the user's agreement**, even to make CI pass:
report the finding and why you think it is a false positive, and let the user decide.

### 4. Triage the surviving mutants

Criteria and known patterns: [references/mutant-triage.md](references/mutant-triage.md).

- **Real hole**: add a test
- **Equivalent mutant**: the behavior does not change, so it cannot be killed
- **Not measured (Stryker's false survivor)**: static initializers, EF Core model building and others where the mutation is never activated.
  Verify by applying the mutation by hand with `scripts/manual_mutants.py`
- **Unreachable code**: defensive branches and the like

Do not write a test the moment you see "Survived". Triage first, then decide.

### 5. Report

- A project × metric table with pass / fail. Show the mutation score before and after the exclusions.
- The real holes, by priority (file and what is missing).
- Measurement notes (what was excluded and why, tool limitations).
- Discrepancies between documentation and code, and suspected bugs.

### 6. Improve

Test patterns per kind of hole: [references/test-patterns.md](references/test-patterns.md).

1. Propose the cases to add as a table per class and get agreement.
2. If test files need reorganizing (several test classes in one file, `UnitTest1.cs`, ...),
   first move them without changing their content.
3. Add the tests and run them.
   - **Pin only behavior backed by documentation (XML documentation included) or existing tests.**
     Do not pin implementation details as the specification. When in doubt, ask the user instead of writing the test.
   - When a test fails, decide whether the test or src is wrong. If src is wrong, report it and stop.
   - Do not add tests whose result does not change under the mutation (tests that verify nothing).
4. Commit the reorganization and the additions separately; additions roughly per project.

### 7. Measure again and decide

- Rerun coverage and Stryker for the changed projects and triage the survivors again.
- If a threshold is still not met, show the breakdown of the rest (equivalent / not measured / unreachable / real holes)
  and let the user decide: accept it as an exception (a per-project threshold in `obrussa.json`), change src, and so on.
- Finally run all tests and the static checks once.

## The final report contains

- Metrics before and after, and the list of commits
- The breakdown of the remaining surviving mutants and the reasons
- Problems found in src (not fixed) and points of the specification to confirm
- Discrepancies between documentation and code

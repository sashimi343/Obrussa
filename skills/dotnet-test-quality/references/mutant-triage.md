# Triage of surviving mutants

Sort the survivors (Survived / NoCoverage) into four groups. Confirm the reason by reading the source; never guess.

| Group | Meaning | Action |
|---|---|---|
| Real hole | A test can kill it | Add a test |
| Equivalent mutant | The observable behavior does not change | Exclude and record why |
| Not measured (false survivor) | The tool could not activate the mutation; it is actually killed | Verify by hand, then exclude |
| Unreachable code | No input reaches the branch | Exclude and record why. Whether to remove it is a src decision for the user |

## Known equivalent mutants

- `ConfigureAwait(false)` → `true`: there is no synchronization context in tests, so nothing changes.
  `obrussa mutation` excludes these automatically. Do not use Stryker's `ignore-methods` for them
  (it also removes real mutants inside the awaited call).
- Removing `GC.SuppressFinalize(this)` in a class without a finalizer.
- Removing a null guard when the very next call throws the same `ArgumentNullException`
  (LINQ `Distinct()`, DI registration methods, `Dictionary.ContainsKey(null)`, ...).
  It is **not** equivalent if the next call would throw `NullReferenceException`, or if deferred execution (`yield`) changes when it throws.
- An unreachable right-hand side: `x.ToString() ?? string.Empty` (value types or non-null types), etc.
- Branches with the same result: `errors.Length == 0 ? Success() : Failure(errors)` where a Failure without errors equals Success;
  removing an early return when the rest of the method returns the same result.
- `First()` → `FirstOrDefault()` right after an assertion guaranteed the element exists.
- String mutations in log or error messages (unless the message itself is specified).
- Work that a later disposal does anyway: removing a transaction `Rollback` that `Dispose` / closing the connection does implicitly.
- A cache's `??=` → `=`: it is only rebuilt every time, with the same result.
- A framework wrapping exceptions: System.Text.Json wraps `InvalidOperationException` thrown in a converter in `JsonException`.
- The framework throwing the same exception: removing a home-made "already started" check when EF Core throws the same exception type.

## Known false survivors of Stryker

Stryker compiles every mutant into one assembly and switches them at run time. Code that runs only once per process
has already run before the switch, so the mutation has no effect.

- Static field initializers and static constructors. Marked `static: true` in the report JSON; `obrussa mutation` excludes them from the score.
- Instance code called from a static initialization (e.g. registration in a base class constructor, for values created in static fields of derived classes).
  Not flagged as `static`. **Which ones survive changes from run to run.**
- EF Core model building (conventions, `OnModelCreating`, `ConfigureConventions`): the model is cached per process.
- Anything else cached process-wide on first access (lazy singletons, ...).
- Analyzer code in `RegisterCompilationStartAction` that runs once per compilation setup.

To verify, apply the mutations one at a time with `scripts/manual_mutants.py` and run the tests (the file is always restored).

```text
# mutants.tsv (tab separated: label, file, old text, new text; the old text must appear exactly once in the file)
Version:19 remove	src/Foo/VersionConvention.cs	.IsConcurrencyToken(true);	;
Options:28 ??=	src/Foo/OptionsExtension.cs	_info ??= new Info(this)	_info = new Info(this)
```

```bash
python <this skill's folder>/scripts/manual_mutants.py <repository> mutants.tsv dotnet test --project tests/Foo.Tests
```

The result is KILLED / SURVIVED / BUILD ERROR / SKIP. KILLED means "not measured"; SURVIVED means triage it again as a real hole or equivalent.
Run it with the test project that contains the tests expected to detect the mutation, or it survives by mistake.

If a project relies on such code and stays below its threshold, the options are a lower per-project threshold in `obrussa.json`
or `// Stryker disable once <mutator> : <reason>` on the verified line. Decide with the user.

## Examples of unreachable code

- A code fix branch for a state that never produces the diagnostic (e.g. a constructor without modifiers is already private, so no diagnostic).
- Defensive early returns (a syntax node that is always found, ...).

Confirm it is unreachable by following the conditions of the callers. If it is reachable, write a test.

## Recording

List the excluded mutants in the report.

| File:line | Mutation | Group | Reason |
|---|---|---|---|
| `Foo.cs:42` | `ConfigureAwait(false→true)` | Equivalent | No synchronization context |
| `Bar.cs:10` | Statement removal | Not measured | KILLED by hand (runs only during model building) |

# Static checks

`obrussa check` reads the C# source files under `tests` and `src` and reports problems in the tests. It needs no build.
For the command line, see [Commands](commands.md#obrussa-check).

The checks are heuristics on the syntax trees: they look at the names of types, methods and attributes, not at the resolved symbols.
So false positives and false negatives can occur. Read the source to confirm each finding before acting on it, and [suppress](#suppressing-findings) a false positive with a comment.
If you find a false positive, please also report it as an issue.

## What is scanned

- Every `*.cs` file under the `tests` and `src` directories, except those in `bin` and `obj` directories.
- A **test method** is a method with an attribute whose name ends with `Fact` or `Theory`, such as `[Fact]`, `[Theory]`, `[StaFact]` and `[SkippableTheory]`.

## Checks

| Check | Reported in | Finds |
|---|---|---|
| [`NoAssertion`](#noassertion) | `tests` | Test methods that reach no assertion |
| [`FixedDelay`](#fixeddelay) | `tests` | `Thread.Sleep` and `Task.Delay` in test code |
| [`ConditionalLogic`](#conditionallogic) | `tests` | Control statements such as `if` and `for` in test methods |
| [`Skipped`](#skipped) | `tests` | Skipped test methods |
| [`TautologicalAssertion`](#tautologicalassertion) | `tests` | Assertions that only check what a mock was set up to return |
| [`DiagnosticUntested`](#diagnosticuntested) | `src` | Diagnostic IDs of analyzers without a test |
| [`NoDiagnosticCaseUntested`](#nodiagnosticcaseuntested) | `src` | Analyzers without a test of code that raises no diagnostic |
| [`CodeFixUntested`](#codefixuntested) | `src` | Code fix providers that no test references |
| [`PublicTypeUntested`](#publictypeuntested) | `src` | Public types that no test references |
| [`ExclusionWithoutReason`](#exclusionwithoutreason) | `src` | Exclusions from the coverage or the mutation testing without a reason |

"Reported in" is where the finding points to, and so where its suppression comment goes.

### NoAssertion

A test method that reaches no assertion passes whatever the code under test does.

These calls count as assertions:

- Calls on a receiver whose name ends with `Assert`, such as `Assert.Equal(...)` and `Assert.Throws(...)`
- Calls of methods whose names start with `Assert`, `Verify` (Moq, snapshot testing, Roslyn analyzer testing), `Should` (FluentAssertions, Shouldly) or `Received` (NSubstitute)
- `RunAsync` (Roslyn analyzer testing)
- Calls of methods in the same file that reach one of the above, directly or through other methods (matched by name)

```csharp
[Fact]
public void Parses_a_number()
{
    Parser.Parse("42");   // NoAssertion: the result is never checked
}
```

A test that checks only that no exception is thrown also has no assertion. Suppress it with a comment that says so.

### FixedDelay

`Thread.Sleep` and `Task.Delay` make tests slow, and flaky when the delay is too short on a busy machine.
Wait for the condition itself instead, or replace the clock with a fake one (e.g. `TimeProvider`).

Every call in files under `tests` is reported, including calls in helper methods and in code that is not a test method.

```csharp
await service.StartAsync();
await Task.Delay(500);   // FixedDelay
Assert.True(service.IsReady);
```

### ConditionalLogic

A test with branches or loops does not always check the same thing, and the test itself needs testing.
Split it into separate tests, or use `[Theory]` with data.

The `if`, `for`, `foreach`, `while`, `do` and `switch` statements in the body of a test method are reported.
Statements inside lambdas and local functions (e.g. a fake handler) are not, and neither are switch expressions and the conditional operator (`?:`).

```csharp
[Fact]
public void Formats_every_value()
{
    foreach (var value in Values)   // ConditionalLogic
    {
        Assert.NotEmpty(Formatter.Format(value));
    }
}
```

### Skipped

A skipped test checks nothing, and is easily forgotten. A test method with a `Skip = ...` argument in one of its attributes is reported.

```csharp
[Fact(Skip = "flaky")]   // Skipped
public void Sends_a_message() { ... }
```

### TautologicalAssertion

An assertion on a value that comes only from a mock checks the setup of the mock, not the code under test.
The mocks of Moq (`new Mock<T>()`, `Mock.Of<T>()`), NSubstitute (`Substitute.For<T>()`) and FakeItEasy (`A.Fake<T>()`) are recognized.

```csharp
[Fact]
public void Returns_the_user()
{
    var repo = new Mock<IUserRepository>();
    repo.Setup(r => r.Find(1)).Returns(new User("alice"));

    Assert.Equal("alice", repo.Object.Find(1).Name);   // TautologicalAssertion: no code under test runs
}
```

An assertion is reported when all of the following hold:

- Its values come from mocks (and constants), including values assigned through local variables, fields and properties of the test class.
- None of those mocks reaches other code: a mock reaches other code when it is passed as an argument (except to the mocking API and assertions), assigned to a member or put in an object initializer, in the test method, a constructor, a field initializer or a helper method of the class.
- No value of the assertion runs other code, creates an object (other than a mock) or comes from a parameter of the test.

These are not reported:

- Interaction checks such as `Verify` (Moq) and `Received` / `DidNotReceive` (NSubstitute)
- Moq mocks with `CallBase`, which run the real code of the members that are not set up

### DiagnosticUntested

Every diagnostic ID that a Roslyn analyzer reports needs a test that expects it.

- An **analyzer** is a class in `src` whose base type name ends with `DiagnosticAnalyzer`.
- Its **diagnostic IDs** are the identifiers in the class that match `diagnosticIdPattern` (default `^[A-Z]+\d{3,}$`), e.g. a constant named `ABC001` or a reference such as `DiagnosticIds.ABC001`. IDs written only as string literals (`"ABC001"`) are not recognized.
- The **tests of the analyzer** are the test methods in the files that use a generic type whose name ends with `Verifier` and has the analyzer as a type argument, e.g. `CSharpAnalyzerVerifier<MyAnalyzer, DefaultVerifier>`.

An ID is reported (on the analyzer class) when no test of the analyzer contains it as an identifier.

Set `diagnosticIdPattern` in [`obrussa.json`](configuration.md) to the form of your IDs (e.g. `^ABC\d+$`) to avoid treating other identifiers as IDs.

### NoDiagnosticCaseUntested

An analyzer also needs a test that code without the problem raises no diagnostic, so that it does not report false positives.
An analyzer is reported when every one of its tests (see [`DiagnosticUntested`](#diagnosticuntested)) contains an identifier that matches `diagnosticIdPattern`, that is, when no test checks that no diagnostic is raised. An analyzer without tests is reported too.

### CodeFixUntested

A class in `src` whose base type name ends with `CodeFixProvider` is reported when its name appears nowhere in the tests.

### PublicTypeUntested

A public type that no test refers to is probably tested only indirectly, or not at all.

Public top-level types in `src` (classes, records, structs, interfaces and enums) are reported when their names appear nowhere in the tests, with these exceptions:

- Static classes (e.g. extension methods) and interfaces also count as tested when the name of one of their methods or properties appears in the tests.
- An attribute class `FooAttribute` also counts as tested when `Foo` appears in the tests.
- Abstract types that a type in `src` derives from are skipped: they are tested through the derived types.
- Nested types, analyzers and code fix providers are skipped.

If a project is tested only through another project's tests (e.g. a data access layer tested through the use case tests), turn the check off for that project with `projects.*.disabledChecks` in [`obrussa.json`](configuration.md).

### ExclusionWithoutReason

Code excluded from the measurements is not checked by anything, so the exclusion must say why. These are reported in `src`:

- `// Stryker disable` comments (also in `/* */`) without a reason after `:`
- `[ExcludeFromCodeCoverage]` attributes without `Justification`, or with an empty one

```csharp
// Stryker disable once all                      // ExclusionWithoutReason
// Stryker disable once all : the log message is not part of the behavior

[ExcludeFromCodeCoverage]                        // ExclusionWithoutReason
[ExcludeFromCodeCoverage(Justification = "thin wrapper of the OS API")]
```

`Justification` does not exist on .NET Standard 2.0 (e.g. Roslyn analyzers) and .NET Framework. There, write the reason in a [suppression comment](#suppressing-findings): `// obrussa disable once ExclusionWithoutReason : <reason>`.
An attribute without `Justification` is not reported when code excluded by `#if` has it, in another branch of the same `#if` or next to the attributes of the same declaration.

These are not reported:

- Exclusions in configuration files (`stryker-config.json`, project files, ReportGenerator filters)
- Exclusions in code that is disabled by `#if` when no symbol is defined, e.g. in `#if NET`. Their attributes are not in the number of `coverage exclusions` either
- Empty reasons other than an empty string literal and `null`, e.g. `Justification = string.Empty`, and any empty reason in an `#if` inside the brackets of the attribute
- Files in the `tests` directory when it is inside `src`. If `tests` and `src` are the same directory, this check finds nothing and `coverage exclusions` is not counted

## Suppressing findings

Suppress a false positive with a comment in the same format as Stryker.NET. Always write the reason in the comment.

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
- `<checks>` is a comma-separated list of check names, or `all` for every check.
- Find the line of a finding by the line number in the output. A finding on a test method is at the line of the method's first attribute, and a finding on a type is at the line of its first attribute or modifier.
- The findings of the checks reported in `src` (see the [table](#checks)) are in files under `src`, so write their comments there.
- A comment starting with `// obrussa` that is malformed, names an unknown check or has no reason is an error (exit code 2).
- The number of suppressed findings is shown as `suppressed: N` in the last line of the output.

## Turning off checks

To turn off a check that your project does not adopt, use `disabledChecks` in [`obrussa.json`](configuration.md) instead of comments.
To turn it off only for some projects, use `projects.*.disabledChecks`.
The disabled checks are shown in the last line of the output as `disabled: ...`, e.g. `disabled: FixedDelay; MyLib.Data: PublicTypeUntested`.

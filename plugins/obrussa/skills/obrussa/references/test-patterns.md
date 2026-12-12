# Test patterns per kind of hole

In every pattern, pin only behavior backed by documentation (XML documentation included) or existing tests.

## Boundaries

- Test both "exactly" and "one past" for minimum, maximum, range and length rules (detects `<` vs `<=`).
- Also 0, negative values, empty strings, empty collections, and ranges whose minimum equals their maximum.
- Dates and times: exactly at the boundary (equal to "now") and ±1 tick / 1 second.
- A `[Theory]` with `[InlineData]` rows makes missing boundaries visible.

## Both success and failure paths, and every overload

- Test both success and failure of `Result` types and `TryXxx`, for every overload.
- For throwing overloads (with an error code, an exception factory, ...), also check that they return themselves or the value on success.
- Check that a value factory is not called on failure with a lambda that throws when called.

## Test support code (assertion helpers, test infrastructure)

- Test that it fails when it should (`Assert.ThrowsAny<XunitException>(...)`). With success cases only, emptying it still passes.
- Check the cleanup of test infrastructure (transactions, DbContext, containers), and that calling `DisposeAsync` twice is safe.
- For external dependencies with large interfaces (e.g. Testcontainers containers), a fake built with `System.Reflection.DispatchProxy`
  that records the calls verifies the flow (order of start, initialization and disposal, lazy creation) without Docker.

## Equality

- Call `a.Equals(a)` explicitly for self comparison. **xUnit's `Assert.Equal(a, a)` does not call `Equals` for the same reference.**
- Another instance with the same value, a different value, a different type (the same ID with another type is not equal), `Equals(object)` with another type.
- null on either side of `==` / `!=`, both null. Equal `GetHashCode`.

## Null guards and argument validation

- `Assert.Throws<ArgumentNullException>` (checking `ParamName` is stronger).
- A missing guard is detectable when it would cause `NullReferenceException`, or when deferred execution delays the exception until enumeration.
  If the next call throws the same exception, it is an equivalent mutant (mutant-triage.md): do not force a test.

## Collections and queries

- **Verify the contents, not only the count.** A paging test that checks only the count passes even when the `Skip` calculation is broken.
- First, middle and last page, a page past the end, zero items.

## DI registration and configuration

- Resolve the registered services and `IOptions<T>` and check what was configured (registered converters, ...).
- Check that callbacks passed by the user (`configure`, ...) are called.
- For registration by assembly scanning, use a state that is detected only when scanning happened (e.g. a duplicate registration exception).
- When validation builds a model or configuration, make sure the test configuration meets the production assumptions (required types registered, ...).

## Logging

- Register a recording `ILoggerProvider` with `AddLogging(b => b.AddProvider(...))` and check category, level and message.

## Time and culture

- Use a fixed `TimeProvider` (one that can also set `LocalTimeZone`) instead of `Thread.Sleep` / `Task.Delay`.
  Test logic based on the local date in a time zone whose date differs from UTC.
- Do not verify localized messages as a rule; verify `ErrorType`, `Target`, `ParamName` and the like.
  If needed, switch `CultureInfo.CurrentUICulture` in try/finally.

## Static registration (type-safe enums, ...)

- A duplicate definition throws during type initialization. Check `InnerException` and `ParamName` of `Assert.Throws<TypeInitializationException>`.
- Use a separate defining type per test (a type whose initialization failed cannot be used again in the process).

## EF Core

- If both `SaveChanges` and `SaveChangesAsync` are overridden, test both.
- Required and optional relationships behave differently when a child is removed from the collection (required: deleted, optional: set to null).
  Prepare a model for each.
- Check that it works without the optional extensions (`UseXxx`).

## Roslyn code fixes

- Keep the indentation (trivia) when the accessor or member with modifiers is on another line.
- Keep attributed accessors, multiple access modifiers (`protected internal`) and non-access modifiers (`unsafe`, ...), and their order.
- Test code with `unsafe` needs `CSharpCompilationOptions.WithAllowUnsafe(true)` in `SolutionTransforms`.

## Do not add

- Tests without assertions, or whose result does not change under the mutation.
- Tests that assert what a mock was set up to return (`TautologicalAssertion`): pass the mock to the code under test and assert its result instead.
- Tests that pin undocumented implementation details (e.g. "the last configuration wins") as the specification.
- Tests that create states impossible in production just to run unreachable code.

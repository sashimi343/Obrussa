using System.Text.Json;

namespace Obrussa.Tests;

public sealed class MutationSummaryTests : IDisposable
{
    private const string Source = "class C\n{\n    async Task M() => await Run().ConfigureAwait(false);\n    static readonly int X = 1 + 2;\n    int Y() => 1 + 2;\n}\n";

    private readonly TempRepository repo = new();

    public void Dispose() => repo.Dispose();

    private static object Mutant(string status, int line, string mutator = "Arithmetic mutation", int from = 1, int to = 2, bool isStatic = false, string replacement = "1 - 2", string? reason = null) => new
    {
        status,
        statusReason = reason,
        mutatorName = mutator,
        replacement,
        @static = isStatic,
        location = new { start = new { line, column = from }, end = new { line, column = to } },
    };

    private void Report(string path, params object[] mutants) =>
        repo.Write(path, JsonSerializer.Serialize(new
        {
            projectRoot = Path.Combine(repo.Root, "src", "Lib"),
            files = new Dictionary<string, object> { [Path.Combine(repo.Root, "src", "Lib", "C.cs")] = new { source = Source, mutants } },
        }));

    // "false" of ConfigureAwait(false) on line 3: columns are 1-based and the end is exclusive
    private static readonly object ConfigureAwaitMutant = Mutant("Survived", 3, "Boolean mutation", 50, 55, replacement: "true");

    [Fact]
    public void Scores_killed_and_timeout_over_all_tested_mutants()
    {
        Report("r.json", Mutant("Killed", 5), Mutant("Timeout", 5), Mutant("Killed", 5), Mutant("Survived", 5), Mutant("CompileError", 5), Mutant("Ignored", 5));

        var result = MutationSummary.Summarize(Path.Combine(repo.Root, "r.json"));

        Assert.Equal(("Lib", 3, 1, 0), (result.Name, result.Killed, result.Survived, result.NoCoverage));
        Assert.Equal(75, result.Score);
        Assert.Equal(75, result.RawScore);
    }

    [Fact]
    public void Excludes_ConfigureAwait_equivalents_and_static_mutants_from_the_score_only()
    {
        Report("r.json", Mutant("Killed", 5), ConfigureAwaitMutant, Mutant("Survived", 4, isStatic: true), Mutant("Killed", 4, isStatic: true), Mutant("NoCoverage", 5));

        var result = MutationSummary.Summarize(Path.Combine(repo.Root, "r.json"));

        Assert.Equal((1, 0, 1, 1, 2), (result.Killed, result.Survived, result.NoCoverage, result.ConfigureAwait, result.Static));
        Assert.Equal(50, result.Score);
        Assert.Equal(40, result.RawScore);
        Assert.Equal(
            ["[Survived] C.cs:4 Arithmetic mutation (static) -> '1 - 2' | static readonly int X = 1 + 2;", "[NoCoverage] C.cs:5 Arithmetic mutation -> '1 - 2' | int Y() => 1 + 2;"],
            result.Survivors);
    }

    [Theory]
    [InlineData("Arithmetic mutation", 50, 55)] // another mutator
    [InlineData("Boolean mutation", 49, 55)] // not exactly "false"
    public void Keeps_other_mutants_on_a_ConfigureAwait_line(string mutator, int from, int to)
    {
        Report("r.json", Mutant("Survived", 3, mutator, from, to));

        Assert.Equal(0, MutationSummary.Summarize(Path.Combine(repo.Root, "r.json")).ConfigureAwait);
    }

    [Fact]
    public void Scores_100_without_mutants()
    {
        Report("r.json");

        var result = MutationSummary.Summarize(Path.Combine(repo.Root, "r.json"));

        Assert.Equal((100, 100), (result.Score, result.RawScore));
    }

    [Fact]
    public void Writes_the_ignored_mutants_by_reason_apart_from_those_ignored_by_Stryker()
    {
        Report("r.json",
            Mutant("Killed", 5),
            Mutant("Ignored", 5, reason: "Removed by mutate filter"),
            Mutant("Ignored", 5, reason: "Removed by mutate filter"),
            Mutant("Ignored", 5, reason: "Removed by method filter"),
            Mutant("Ignored", 5, reason: "Removed by mutation type filter"),
            Mutant("Ignored", 5, reason: "Removed by linq expression filter"),
            Mutant("Ignored", 5, reason: "Removed by exclude from code coverage filter"),
            Mutant("Ignored", 5, reason: "Ignored via code comment."),
            Mutant("Ignored", 5),
            Mutant("Ignored", 5, reason: " "),
            Mutant("Ignored", 5, reason: " " + new string('x', 51)),
            Mutant("Ignored", 5, reason: "Removed by the filter of the caller"),
            Mutant("Ignored", 5, reason: "Drops the filter"),
            Mutant("Ignored", 5, reason: "Removed by block already covered filter"),
            Mutant("Ignored", 5, reason: "Removed by since filter"),
            Mutant("Ignored", 5, reason: "Removed by baseline filter"),
            Mutant("Ignored", 5, reason: "Result based on previous run"));

        var (exitCode, output, _) = repo.Run("mutation", "r.json");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            $"Ignored 12: comment without a reason 3, ignore-mutations 2, mutate 2, [ExcludeFromCodeCoverage] 1, comment \"Drops the filter\" 1, comment \"Removed by the filter of the caller\" 1, comment \"{new string('x', 50)}\" 1, ignore-methods 1; by Stryker itself: 4",
            output.Split(Environment.NewLine)[2]);
        Assert.DoesNotContain("no mutants measured", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_when_the_user_excluded_every_mutant_unless_the_threshold_is_0()
    {
        Report("r.json", Mutant("Ignored", 5, reason: "Removed by mutate filter"), ConfigureAwaitMutant);

        var (exitCode, output, _) = repo.Run("mutation", "r.json");

        Assert.Equal(1, exitCode);
        Assert.Contains("Score: 0.0% (before exclusions: 0.0%), threshold 70.0%: FAILED (no mutants measured)", output, StringComparison.Ordinal);
        Assert.Equal(0, repo.Run("mutation", "r.json", "--threshold", "0").ExitCode);
    }

    [Fact]
    public void Passes_when_since_left_out_the_mutants_that_the_user_did_not_exclude()
    {
        Report("r.json", Mutant("Ignored", 5, reason: "logging only"), Mutant("Ignored", 5, reason: "Removed by since filter"), Mutant("Ignored", 5, reason: "Removed by block already covered filter"));

        var (exitCode, output, _) = repo.Run("mutation", "r.json");

        Assert.Equal(0, exitCode);
        Assert.Contains("Score: 100.0% (before exclusions: 100.0%), threshold 70.0%: passed (no mutants measured)", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Passes_when_only_Stryker_or_Obrussa_left_out_the_mutants()
    {
        Report("r.json", Mutant("Ignored", 5, reason: "Removed by block already covered filter"), Mutant("Killed", 4, isStatic: true));

        var (exitCode, output, _) = repo.Run("mutation", "r.json");

        Assert.Equal(0, exitCode);
        Assert.Contains("Ignored 0; by Stryker itself: 1", output, StringComparison.Ordinal);
        Assert.Contains("Score: 100.0% (before exclusions: 100.0%), threshold 70.0%: passed (no mutants measured)", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Uses_the_newest_report_under_a_directory()
    {
        Report("StrykerOutput/old/reports/mutation-report.json", Mutant("Survived", 5));
        Report("StrykerOutput/new/reports/mutation-report.json", Mutant("Killed", 5));
        File.SetLastWriteTimeUtc(Path.Combine(repo.Root, "StrykerOutput/old/reports/mutation-report.json"), DateTime.UtcNow.AddHours(-1));

        Assert.EndsWith(Path.Combine("new", "reports", "mutation-report.json"), MutationSummary.FindReport(Path.Combine(repo.Root, "StrykerOutput")), StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_below_the_threshold_of_the_project_in_the_configuration()
    {
        repo.Write("obrussa.json", """{ "defaults": { "mutationScore": 90 }, "projects": { "Lib": { "mutationScore": 50 } } }""");
        Report("r.json", Mutant("Killed", 5), Mutant("Survived", 5));

        var (exitCode, output, _) = repo.Run("mutation", "r.json");

        Assert.Equal(0, exitCode);
        Assert.Contains("Score: 50.0% (before exclusions: 50.0%), threshold 50.0%: passed", output, StringComparison.Ordinal);
        Assert.Equal(1, repo.Run("mutation", "r.json", "--threshold", "50.1").ExitCode);
    }

    [Fact]
    public void Writes_the_counts_scores_and_survivors_of_each_report()
    {
        Report("r.json", Mutant("Killed", 5), ConfigureAwaitMutant, Mutant("Survived", 4, isStatic: true), Mutant("Survived", 5, replacement: new string('x', 60)));

        var (_, output, _) = repo.Run("mutation", "r.json", "--threshold", "40");

        Assert.Equal(
            [
                "== Lib (r.json)",
                "Killed 1, Survived 1, NoCoverage 0; excluded: ConfigureAwait equivalents 1, static 1",
                "Score: 50.0% (before exclusions: 25.0%), threshold 40.0%: passed",
                "  [Survived] C.cs:4 Arithmetic mutation (static) -> '1 - 2' | static readonly int X = 1 + 2;",
                $"  [Survived] C.cs:5 Arithmetic mutation -> '{new string('x', 50)}' | int Y() => 1 + 2;",
            ],
            output.TrimEnd().Split(Environment.NewLine));
    }

    [Fact]
    public void Fails_when_any_report_is_below_its_threshold()
    {
        Report("pass.json", Mutant("Killed", 5));
        Report("fail.json", Mutant("Survived", 5));

        var (exitCode, output, _) = repo.Run("mutation", "pass.json", "fail.json");

        Assert.Equal(1, exitCode);
        Assert.Contains("threshold 70.0%: passed", output, StringComparison.Ordinal);
        Assert.Contains("threshold 70.0%: FAILED", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing.json")]
    [InlineData("invalid.json")]
    public void Fails_with_exit_code_2_for_a_missing_or_invalid_report(string file)
    {
        repo.Write("invalid.json", """{ "files": 1 }""");

        Assert.Equal(2, repo.Run("mutation", file).ExitCode);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("101")]
    [InlineData("-1")]
    public void Rejects_an_invalid_threshold(string threshold)
    {
        Report("r.json");

        Assert.Equal(2, repo.Run("mutation", "r.json", "--threshold", threshold).ExitCode);
    }
}

using System.Text.Json;

namespace Obrussa.Tests;

public sealed class CoverageCheckTests : IDisposable
{
    private readonly TempRepository repo = new();

    public CoverageCheckTests() => repo.Project("src/A/A.csproj").Project("src/B/B.csproj").Project("src/Pack/Pack.csproj");

    public void Dispose() => repo.Dispose();

    private void Summary(params (string Name, double? Branch)[] assemblies) =>
        repo.Write("Summary.json", JsonSerializer.Serialize(new
        {
            coverage = new { assemblies = assemblies.Select(a => new { name = a.Name, branchcoverage = a.Branch }) },
        }));

    [Fact]
    public void Passes_projects_at_or_above_their_thresholds()
    {
        repo.Write("obrussa.json", """{ "ignoreProjects": ["Pack"], "projects": { "B": { "branchCoverage": 60 } } }""");
        Summary(("A", 80), ("B", 60.5));

        var (exitCode, output, _) = repo.Run("coverage", "Summary.json");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            ["A: 80% (threshold 80%: passed)", "B: 60.5% (threshold 60%: passed)"],
            output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Fails_a_project_below_its_threshold()
    {
        repo.Write("obrussa.json", """{ "ignoreProjects": ["Pack"] }""");
        Summary(("A", 79.9), ("B", 100));

        var (exitCode, output, _) = repo.Run("coverage", "Summary.json");

        Assert.Equal(1, exitCode);
        Assert.Contains("A: 79.9% (threshold 80%: FAILED)", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_a_project_under_src_that_was_not_measured()
    {
        Summary(("A", 100), ("B", 100));

        var (exitCode, output, _) = repo.Run("coverage", "Summary.json");

        Assert.Equal(1, exitCode);
        Assert.Contains("Pack: not measured (FAILED)", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Passes_an_assembly_without_branches_and_skips_ignored_assemblies()
    {
        repo.Write("obrussa.json", """{ "ignoreProjects": ["Pack"] }""");
        Summary(("A", null), ("B", 90), ("Pack", 0));

        var (exitCode, output, _) = repo.Run("coverage", "Summary.json");

        Assert.Equal(0, exitCode);
        Assert.Contains("A: 100%", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Pack", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing.json")]
    [InlineData("invalid.json")]
    public void Fails_with_exit_code_2_for_a_missing_or_invalid_summary(string file)
    {
        repo.Write("invalid.json", """{ "summary": {} }""");

        Assert.Equal(2, repo.Run("coverage", file).ExitCode);
    }
}

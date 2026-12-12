namespace Obrussa.Tests;

public sealed class ConfigurationTests : IDisposable
{
    private readonly TempRepository repo = new();

    public void Dispose() => repo.Dispose();

    [Fact]
    public void Lists_every_project_under_src_with_defaults_applied_in_name_order()
    {
        repo.Project("src/B/B.csproj").Project("src/nested/A/A.csproj").Project("src/A/bin/Copy.csproj");

        var (exitCode, output, _) = repo.Run("matrix");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            """[{"name":"A","testDir":"tests/A.Tests","testProjects":[],"branchCoverage":80,"mutationScore":70},{"name":"B","testDir":"tests/B.Tests","testProjects":[],"branchCoverage":80,"mutationScore":70}]""",
            output.Trim());
    }

    [Fact]
    public void Applies_the_configuration_and_filters_by_project()
    {
        repo.Project("lib/A/A.csproj").Project("lib/B/B.csproj").Project("lib/Pack/Pack.csproj").Write("obrussa.json", """
            {
              // comments and trailing commas are allowed
              "src": "lib",
              "tests": "spec/",
              "defaults": { "mutationScore": 60 },
              "ignoreProjects": ["Pack"],
              "projects": { "B": { "testDir": "Shared.Tests", "testProjects": ["x.csproj"], "branchCoverage": 50 }, },
            }
            """);

        var (exitCode, output, _) = repo.Run("matrix", "--project", "B");

        Assert.Equal(0, exitCode);
        Assert.Equal("""[{"name":"B","testDir":"spec/Shared.Tests","testProjects":["x.csproj"],"branchCoverage":50,"mutationScore":60}]""", output.Trim());
    }

    [Fact]
    public void Reads_the_configuration_from_the_given_file()
    {
        repo.Project("src/A/A.csproj").Write("custom.json", """{ "defaults": { "branchCoverage": 1 } }""");

        var output = repo.Run("matrix", "--config", Path.Combine(repo.Root, "custom.json")).Output;

        Assert.Contains("\"branchCoverage\":1,", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "projets": {} }""", "projets")]
    [InlineData("""{ "projects": { "Missing": {} } }""", "not found under src: Missing")]
    [InlineData("""{ "ignoreProjects": ["Missing"] }""", "not found under src: Missing")]
    [InlineData("""{ "defaults": 1 }""", "Invalid configuration")]
    [InlineData("""{ "disabledChecks": null }""", "Invalid configuration")]
    [InlineData("""{ "ignoreProjects": null }""", "Invalid configuration")]
    [InlineData("""{ "disabledChecks": ["FixedDelay", "NoAsertion", "all"] }""", "obrussa.json: NoAsertion, all (known: NoAssertion, FixedDelay,")]
    [InlineData("""{ "projects": { "A": { "disabledChecks": ["Nope"] } } }""", "projects.A.disabledChecks of")]
    [InlineData("""{ "projects": { "A": { "disabledChecks": null } } }""", "Invalid configuration")]
    [InlineData("""{ "projects": { "A": null } }""", "projects.A is null")]
    public void Rejects_an_invalid_configuration(string json, string message)
    {
        repo.Project("src/A/A.csproj").Write("obrussa.json", json);

        var (exitCode, _, error) = repo.Run("matrix");

        Assert.Equal(2, exitCode);
        Assert.Contains(message, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--project", "Missing")]
    [InlineData("--config", "missing.json")]
    public void Rejects_an_unknown_project_or_a_missing_configuration_file(string option, string value)
    {
        repo.Project("src/A/A.csproj");

        Assert.Equal(2, repo.Run("matrix", option, value).ExitCode);
    }

    [Fact]
    public void Rejects_a_missing_src_directory()
    {
        var (exitCode, _, error) = repo.Run("matrix");

        Assert.Equal(2, exitCode);
        Assert.Contains("Directory not found", error, StringComparison.Ordinal);
    }
}

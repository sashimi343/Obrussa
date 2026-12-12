using System.Text.Json;
using System.Text.Json.Serialization;

namespace Obrussa;

/// <summary>The contents of obrussa.json. Every property is optional.</summary>
internal sealed record ObrussaConfig
{
    public const string FileName = "obrussa.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // A misspelled property would otherwise be ignored silently
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // null for a non-nullable property (e.g. "disabledChecks": null) would otherwise crash later
        RespectNullableAnnotations = true,
    };

    /// <summary>Directory of the product code, relative to the root.</summary>
    public string Src { get; init; } = "src";

    /// <summary>Directory of the tests, relative to the root.</summary>
    public string Tests { get; init; } = "tests";

    /// <summary>Form of the diagnostic IDs of Roslyn analyzers in src (narrow it to your prefix to reduce false positives).</summary>
    public string DiagnosticIdPattern { get; init; } = @"^[A-Z]+\d{3,}$";

    public Thresholds Defaults { get; init; } = new();

    /// <summary>Projects (csproj names) under src that are not measured, e.g. a packaging project without code.</summary>
    public IReadOnlyList<string> IgnoreProjects { get; init; } = [];

    /// <summary>Settings that differ from the defaults, by csproj name.</summary>
    public IReadOnlyDictionary<string, ProjectConfig> Projects { get; init; } = new Dictionary<string, ProjectConfig>();

    /// <summary>Static checks (see <see cref="StaticCheck.Kinds"/>) that are not run.</summary>
    public IReadOnlyList<string> DisabledChecks { get; init; } = [];

    public static ObrussaConfig Load(string? path, string root)
    {
        var file = path is null ? Path.Combine(root, FileName) : Path.GetFullPath(path);
        if (!File.Exists(file))
        {
            return path is null ? new ObrussaConfig() : throw new CommandException($"Configuration not found: {file}");
        }

        ObrussaConfig config;
        try
        {
            config = JsonSerializer.Deserialize<ObrussaConfig>(File.ReadAllText(file), JsonOptions) ?? new ObrussaConfig();
        }
        catch (JsonException e)
        {
            throw new CommandException($"Invalid configuration {file}: {e.Message}");
        }

        // RespectNullableAnnotations does not cover dictionary values
        if (config.Projects.FirstOrDefault(p => p.Value is null).Key is { } nullProject)
        {
            throw new CommandException($"Invalid configuration {file}: projects.{nullProject} is null");
        }
        foreach (var (property, checks) in config.Projects.Select(p => ($"projects.{p.Key}.disabledChecks", p.Value.DisabledChecks)).Prepend(("disabledChecks", config.DisabledChecks)))
        {
            var unknown = checks.Except(StaticCheck.Kinds).ToList();
            if (unknown.Count > 0)
            {
                throw new CommandException($"Unknown checks in {property} of {file}: {string.Join(", ", unknown)} (known: {string.Join(", ", StaticCheck.Kinds)})");
            }
        }

        return config;
    }

    public string SrcPath(string root) => Path.GetFullPath(Src, root);

    public string TestsPath(string root) => Path.GetFullPath(Tests, root);

    /// <summary>The settings of a project, with the defaults applied.</summary>
    public ProjectSettings Settings(string name)
    {
        Projects.TryGetValue(name, out var project);
        return new ProjectSettings(
            name,
            $"{Tests.Replace('\\', '/').TrimEnd('/')}/{TestDirName(name)}",
            project?.TestProjects ?? [],
            project?.BranchCoverage ?? Defaults.BranchCoverage,
            project?.MutationScore ?? Defaults.MutationScore);
    }

    /// <summary>Test project directory of a project, relative to the tests directory.</summary>
    public string TestDirName(string name) => Projects.GetValueOrDefault(name)?.TestDir ?? $"{name}.Tests";

    /// <summary>Every csproj under src except the ignored ones, in name order.</summary>
    public IReadOnlyList<ProjectSettings> ResolveProjects(string root)
    {
        var src = SrcPath(root);
        if (!Directory.Exists(src))
        {
            throw new CommandException($"Directory not found: {src} (set \"src\" in {FileName})");
        }

        var names = Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !SourceFiles.IsBuildOutput(p))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .ToHashSet();
        var unknown = Projects.Keys.Concat(IgnoreProjects).Where(n => !names.Contains(n)).Order(StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new CommandException($"Projects in {FileName} not found under {Src}: {string.Join(", ", unknown)}");
        }

        return names.Except(IgnoreProjects).Order(StringComparer.Ordinal).Select(Settings).ToList();
    }
}

internal sealed record Thresholds
{
    /// <summary>Minimum branch coverage (%).</summary>
    public double BranchCoverage { get; init; } = 80;

    /// <summary>Minimum mutation score (%), after excluding equivalent and static mutants.</summary>
    public double MutationScore { get; init; } = 70;
}

internal sealed record ProjectConfig
{
    /// <summary>Test project directory to run Stryker in, relative to the tests directory (default: &lt;name&gt;.Tests).</summary>
    public string? TestDir { get; init; }

    /// <summary>Test projects to pass to Stryker, relative to the test directory (default: Stryker finds the one in the directory).</summary>
    public IReadOnlyList<string>? TestProjects { get; init; }

    public double? BranchCoverage { get; init; }

    public double? MutationScore { get; init; }

    /// <summary>Static checks that are not run on the files of this project and its test directory, in addition to the global ones.</summary>
    public IReadOnlyList<string> DisabledChecks { get; init; } = [];
}

/// <param name="TestDir">Relative to the root, with forward slashes.</param>
internal sealed record ProjectSettings(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("testDir")] string TestDir,
    [property: JsonPropertyName("testProjects")] IReadOnlyList<string> TestProjects,
    [property: JsonPropertyName("branchCoverage")] double BranchCoverage,
    [property: JsonPropertyName("mutationScore")] double MutationScore);

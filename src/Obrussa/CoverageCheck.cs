using System.Globalization;
using System.Text.Json;

namespace Obrussa;

/// <param name="BranchCoverage">Null when the project was not measured (fails). An assembly without branches counts as 100%.</param>
internal sealed record CoverageResult(string Name, double? BranchCoverage, double Threshold)
{
    public bool Passed => BranchCoverage >= Threshold;
}

/// <summary>
/// Checks the branch coverage per assembly in a ReportGenerator JsonSummary (Summary.json).
/// Every project under src except the ignored ones must be in it, so that a new project is not left out.
/// </summary>
internal static class CoverageCheck
{
    public static int Run(string root, ObrussaConfig config, string summaryPath, TextWriter output)
    {
        var results = Check(root, config, Path.GetFullPath(summaryPath, root));
        foreach (var r in results)
        {
            output.WriteLine(r.BranchCoverage is { } c
                ? string.Create(CultureInfo.InvariantCulture, $"{r.Name}: {c:0.#}% (threshold {r.Threshold:0.#}%: {(r.Passed ? "passed" : "FAILED")})")
                : $"{r.Name}: not measured (FAILED)");
        }
        return results.All(r => r.Passed) ? Cli.Passed : Cli.Failed;
    }

    public static List<CoverageResult> Check(string root, ObrussaConfig config, string summaryPath)
    {
        var measured = ReadBranchCoverage(summaryPath);
        var missing = config.ResolveProjects(root).Where(p => !measured.ContainsKey(p.Name))
            .Select(p => new CoverageResult(p.Name, null, p.BranchCoverage));
        var checkedResults = measured.Where(m => !config.IgnoreProjects.Contains(m.Key))
            .Select(m => new CoverageResult(m.Key, m.Value, config.Settings(m.Key).BranchCoverage));
        return missing.Concat(checkedResults).ToList();
    }

    private static Dictionary<string, double> ReadBranchCoverage(string summaryPath)
    {
        if (!File.Exists(summaryPath))
        {
            throw new CommandException($"File not found: {summaryPath}");
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(summaryPath));
            var result = new Dictionary<string, double>();
            foreach (var assembly in document.RootElement.GetProperty("coverage").GetProperty("assemblies").EnumerateArray())
            {
                // null when the assembly has no branches
                var coverage = assembly.GetProperty("branchcoverage");
                result[assembly.GetProperty("name").GetString()!] = coverage.ValueKind == JsonValueKind.Null ? 100 : coverage.GetDouble();
            }
            return result;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new CommandException($"Not a ReportGenerator JsonSummary: {summaryPath} ({e.Message})");
        }
    }
}

using System.Globalization;
using System.Text.Json;

namespace Obrussa;

internal sealed record MutationResult(string Name, string Report, int Killed, int Survived, int NoCoverage, int ConfigureAwait, int Static, double RawScore, IReadOnlyList<string> Survivors)
{
    /// <summary>(Killed + Timeout) / (Killed + Timeout + Survived + NoCoverage), without the excluded mutants.</summary>
    public double Score => Killed + Survived + NoCoverage == 0 ? 100 : 100.0 * Killed / (Killed + Survived + NoCoverage);
}

/// <summary>
/// Summarizes Stryker.NET JSON reports.
/// <list type="bullet">
/// <item>ConfigureAwait(false) -> true mutants are equivalent (no synchronization context in tests) and excluded.
/// Stryker's ignore-methods cannot do this: it also ignores every mutant inside the awaited call.</item>
/// <item>Mutants in a static context (static initializers) are excluded and survivors are marked "(static)":
/// Stryker cannot activate them, so verify those by applying the mutation by hand.
/// Code run only during a static initialization, or EF Core model building, has the same problem but is not flagged.</item>
/// </list>
/// The score before the exclusions (as Stryker computes it) is shown as well.
/// </summary>
internal static class MutationSummary
{
    public static int Run(string root, ObrussaConfig config, Options options, TextWriter output)
    {
        double? threshold = null;
        if (options.Single("threshold") is { } text)
        {
            threshold = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 100
                ? value
                : throw new CommandException($"Invalid threshold: {text}");
        }

        var failed = false;
        foreach (var input in options.Positional)
        {
            var result = Summarize(FindReport(Path.GetFullPath(input, root)));
            var th = threshold ?? config.Settings(result.Name).MutationScore;
            var passed = result.Score >= th;
            failed |= !passed;

            output.WriteLine($"== {result.Name} ({Path.GetRelativePath(root, result.Report).Replace('\\', '/')})");
            output.WriteLine($"Killed {result.Killed}, Survived {result.Survived}, NoCoverage {result.NoCoverage}; excluded: ConfigureAwait equivalents {result.ConfigureAwait}, static {result.Static}");
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Score: {result.Score:F1}% (before exclusions: {result.RawScore:F1}%), threshold {th:F1}%: {(passed ? "passed" : "FAILED")}"));
            foreach (var survivor in result.Survivors)
            {
                output.WriteLine($"  {survivor}");
            }
        }
        return failed ? Cli.Failed : Cli.Passed;
    }

    /// <summary>A report file, or the newest mutation-report.json under a directory (e.g. StrykerOutput).</summary>
    public static string FindReport(string input) =>
        File.Exists(input) ? input
        : (Directory.Exists(input)
            ? Directory.EnumerateFiles(input, "mutation-report.json", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null)
        ?? throw new CommandException($"No mutation-report.json found: {input}");

    public static MutationResult Summarize(string reportPath)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(reportPath));
            return Summarize(document.RootElement, reportPath);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new CommandException($"Not a Stryker.NET JSON report: {reportPath} ({e.Message})");
        }
    }

    private static MutationResult Summarize(JsonElement report, string reportPath)
    {
        var projectRoot = report.TryGetProperty("projectRoot", out var rootElement) ? rootElement.GetString() : null;
        // Stryker's projectRoot is the directory of the project under test; its name is the csproj name by convention
        var name = projectRoot is null ? Path.GetFileName(Path.GetDirectoryName(reportPath)) ?? reportPath : Path.GetFileName(projectRoot.TrimEnd('/', '\\'));

        int killed = 0, survived = 0, noCoverage = 0, configureAwait = 0, staticCount = 0, rawKilled = 0, rawTotal = 0;
        var survivors = new List<string>();
        foreach (var file in report.GetProperty("files").EnumerateObject())
        {
            var lines = file.Value.GetProperty("source").GetString()!.Split('\n');
            var path = (projectRoot is null ? file.Name : Path.GetRelativePath(projectRoot, file.Name)).Replace('\\', '/');
            foreach (var mutant in file.Value.GetProperty("mutants").EnumerateArray())
            {
                var status = mutant.GetProperty("status").GetString();
                if (status is not ("Killed" or "Timeout" or "Survived" or "NoCoverage"))
                {
                    continue;
                }

                var isKilled = status is "Killed" or "Timeout";
                rawTotal++;
                rawKilled += isKilled ? 1 : 0;

                var start = mutant.GetProperty("location").GetProperty("start");
                var end = mutant.GetProperty("location").GetProperty("end");
                var line = lines[start.GetProperty("line").GetInt32() - 1].TrimEnd('\r');
                if (IsConfigureAwaitEquivalent(mutant, line, start, end))
                {
                    configureAwait++;
                    continue;
                }

                var isStatic = mutant.TryGetProperty("static", out var staticElement) && staticElement.ValueKind == JsonValueKind.True;
                if (isStatic)
                {
                    staticCount++;
                }
                else if (isKilled)
                {
                    killed++;
                }
                else if (status == "Survived")
                {
                    survived++;
                }
                else
                {
                    noCoverage++;
                }

                if (!isKilled)
                {
                    var replacement = mutant.TryGetProperty("replacement", out var r) ? r.GetString() : "";
                    survivors.Add($"[{status}] {path}:{start.GetProperty("line").GetInt32()} {mutant.GetProperty("mutatorName").GetString()}"
                        + $"{(isStatic ? " (static)" : "")} -> '{Truncate(replacement, 50)}' | {Truncate(line.Trim(), 100)}");
                }
            }
        }

        var rawScore = rawTotal == 0 ? 100 : 100.0 * rawKilled / rawTotal;
        return new MutationResult(name, reportPath, killed, survived, noCoverage, configureAwait, staticCount, rawScore, survivors);
    }

    // The mutant replaces the "false" argument of ConfigureAwait(false) with "true"
    private static bool IsConfigureAwaitEquivalent(JsonElement mutant, string line, JsonElement start, JsonElement end)
    {
        if (mutant.GetProperty("mutatorName").GetString() != "Boolean mutation" || start.GetProperty("line").GetInt32() != end.GetProperty("line").GetInt32())
        {
            return false;
        }

        // columns are 1-based and the end is exclusive
        var from = start.GetProperty("column").GetInt32() - 1;
        var to = end.GetProperty("column").GetInt32() - 1;
        return from >= 0 && to <= line.Length && from <= to && line[from..to] == "false" && line[..from].TrimEnd().EndsWith("ConfigureAwait(", StringComparison.Ordinal);
    }

    private static string Truncate(string? text, int length) => text is null ? "" : text.Length <= length ? text : text[..length];
}

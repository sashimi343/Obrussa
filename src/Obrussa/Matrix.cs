using System.Text.Json;

namespace Obrussa;

/// <summary>Writes the resolved projects as a compact JSON array, e.g. for a GitHub Actions matrix.</summary>
internal static class Matrix
{
    public static int Run(string root, ObrussaConfig config, IReadOnlyList<string> names, TextWriter output)
    {
        var projects = config.ResolveProjects(root);
        var unknown = names.Where(n => projects.All(p => p.Name != n)).ToList();
        if (unknown.Count > 0)
        {
            throw new CommandException($"Unknown or ignored projects: {string.Join(", ", unknown)}");
        }

        output.WriteLine(JsonSerializer.Serialize(names.Count == 0 ? projects : projects.Where(p => names.Contains(p.Name)).ToList()));
        return Cli.Passed;
    }
}

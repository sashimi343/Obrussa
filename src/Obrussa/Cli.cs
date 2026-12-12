namespace Obrussa;

/// <summary>Invalid usage or input. Reported with exit code 2.</summary>
internal sealed class CommandException(string message) : Exception(message);

internal static class Cli
{
    public const int Passed = 0;
    public const int Failed = 1;
    public const int Invalid = 2;

    public const string Usage = """
        Usage: obrussa <command> [options]

        Commands
          check                       Static checks of the xUnit tests (no build needed)
          coverage <Summary.json>     Branch coverage per project (a ReportGenerator JsonSummary)
          mutation <report | dir>...  Mutation score per Stryker.NET JSON report
          matrix                      The projects and their test settings as JSON (e.g. for a CI matrix)

        Common options
          --root <dir>        Repository root (default: the current directory)
          --config <file>     Configuration (default: <root>/obrussa.json if it exists)

        check     --src <dir> --tests <dir> --diagnostic-id-pattern <regex>
                  --format <text | json>   (default: text)
        mutation  --threshold <0-100>   (default: the mutationScore of the project in the configuration)
        matrix    --project <name>      (repeatable; default: every project)

        Exit codes: 0 passed, 1 failed (findings or a score below its threshold), 2 invalid usage or input
        """;

    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        if (args.Count == 0 || args[0] is "-h" or "--help")
        {
            output.WriteLine(Usage);
            return args.Count == 0 ? Invalid : Passed;
        }

        try
        {
            var rest = args.Skip(1).ToList();
            return args[0] switch
            {
                "check" => Execute(rest, ["src", "tests", "diagnostic-id-pattern", "format"], 0, 0,
                    (root, config, options) => StaticCheck.Run(root, config, options, output)),
                "coverage" => Execute(rest, [], 1, 1,
                    (root, config, options) => CoverageCheck.Run(root, config, options.Positional[0], output)),
                "mutation" => Execute(rest, ["threshold"], 1, int.MaxValue,
                    (root, config, options) => MutationSummary.Run(root, config, options, output)),
                "matrix" => Execute(rest, ["project"], 0, 0,
                    (root, config, options) => Matrix.Run(root, config, options.All("project"), output)),
                _ => throw new CommandException($"Unknown command: {args[0]}"),
            };
        }
        catch (CommandException e)
        {
            error.WriteLine(e.Message);
            error.WriteLine("Run 'obrussa --help' for usage.");
            return Invalid;
        }
    }

    private static int Execute(List<string> args, string[] commandOptions, int minPositional, int maxPositional, Func<string, ObrussaConfig, Options, int> command)
    {
        var options = Options.Parse(args, ["root", "config", .. commandOptions]);
        if (options.Positional.Count < minPositional || options.Positional.Count > maxPositional)
        {
            throw new CommandException(options.Positional.Count < minPositional ? "Missing argument" : $"Unexpected argument: {options.Positional[maxPositional]}");
        }

        var root = Path.GetFullPath(options.Single("root") ?? Directory.GetCurrentDirectory());
        return command(root, ObrussaConfig.Load(options.Single("config"), root), options);
    }
}

/// <summary>"--name value" pairs and positional arguments.</summary>
internal sealed class Options
{
    private readonly Dictionary<string, List<string>> named = [];

    public List<string> Positional { get; } = [];

    public static Options Parse(IReadOnlyList<string> args, IReadOnlyCollection<string> allowed)
    {
        var options = new Options();
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                options.Positional.Add(args[i]);
                continue;
            }

            var name = args[i][2..];
            if (!allowed.Contains(name))
            {
                throw new CommandException($"Unknown option: {args[i]}");
            }
            if (i + 1 >= args.Count)
            {
                throw new CommandException($"Missing value for {args[i]}");
            }
            if (!options.named.TryGetValue(name, out var values))
            {
                options.named[name] = values = [];
            }
            values.Add(args[++i]);
        }
        return options;
    }

    public IReadOnlyList<string> All(string name) => named.TryGetValue(name, out var values) ? values : [];

    public string? Single(string name) => All(name) switch
    {
        [] => null,
        [var value] => value,
        _ => throw new CommandException($"--{name} is given more than once"),
    };
}

namespace Obrussa.Tests;

public sealed class CliTests
{
    private static (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        return (Cli.Run(args, output, error), output.ToString(), error.ToString());
    }

    [Fact]
    public void Shows_the_usage_for_help()
    {
        var (exitCode, output, _) = Run("--help");

        Assert.Equal(0, exitCode);
        Assert.StartsWith("Usage: obrussa", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Shows_the_usage_and_fails_without_a_command()
    {
        var (exitCode, output, _) = Run();

        Assert.Equal(2, exitCode);
        Assert.StartsWith("Usage: obrussa", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Unknown command: run", "run")]
    [InlineData("Unknown option: --threshold", "check", "--threshold", "1")]
    [InlineData("Missing value for --root", "check", "--root")]
    [InlineData("--root is given more than once", "check", "--root", "a", "--root", "b")]
    [InlineData("Unexpected argument: extra", "check", "extra")]
    [InlineData("Unknown format: xml (use text or json)", "check", "--format", "xml")]
    [InlineData("Unexpected argument: b", "coverage", "a", "b")]
    [InlineData("Missing argument", "coverage")]
    [InlineData("Missing argument", "mutation")]
    public void Rejects_invalid_usage_with_exit_code_2(string message, params string[] args)
    {
        var (exitCode, _, error) = Run(args);

        Assert.Equal(2, exitCode);
        Assert.Contains(message, error, StringComparison.Ordinal);
    }
}

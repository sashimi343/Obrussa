namespace Obrussa.Tests;

/// <summary>A repository in a temporary directory, deleted on dispose.</summary>
internal sealed class TempRepository : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("obrussa-").FullName;

    public TempRepository Write(string relativePath, string content)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return this;
    }

    public TempRepository Project(string relativePath) => Write(relativePath, "<Project Sdk=\"Microsoft.NET.Sdk\" />");

    public (int ExitCode, string Output, string Error) Run(string command, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = Cli.Run([command, "--root", Root, .. args], output, error);
        return (exitCode, output.ToString(), error.ToString());
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}

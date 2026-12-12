// Release helper used by the release workflows. Run from the repository root:
//   dotnet run scripts/Release.cs -- version              Print the version (VersionPrefix[-VersionSuffix] in Directory.Build.props)
//   dotnet run scripts/Release.cs -- prepare <version>    Set VersionPrefix / VersionSuffix in Directory.Build.props and the version of the plugin
//   dotnet run scripts/Release.cs -- check [--pr <dir>]   Check that the repository is ready to release its version
// Exit code 1 when the version is invalid or any check fails.
//
// check
//   - The version is a valid SemVer and greater than every v* tag on origin
//   - The version of the plugin (plugins/obrussa/.claude-plugin/plugin.json) is the same
//   - --pr <dir>: the v<version> tag does not exist, and no package in <dir> (*.nupkg) has the version on nuget.org.
//     Not checked when publishing, so that a partially failed publish can be re-run.
#:property PublishAot=false
#:property TreatWarningsAsErrors=false
#:property EnableNETAnalyzers=false

using System.Diagnostics;
using System.Text.RegularExpressions;

const string PropsPath = "Directory.Build.props";
const string PluginPath = "plugins/obrussa/.claude-plugin/plugin.json";
// Replaced as text to keep the formatting of plugin.json. Its only "version" is the top-level one
const string PluginVersionPattern = "(\"version\"\\s*:\\s*\")([^\"]*)(\")";

switch (args)
{
    case ["version"]:
        Console.WriteLine(ReadVersion());
        return 0;
    case ["prepare", var v]:
        return Prepare(v);
    case ["check"]:
        return Check(null);
    case ["check", "--pr", var dir]:
        return Check(dir);
    default:
        Console.Error.WriteLine("Usage: version | prepare <version> | check [--pr <nupkg dir>]");
        return 1;
}

int Prepare(string version)
{
    if (SemVer.Parse(version) is not { } semVer) return Fail($"Not a valid SemVer: {version}");
    if (ValidateAgainstTags(semVer) is { } error) return Fail(error);

    var dash = version.IndexOf('-');
    var (prefix, suffix) = dash < 0 ? (version, null) : (version[..dash], version[(dash + 1)..]);
    var text = File.ReadAllText(PropsPath);
    var nl = text.Contains("\r\n") ? "\r\n" : "\n";
    var updated = Regex.Replace(text, @"[ \t]*<VersionSuffix>[^<]*</VersionSuffix>\r?\n", "");
    updated = Regex.Replace(updated, @"([ \t]*)<VersionPrefix>[^<]*</VersionPrefix>", m =>
        $"{m.Groups[1].Value}<VersionPrefix>{prefix}</VersionPrefix>"
        + (suffix is null ? "" : $"{nl}{m.Groups[1].Value}<VersionSuffix>{suffix}</VersionSuffix>"));
    if (updated != text) File.WriteAllText(PropsPath, updated);

    var plugin = File.ReadAllText(PluginPath);
    if (!Regex.IsMatch(plugin, PluginVersionPattern)) return Fail($"No version in {PluginPath}");
    var updatedPlugin = Regex.Replace(plugin, PluginVersionPattern, m => $"{m.Groups[1].Value}{version}{m.Groups[3].Value}");
    if (updatedPlugin != plugin) File.WriteAllText(PluginPath, updatedPlugin);
    return 0;
}

int Check(string? nupkgDir)
{
    var errors = new List<string>();
    var version = ReadVersion();
    if (SemVer.Parse(version) is not { } semVer) return Fail($"Not a valid SemVer: {version}");
    if (ValidateAgainstTags(semVer, allowExistingTag: nupkgDir is null) is { } tagError) errors.Add(tagError);
    var pluginVersion = Regex.Match(File.ReadAllText(PluginPath), PluginVersionPattern).Groups[2].Value;
    if (pluginVersion != version) errors.Add($"The version in {PluginPath} is '{pluginVersion}', not {version}");

    if (nupkgDir is not null)
    {
        using var http = new HttpClient();
        var suffix = $".{version}.nupkg";
        var ids = Directory.GetFiles(nupkgDir, "*.nupkg").Select(Path.GetFileName).Where(f => f!.EndsWith(suffix)).Select(f => f![..^suffix.Length]).ToList();
        if (ids.Count == 0) errors.Add($"No *{suffix} in {nupkgDir}");
        foreach (var id in ids)
        {
            using var response = http.GetAsync($"https://api.nuget.org/v3-flatcontainer/{id.ToLowerInvariant()}/index.json").Result;
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) continue;
            response.EnsureSuccessStatusCode();
            if (response.Content.ReadAsStringAsync().Result.Contains($"\"{version.ToLowerInvariant()}\""))
                errors.Add($"{id} {version} is already on nuget.org");
        }
    }

    errors.ForEach(e => Console.Error.WriteLine($"error: {e}"));
    return errors.Count == 0 ? 0 : 1;
}

string ReadVersion()
{
    var text = File.ReadAllText(PropsPath);
    var prefix = Regex.Match(text, "<VersionPrefix>([^<]*)</VersionPrefix>").Groups[1].Value;
    var suffix = Regex.Match(text, "<VersionSuffix>([^<]*)</VersionSuffix>").Groups[1].Value;
    return suffix.Length == 0 ? prefix : $"{prefix}-{suffix}";
}

// ponytail: the version must be greater than every tag, so an older line (e.g. 0.4.1 after 0.5.0-preview.1) cannot be released.
// Compare within the release line once maintenance branches exist.
string? ValidateAgainstTags(SemVer version, bool allowExistingTag = false)
{
    var tags = Git("ls-remote", "--tags", "--refs", "origin", "refs/tags/v*")
        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(l => l[(l.LastIndexOf("refs/tags/v") + "refs/tags/v".Length)..].Trim())
        .ToList();
    if (allowExistingTag) tags.Remove(version.ToString());
    if (tags.Contains(version.ToString())) return $"Tag v{version} already exists";
    var latest = tags.Select(SemVer.Parse).OfType<SemVer>().Max();
    return latest is not null && version.CompareTo(latest) <= 0 ? $"{version} is not greater than the latest tag v{latest}" : null;
}

static string Git(params string[] arguments)
{
    var psi = new ProcessStartInfo("git", arguments) { RedirectStandardOutput = true };
    using var process = Process.Start(psi)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} exited with {process.ExitCode}");
    return output;
}

static int Fail(string message)
{
    Console.Error.WriteLine($"error: {message}");
    return 1;
}

// SemVer 2.0.0 without build metadata (NuGet ignores it).
// Numbers are kept as strings, so that any number of digits is compared correctly.
sealed record SemVer(string[] Core, string[] Prerelease) : IComparable<SemVer>
{
    // [0-9] and \z: \d matches any Unicode digit and $ allows a trailing newline
    static readonly Regex Pattern = new(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*))*))?\z");

    public bool IsPrerelease => Prerelease.Length > 0;

    public static SemVer? Parse(string text) =>
        Pattern.Match(text) is { Success: true } m
            ? new([m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value], m.Groups[4].Success ? m.Groups[4].Value.Split('.') : [])
            : null;

    public int CompareTo(SemVer? other)
    {
        if (other is null) return 1;
        for (var i = 0; i < Core.Length; i++)
            if (CompareNumbers(Core[i], other.Core[i]) is var c and not 0) return c;
        if (IsPrerelease != other.IsPrerelease) return IsPrerelease ? -1 : 1;
        for (var i = 0; i < Math.Min(Prerelease.Length, other.Prerelease.Length); i++)
        {
            var (a, b) = (Prerelease[i], other.Prerelease[i]);
            var (aNum, bNum) = (a.All(char.IsAsciiDigit), b.All(char.IsAsciiDigit));
            var c = aNum && bNum ? CompareNumbers(a, b) : aNum ? -1 : bNum ? 1 : string.CompareOrdinal(a, b);
            if (c != 0) return c;
        }
        return Prerelease.Length.CompareTo(other.Prerelease.Length);
    }

    // The pattern rejects leading zeros, so a longer number is greater
    static int CompareNumbers(string a, string b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);

    public override string ToString() => string.Join('.', Core) + (IsPrerelease ? "-" + string.Join('.', Prerelease) : "");
}

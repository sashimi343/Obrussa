using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Obrussa;

/// <param name="File">Relative to the root, with forward slashes.</param>
internal sealed record Finding(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("message")] string What);

internal static partial class SourceFiles
{
    public static bool IsBuildOutput(string path) => BuildOutput().IsMatch(path);

    public static List<SyntaxNode> Parse(string dir) =>
        Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !IsBuildOutput(p))
            .Order(StringComparer.Ordinal)
            .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), path: p).GetRoot())
            .ToList();

    [GeneratedRegex(@"[\\/](bin|obj)[\\/]")]
    private static partial Regex BuildOutput();
}

/// <summary>
/// Static checks of xUnit tests on syntax trees. Every check is a heuristic on names, not on symbols.
/// <list type="bullet">
/// <item>NoAssertion: a test that reaches no assertion (directly or via helpers in the same file)</item>
/// <item>FixedDelay: Thread.Sleep / Task.Delay in test code</item>
/// <item>ConditionalLogic: if / for / foreach / while / do / switch in a test body (lambdas and local functions excluded)</item>
/// <item>Skipped: a test with Skip = ...</item>
/// <item>TautologicalAssertion: an assertion on a value from a mock (Moq / NSubstitute / FakeItEasy) that reaches
/// no code under test, i.e. it only checks what the mock was set up to return</item>
/// <item>DiagnosticUntested: a diagnostic ID of a DiagnosticAnalyzer that no test of that analyzer references</item>
/// <item>NoDiagnosticCaseUntested: a DiagnosticAnalyzer without a test that references no diagnostic ID</item>
/// <item>CodeFixUntested: a CodeFixProvider whose name no test references</item>
/// <item>PublicTypeUntested: a public top-level type in src that no test references by name
/// (static classes / interfaces: by a method or property name; abstract bases with a derived type in src are skipped)</item>
/// <item>ExclusionWithoutReason: a "Stryker disable" comment or an [ExcludeFromCodeCoverage] in src that does not say why</item>
/// </list>
/// Findings can be suppressed with comments; see <see cref="Suppressions"/>. Whole checks can be disabled in obrussa.json.
/// </summary>
internal static partial class StaticCheck
{
    public static int Run(string root, ObrussaConfig config, Options options, TextWriter output)
    {
        var src = options.Single("src") is { } s ? Path.GetFullPath(s, root) : config.SrcPath(root);
        var tests = options.Single("tests") is { } t ? Path.GetFullPath(t, root) : config.TestsPath(root);
        var patternText = options.Single("diagnostic-id-pattern") ?? config.DiagnosticIdPattern;
        var format = options.Single("format") ?? "text";
        if (format is not ("text" or "json"))
        {
            throw new CommandException($"Unknown format: {format} (use text or json)");
        }
        foreach (var dir in new[] { src, tests })
        {
            if (!Directory.Exists(dir))
            {
                throw new CommandException($"Directory not found: {dir} (use --src / --tests or {ObrussaConfig.FileName})");
            }
        }

        Regex pattern;
        try
        {
            pattern = new Regex(patternText, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException e)
        {
            throw new CommandException($"Invalid diagnostic ID pattern: {e.Message}");
        }

        var byProject = new SortedDictionary<string, IReadOnlyList<string>>(
            config.Projects.Where(p => p.Value.DisabledChecks.Count > 0).ToDictionary(p => p.Key, p => p.Value.DisabledChecks), StringComparer.Ordinal);
        var (findings, testCount, suppressed, coverageExclusions) = Analyze(root, src, tests, pattern, DisabledFor(config, byProject, src, tests));
        var groups = findings.GroupBy(f => f.Kind).ToList();
        if (format == "json")
        {
            output.WriteLine(JsonSerializer.Serialize(new { testMethods = testCount, suppressed, coverageExclusions, disabled = config.DisabledChecks, disabledByProject = byProject, findings = groups.SelectMany(g => g) }));
            return findings.Count == 0 ? Cli.Passed : Cli.Failed;
        }

        foreach (var group in groups)
        {
            output.WriteLine($"## {group.Key} ({group.Count()})");
            foreach (var finding in group)
            {
                output.WriteLine($"  {finding.File}:{finding.Line}  {finding.What}");
            }
        }
        var disabledList = byProject.Select(p => $"{p.Key}: {string.Join(", ", p.Value)}").Prepend(string.Join(", ", config.DisabledChecks)).Where(d => d.Length > 0).ToList();
        var disabled = disabledList.Count > 0 ? $", disabled: {string.Join("; ", disabledList)}" : "";
        output.WriteLine($"Test methods: {testCount}, findings: {findings.Count}, suppressed: {suppressed}{(coverageExclusions > 0 ? $", coverage exclusions: {coverageExclusions}" : "")}{disabled}");
        return findings.Count == 0 ? Cli.Passed : Cli.Failed;
    }

    /// <summary>
    /// Whether a check is disabled for a file (a full path): globally, or by projects.*.disabledChecks of the project it belongs to.
    /// A file in src belongs to the csproj in its nearest directory. A file in tests belongs to the projects whose test directory
    /// contains it, and is disabled only when all of them disable the check (a shared test directory must not hide findings).
    /// </summary>
    private static Func<string, string, bool> DisabledFor(ObrussaConfig config, IReadOnlyDictionary<string, IReadOnlyList<string>> byProject, string srcDir, string testsDir)
    {
        if (byProject.Count == 0)
        {
            return (kind, _) => config.DisabledChecks.Contains(kind);
        }

        var projects = Directory.EnumerateFiles(srcDir, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !SourceFiles.IsBuildOutput(p))
            .Select(p => (Name: Path.GetFileNameWithoutExtension(p), Dir: Path.GetDirectoryName(p)!))
            .ToList();
        var unknown = byProject.Keys.Where(n => projects.All(p => p.Name != n)).ToList();
        if (unknown.Count > 0)
        {
            throw new CommandException($"Projects with disabledChecks in {ObrussaConfig.FileName} not found under {srcDir}: {string.Join(", ", unknown)}");
        }
        var testDirs = projects.Select(p => (p.Name, Dir: Path.GetFullPath(config.TestDirName(p.Name), testsDir))).ToList();

        static bool Contains(string dir, string file)
        {
            var relative = Path.GetRelativePath(dir, file);
            return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative);
        }
        bool DisabledIn(string name, string kind) => byProject.TryGetValue(name, out var checks) && checks.Contains(kind);

        return (kind, file) =>
        {
            if (config.DisabledChecks.Contains(kind))
            {
                return true;
            }
            if (SrcKinds.Contains(kind))
            {
                var owner = projects.Where(p => Contains(p.Dir, file)).OrderByDescending(p => p.Dir.Length).Select(p => p.Name).FirstOrDefault();
                return owner is not null && DisabledIn(owner, kind);
            }
            var owners = testDirs.Where(t => Contains(t.Dir, file)).ToList();
            return owners.Count > 0 && owners.All(o => DisabledIn(o.Name, kind));
        };
    }

    public static (List<Finding> Findings, int TestCount, int Suppressed, int CoverageExclusions) Analyze(string root, string srcDir, string testsDir, Regex diagnosticId, Func<string, string, bool> isDisabled)
    {
        var tests = SourceFiles.Parse(testsDir);
        var sources = SourceFiles.Parse(srcDir);
        var findings = new List<Finding>();
        // a file is in both lists when the tests directory is inside the src directory
        var suppressions = tests.Concat(sources).DistinctBy(r => r.SyntaxTree.FilePath).ToDictionary(r => r.SyntaxTree.FilePath, r => Suppressions(root, r));
        var suppressed = 0;

        void Add(string kind, SyntaxNode n, string what) => AddAt(kind, n.GetLocation(), n.GetLocation(), what);

        // code: the code that the finding is about, for "disable once" (a finding on a comment is not on a line of code)
        void AddAt(string kind, Location location, Location code, string what)
        {
            var tree = location.SourceTree!;
            if (isDisabled(kind, tree.FilePath))
            {
                return;
            }

            var line = location.GetLineSpan().StartLinePosition.Line + 1;
            var codeLine = code.GetLineSpan().StartLinePosition.Line + 1;
            if (suppressions[tree.FilePath].Any(s => (s.Kind == kind || s.Kind == "all") && (s.From <= line && line <= s.To || s.From == codeLine && s.To == codeLine)))
            {
                suppressed++;
                return;
            }
            findings.Add(new(kind, Relative(root, tree), line, what));
        }

        // ---- per test method ----
        foreach (var fileRoot in tests)
        {
            var methods = fileRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();

            // helper methods (by name) that reach an assertion, resolved to a fixed point within the file
            var asserting = new HashSet<string>();
            for (var changed = true; changed;)
            {
                changed = false;
                foreach (var m in methods.Where(m => !asserting.Contains(m.Identifier.Text)))
                {
                    if (m.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => IsAssertion(i) || InvokedName(i) is { } n && asserting.Contains(n)))
                    {
                        changed = asserting.Add(m.Identifier.Text) || changed;
                    }
                }
            }

            foreach (var m in methods.Where(IsTest))
            {
                var name = $"{(m.Parent as TypeDeclarationSyntax)?.Identifier.Text}.{m.Identifier.Text}";
                if (!asserting.Contains(m.Identifier.Text))
                {
                    Add("NoAssertion", m, name);
                }

                // statements inside lambdas / local functions (e.g. fake handlers) are not the test's own logic
                var body = (SyntaxNode?)m.Body ?? m.ExpressionBody;
                foreach (var s in body?.DescendantNodes(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                    .Where(n => n is IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax) ?? [])
                {
                    Add("ConditionalLogic", s, $"{name}: {s.Kind()}");
                }

                if (m.AttributeLists.SelectMany(a => a.Attributes).SelectMany(a => a.ArgumentList?.Arguments ?? default).Any(a => a.NameEquals?.Name.Identifier.Text == "Skip"))
                {
                    Add("Skipped", m, name);
                }

                foreach (var a in TautologicalAssertions(m))
                {
                    Add("TautologicalAssertion", a, $"{name}: {string.Join(' ', a.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");
                }
            }

            foreach (var i in fileRoot.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var s = i.Expression.ToString();
                if (s.EndsWith("Thread.Sleep", StringComparison.Ordinal) || s.EndsWith("Task.Delay", StringComparison.Ordinal))
                {
                    Add("FixedDelay", i, s);
                }
            }
        }

        // ---- Roslyn analyzers / code fixes (nothing to do when src has none) ----
        var testMethods = tests.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(IsTest).Select(m => (Root: t, Method: m))).ToList();
        bool MentionsDiagnostic(SyntaxNode n) => n.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id => diagnosticId.IsMatch(id.Identifier.Text));

        foreach (var analyzer in sources.SelectMany(s => s.DescendantNodes().OfType<ClassDeclarationSyntax>()).Where(c => Derives(c, "DiagnosticAnalyzer")))
        {
            var name = analyzer.Identifier.Text;
            var ids = analyzer.DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text).Where(t => diagnosticId.IsMatch(t)).Distinct().Order(StringComparer.Ordinal);
            // test files that verify this analyzer: a generic *Verifier<...Analyzer...> (Roslyn testing pattern)
            var mine = testMethods.Where(t => t.Root.DescendantNodes().OfType<GenericNameSyntax>()
                .Any(g => g.Identifier.Text.EndsWith("Verifier", StringComparison.Ordinal) && g.TypeArgumentList.Arguments.Any(a => a.ToString().EndsWith(name, StringComparison.Ordinal)))).ToList();

            foreach (var id in ids)
            {
                if (!mine.Any(t => t.Method.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.Text == id)))
                {
                    Add("DiagnosticUntested", analyzer, $"{name}: {id}");
                }
            }
            if (!mine.Any(t => !MentionsDiagnostic(t.Method)))
            {
                Add("NoDiagnosticCaseUntested", analyzer, name);
            }
        }

        var testIdentifiers = tests.SelectMany(t => t.DescendantNodes().OfType<SimpleNameSyntax>()).Select(n => n.Identifier.Text).ToHashSet();
        foreach (var fix in sources.SelectMany(s => s.DescendantNodes().OfType<ClassDeclarationSyntax>()).Where(c => Derives(c, "CodeFixProvider")))
        {
            if (!testIdentifiers.Contains(fix.Identifier.Text))
            {
                Add("CodeFixUntested", fix, fix.Identifier.Text);
            }
        }

        // ---- public types (analyzers / code fixes are covered above) ----
        var srcTypes = sources.SelectMany(s => s.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()).ToList();
        // names used as a base type in src: abstract bases are tested through their derived types
        var srcBaseNames = srcTypes.SelectMany(t => t.BaseList?.Types ?? default)
            .Select(b => b.Type is GenericNameSyntax g ? g.Identifier.Text : b.Type.ToString().Split('.')[^1]).ToHashSet();
        foreach (var type in srcTypes)
        {
            if (type.Parent is BaseTypeDeclarationSyntax || !type.Modifiers.Any(SyntaxKind.PublicKeyword)
                || type.Modifiers.Any(SyntaxKind.AbstractKeyword) && srcBaseNames.Contains(type.Identifier.Text)
                || type is ClassDeclarationSyntax c && (Derives(c, "DiagnosticAnalyzer") || Derives(c, "CodeFixProvider")))
            {
                continue;
            }

            var name = type.Identifier.Text;
            // static classes (extension methods) and interfaces are used through their members, not their names
            var members = type is InterfaceDeclarationSyntax || type.Modifiers.Any(SyntaxKind.StaticKeyword)
                ? type.DescendantNodes().OfType<MemberDeclarationSyntax>().Select(m => m switch
                {
                    MethodDeclarationSyntax x => x.Identifier.Text,
                    PropertyDeclarationSyntax x => x.Identifier.Text,
                    _ => null,
                }).OfType<string>()
                : [];
            if (!testIdentifiers.Contains(name) && !members.Any(testIdentifiers.Contains)
                && !(name.EndsWith("Attribute", StringComparison.Ordinal) && testIdentifiers.Contains(name[..^"Attribute".Length])))
            {
                Add("PublicTypeUntested", type, name);
            }
        }

        // ---- exclusions from the measurements (not in the tests, when their directory is inside src) ----
        var testPaths = tests.Select(t => t.SyntaxTree.FilePath).ToHashSet();
        var coverageExclusions = 0;
        foreach (var source in sources.Where(s => !testPaths.Contains(s.SyntaxTree.FilePath)))
        {
            foreach (var comment in source.DescendantTrivia()
                .Where(t => (t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia)) && StrykerDisableWithoutReason().IsMatch(t.ToString())))
            {
                AddAt("ExclusionWithoutReason", comment.GetLocation(), comment.Token.GetLocation(), comment.ToString());
            }
            foreach (var attribute in source.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => a.Name.GetLastToken().ValueText is "ExcludeFromCodeCoverage" or "ExcludeFromCodeCoverageAttribute"))
            {
                coverageExclusions++;
                if (!HasJustification(attribute) && !HasJustificationInOtherBranch(source, attribute))
                {
                    Add("ExclusionWithoutReason", attribute, $"[{attribute}]");
                }
            }
        }

        return (findings, testMethods.Count, suppressed, coverageExclusions);
    }

    // a constant is taken as a reason; only an empty or null literal is not
    private static bool HasJustification(AttributeSyntax attribute) =>
        attribute.ArgumentList?.Arguments.FirstOrDefault(a => a.NameEquals?.Name.Identifier.ValueText == "Justification")?.Expression is { } value
        && !(value is LiteralExpressionSyntax literal && string.IsNullOrWhiteSpace(literal.Token.Value as string));

    // #if NET5_0_OR_GREATER with Justification, #else (or #if !NET5_0_OR_GREATER) without it: no symbol is defined here, so the
    // branch with it is disabled text, in another branch of the same #if or next to the attributes of the same declaration.
    // Its ExcludeFromCodeCoverage is not compared with the declaration, so one for another declaration in the same #if counts too
    private static bool HasJustificationInOtherBranch(SyntaxNode file, AttributeSyntax attribute)
    {
        var span = attribute.Parent!.Span;
        var branches = file.DescendantNodes(descendIntoTrivia: true).OfType<IfDirectiveTriviaSyntax>()
            .Select(d => d.GetRelatedDirectives())
            .Select(d => TextSpan.FromBounds(d[0].SpanStart, d[^1].Span.End))
            .Where(b => b.OverlapsWith(span)).ToList();
        var declaration = attribute.Parent.Parent!;
        var afterAttributes = declaration.ChildNodes().OfType<AttributeListSyntax>().Last().GetLastToken().GetNextToken(includeZeroWidth: true);
        branches.Add(TextSpan.FromBounds(declaration.FullSpan.Start, afterAttributes.SpanStart));
        return file.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.DisabledTextTrivia)
            && (branches.Any(b => b.Contains(t.Span)) && JustifiedExclusion().IsMatch(t.ToString())
                || span.Contains(t.Span) && t.ToString().Contains("Justification", StringComparison.Ordinal)));
    }

    // with the same condition on the value as HasJustification
    [GeneratedRegex(@"\bExcludeFromCodeCoverage(?:Attribute)?\s*\(\s*@?Justification\s*=(?!\s*(?:@?""\s*""|null)\s*\))")]
    private static partial Regex JustifiedExclusion();

    // "// Stryker disable [once] <mutators>" or the same in /* */, without ": <reason>".
    // Like Stryker, in any case; it ignores a comment of several lines
    [GeneratedRegex(@"^(?://|/\*)\s*Stryker\s+disable\b[^:\r\n]*(?::\s*)?(?:\*/)?$", RegexOptions.IgnoreCase)]
    private static partial Regex StrykerDisableWithoutReason();

    private static string Relative(string root, SyntaxTree tree) => Path.GetRelativePath(root, tree.FilePath).Replace('\\', '/');

    public static readonly string[] Kinds =
        ["NoAssertion", "FixedDelay", "ConditionalLogic", "Skipped", "TautologicalAssertion", "DiagnosticUntested", "NoDiagnosticCaseUntested", "CodeFixUntested", "PublicTypeUntested", "ExclusionWithoutReason"];

    /// <summary>Checks reported in files under src (the others are reported in files under tests).</summary>
    private static readonly string[] SrcKinds = ["DiagnosticUntested", "NoDiagnosticCaseUntested", "CodeFixUntested", "PublicTypeUntested", "ExclusionWithoutReason"];

    /// <summary>
    /// Line ranges suppressed by comments, in the style of Stryker.NET:
    /// <c>// obrussa disable [once] &lt;kinds|all&gt; : &lt;reason&gt;</c> and <c>// obrussa restore &lt;kinds|all&gt;</c>.
    /// disable lasts until restore or the end of the file; disable once covers the line of the code it precedes,
    /// or its own line when it trails code. A malformed comment, an unknown kind or a missing reason is invalid input.
    /// </summary>
    private static List<(string Kind, int From, int To)> Suppressions(string root, SyntaxNode file)
    {
        var result = new List<(string Kind, int From, int To)>();
        var open = new Dictionary<string, int>();
        static int Line(Location l) => l.GetLineSpan().StartLinePosition.Line + 1;
        foreach (var comment in file.DescendantTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)))
        {
            var text = comment.ToString();
            if (!DirectivePrefix().IsMatch(text))
            {
                continue;
            }

            var line = Line(comment.GetLocation());
            var where = $"{Relative(root, file.SyntaxTree)}:{line}";
            var m = Directive().Match(text);
            if (!m.Success)
            {
                throw new CommandException($"Invalid suppression (// obrussa disable [once] <kinds|all> : <reason> or // obrussa restore <kinds|all>): {where}");
            }
            var restore = m.Groups["action"].Value == "restore";
            if (!restore && !m.Groups["reason"].Success)
            {
                throw new CommandException($"Suppression without a reason (// obrussa disable <kinds> : <reason>): {where}");
            }
            var kinds = m.Groups["kinds"].Value.Split(',', StringSplitOptions.TrimEntries);
            if (kinds.FirstOrDefault(k => k != "all" && !Kinds.Contains(k)) is { } unknown)
            {
                throw new CommandException($"Unknown check '{unknown}' in suppression: {where}");
            }

            foreach (var kind in kinds)
            {
                if (restore)
                {
                    foreach (var k in kind == "all" ? open.Keys.ToList() : [kind])
                    {
                        if (open.Remove(k, out var from))
                        {
                            result.Add((k, from, line));
                        }
                    }
                }
                else if (m.Groups["once"].Success)
                {
                    // the token owning the comment: the next token for a leading comment, the previous one for a trailing comment
                    var target = Line(comment.Token.GetLocation());
                    result.Add((kind, target, target));
                }
                else
                {
                    open.TryAdd(kind, line);
                }
            }
        }
        result.AddRange(open.Select(o => (o.Key, o.Value, int.MaxValue)));
        return result;
    }

    [GeneratedRegex(@"^//\s*obrussa\b")]
    private static partial Regex DirectivePrefix();

    [GeneratedRegex(@"^//\s*obrussa\s+(?:(?<action>disable)(?<once>\s+once)?|(?<action>restore))\s+(?<kinds>[^:]+?)\s*(?::\s*(?<reason>.*\S))?\s*$")]
    private static partial Regex Directive();

    // [Fact], [Theory] and derived attributes such as [StaFact] / [SkippableTheory]
    private static bool IsTest(MethodDeclarationSyntax m) =>
        m.AttributeLists.SelectMany(a => a.Attributes).Select(a => a.Name.ToString().Split('.')[^1])
            .Any(n => n.EndsWith("Fact", StringComparison.Ordinal) || n.EndsWith("Theory", StringComparison.Ordinal)
                || n.EndsWith("FactAttribute", StringComparison.Ordinal) || n.EndsWith("TheoryAttribute", StringComparison.Ordinal));

    private static string? InvokedName(InvocationExpressionSyntax i) => i.Expression switch
    {
        MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
        IdentifierNameSyntax id => id.Identifier.Text,
        GenericNameSyntax g => g.Identifier.Text,
        _ => null,
    };

    // xUnit Assert / *Assert helpers, Verify* (Moq, Roslyn analyzer testing, snapshot), RunAsync (Roslyn testing),
    // Should* (FluentAssertions / Shouldly), Received* (NSubstitute)
    private static bool IsAssertion(InvocationExpressionSyntax i) =>
        i.Expression is MemberAccessExpressionSyntax { Expression: var receiver } && receiver.ToString().EndsWith("Assert", StringComparison.Ordinal)
        || InvokedName(i) is { } n && (n.StartsWith("Verify", StringComparison.Ordinal) || n.StartsWith("Assert", StringComparison.Ordinal)
            || n.StartsWith("Should", StringComparison.Ordinal) || n.StartsWith("Received", StringComparison.Ordinal) || n == "RunAsync");

    // Assertions whose values come only from mocks (and constants), where those mocks reach nothing but the mocking API
    // and assertions: no code under test runs between the setup and the assertion.
    // Mocks: locals of the test and fields / properties of its class; aliases are followed through simple assignments
    // in statement order, and each assertion is judged with the aliases at its position.
    private static List<InvocationExpressionSyntax> TautologicalAssertions(MethodDeclarationSyntax test)
    {
        var members = (test.Parent as TypeDeclarationSyntax)?.Members ?? default;
        // the test and the members that run for it: constructors, initializers and helpers, but not other tests
        var scopes = members.Where(m => m is not MethodDeclarationSyntax x || !IsTest(x)).Append(test).Distinct().ToList();

        // Moq mocks with CallBase run the real code of unconfigured members
        var callBase = scopes.SelectMany(s => s.DescendantNodes().OfType<AssignmentExpressionSyntax>())
            .Select(a => a.Left is MemberAccessExpressionSyntax { Name.Identifier.Text: "CallBase" } ma ? Root(ma.Expression) : null)
            .OfType<string>().ToHashSet();
        bool IsMock(string name, ExpressionSyntax? value, TypeSyntax? type) =>
            (IsMockType(type) || IsMockCreation(value)) && !callBase.Contains(name)
            && !(value is BaseObjectCreationExpressionSyntax { Initializer: { } init }
                && init.Expressions.Any(e => e is AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.Text: "CallBase" } }));

        var fieldSource = new Dictionary<string, string[]>();
        var fieldReal = new HashSet<string>(); // fields whose values may come from code under test
        foreach (var member in members)
        {
            switch (member)
            {
                case FieldDeclarationSyntax f when !f.Modifiers.Any(SyntaxKind.ConstKeyword):
                    foreach (var v in f.Declaration.Variables)
                    {
                        Field(v.Identifier.Text, IsMock(v.Identifier.Text, v.Initializer?.Value, f.Declaration.Type));
                    }
                    break;
                case PropertyDeclarationSyntax p:
                    Field(p.Identifier.Text, IsMock(p.Identifier.Text, p.Initializer?.Value, p.Type));
                    break;
                case ConstructorDeclarationSyntax c:
                    // only the field itself (repo = ... / this.repo = ...), not a member of another field (sut.Repo = ...)
                    foreach (var a in c.DescendantNodes().OfType<AssignmentExpressionSyntax>())
                    {
                        if (AssignedName(a.Left) is { } n && IsMock(n, a.Right, null))
                        {
                            Field(n, true);
                        }
                    }
                    break;
            }
        }
        void Field(string name, bool mock)
        {
            if (mock)
            {
                fieldSource[name] = [name];
                fieldReal.Remove(name);
            }
            else if (!fieldSource.ContainsKey(name))
            {
                fieldReal.Add(name);
            }
        }

        // the state at the current position of Walk: mock or alias name -> the mocks its value comes from, and names whose
        // values may come from code under test. A field mock is identified by its name, a mock created in a member by its
        // name and position, so that same-named locals of different members never meet (a field mock reassigned in a
        // constructor keeps its name in ever). Walk returns every alias the
        // scope ever had, for the escape scan
        var source = fieldSource;
        var real = fieldReal;
        Dictionary<string, string[]> Walk(SyntaxNode scope, Action<InvocationExpressionSyntax>? visit)
        {
            source = new(fieldSource);
            real = new(fieldReal);
            var ever = new Dictionary<string, string[]>(fieldSource);
            // parameters (theory data, helper arguments) may come from code under test
            real.UnionWith((scope as BaseMethodDeclarationSyntax)?.ParameterList.Parameters.Select(p => p.Identifier.Text) ?? []);
            foreach (var node in scope.DescendantNodes())
            {
                var (name, value, type) = node switch
                {
                    VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax d } v => (v.Identifier.Text, v.Initializer?.Value, d.Type),
                    AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Parent: not InitializerExpressionSyntax } a
                        => (AssignedName(a.Left), a.Right, null),
                    _ => (null, null, null),
                };
                if (name is not null)
                {
                    // the value is judged with the state before the assignment
                    var isMock = IsMock(name, value, type);
                    var isReal = !isMock && value is not null && IsReal(value);
                    string[] mocks = isMock ? [$"{name}@{node.SpanStart}"] : isReal || value is null ? [] : MocksIn(value);
                    source.Remove(name);
                    real.Remove(name);
                    if (mocks.Length > 0)
                    {
                        source[name] = mocks;
                        ever[name] = [.. mocks.Union(ever.GetValueOrDefault(name) ?? [])];
                    }
                    else if (isReal)
                    {
                        real.Add(name);
                    }
                }
                if (visit is not null && node is InvocationExpressionSyntax i)
                {
                    visit(i);
                }
            }
            return ever;
        }

        var escaped = new HashSet<string>();
        foreach (var scope in scopes)
        {
            var ever = Walk(scope, null);
            foreach (var id in scope.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (ever.TryGetValue(id.Identifier.Text, out var m) && IsRootName(id) && Escapes(id, ever))
                {
                    escaped.UnionWith(m);
                }
            }
        }

        var result = new List<InvocationExpressionSyntax>();
        Walk(test, assertion =>
        {
            if (!IsAssertion(assertion) || IsInteractionCheck(assertion))
            {
                return;
            }

            var top = assertion;
            var values = assertion.ArgumentList.Arguments.Select(a => a.Expression).ToList();
            // Should* (FluentAssertions / Shouldly): the receiver is the actual value; chained calls carry the expected ones
            if (assertion.Expression is MemberAccessExpressionSyntax { Expression: var receiver } && !receiver.ToString().EndsWith("Assert", StringComparison.Ordinal))
            {
                values.Add(receiver);
                while (top.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax outer })
                {
                    top = outer;
                    values.AddRange(outer.ArgumentList.Arguments.Select(a => a.Expression));
                }
            }

            var mocks = values.SelectMany(MocksIn).ToList();
            if (mocks.Count > 0 && !mocks.Any(escaped.Contains) && !values.Any(IsReal))
            {
                result.Add(top);
            }
        });
        return result;

        // the mocks whose values an expression reads (repo.Object.Name == "a", () => { fake.Run(); }, ...)
        string[] MocksIn(ExpressionSyntax e) =>
            [.. e.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Where(IsRootName)
                .SelectMany(id => source.GetValueOrDefault(id.Identifier.Text) ?? []).Distinct()];

        // runs something other than a mock (an interaction check such as Received(1) counts), creates an object,
        // or reads a value that may come from code under test
        bool IsReal(ExpressionSyntax e) => e.DescendantNodesAndSelf().Any(n => n switch
        {
            InvocationExpressionSyntax i => IsInteractionCheck(i) || !(Root(i) is { } r && source.ContainsKey(r)),
            BaseObjectCreationExpressionSyntax o => !IsMockCreation(o),
            IdentifierNameSyntax id => real.Contains(id.Identifier.Text) && IsRootName(id),
            _ => false,
        });
    }

    // the field or local an assignment replaces: x = ... or this.x = ...
    private static string? AssignedName(ExpressionSyntax left) => left switch
    {
        IdentifierNameSyntax x => x.Identifier.Text,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } x => x.Name.Identifier.Text,
        _ => null,
    };

    // Verify* (Moq), Received* / DidNotReceive* (NSubstitute): they check calls, not values
    private static bool IsInteractionCheck(InvocationExpressionSyntax i) =>
        InvokedName(i) is { } n && (n.StartsWith("Verify", StringComparison.Ordinal) || n.StartsWith("Received", StringComparison.Ordinal)
            || n.StartsWith("DidNotReceive", StringComparison.Ordinal));

    // not the member name of x.Name (but this.Name is)
    private static bool IsRootName(IdentifierNameSyntax id) =>
        !(id.Parent is MemberAccessExpressionSyntax ma && ma.Name == id && ma.Expression is not ThisExpressionSyntax);

    // a mock reaches other code when it is passed as an argument (except to the mocking API and assertions),
    // assigned to a member or put in an initializer; the mocking API passes the mock on (new Service(Mock.Get(repo).Object))
    private static bool Escapes(IdentifierNameSyntax id, IReadOnlyDictionary<string, string[]> mocks)
    {
        for (SyntaxNode n = id; n.Parent is { } parent and not MemberDeclarationSyntax; n = parent)
        {
            switch (parent)
            {
                case ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax i } when IsMockApi(i, mocks):
                    continue;
                case ArgumentSyntax { Parent.Parent: var call }:
                    // an assertion, including the terminal calls of a Should() chain (expected.Should().Be(repo.Object.Name))
                    return call is not InvocationExpressionSyntax c
                        || !IsAssertion(c) && !(c.Expression is MemberAccessExpressionSyntax ma
                            && ma.Expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(IsAssertion));
                case AssignmentExpressionSyntax a when a.Right == n:
                    return a.Left is not IdentifierNameSyntax || a.Parent is InitializerExpressionSyntax;
                case InitializerExpressionSyntax:
                    return true;
            }
        }
        return false;
    }

    // calls on a mock, FakeItEasy's A.CallTo(...) and Moq's Mock.Get(...)
    private static bool IsMockApi(InvocationExpressionSyntax i, IReadOnlyDictionary<string, string[]> mocks) =>
        Root(i) is { } r && (mocks.ContainsKey(r) || r == "A")
        || i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Get" } ma && ma.Expression.ToString().Split('.')[^1] == "Mock";

    // the leftmost name of an expression such as repo.Object.Get(1) (repo) or this.repo.Object (repo)
    private static string? Root(ExpressionSyntax e) => e switch
    {
        SimpleNameSyntax s => s.Identifier.Text,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } ma => ma.Name.Identifier.Text,
        MemberAccessExpressionSyntax ma => Root(ma.Expression),
        InvocationExpressionSyntax i => Root(i.Expression),
        ElementAccessExpressionSyntax x => Root(x.Expression),
        ConditionalAccessExpressionSyntax c => Root(c.Expression),
        ParenthesizedExpressionSyntax p => Root(p.Expression),
        CastExpressionSyntax c => Root(c.Expression),
        AwaitExpressionSyntax a => Root(a.Expression),
        PostfixUnaryExpressionSyntax p => Root(p.Operand),
        _ => null,
    };

    // Moq: new Mock<T>(), Mock.Of<T>(); NSubstitute: Substitute.For<T>() (partial substitutes run real code); FakeItEasy: A.Fake<T>()
    private static bool IsMockCreation(ExpressionSyntax? e) => e switch
    {
        ObjectCreationExpressionSyntax o => IsMockType(o.Type),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax g } ma } =>
            (ma.Expression.ToString().Split('.')[^1], g.Identifier.Text) is ("Mock", "Of") or ("Substitute", "For") or ("A", "Fake"),
        _ => false,
    };

    // Mock<T> or Moq.Mock<T>
    private static bool IsMockType(TypeSyntax? t) =>
        (t is QualifiedNameSyntax q ? q.Right : t) is GenericNameSyntax { Identifier.Text: "Mock" };

    private static bool Derives(ClassDeclarationSyntax c, string baseName) =>
        c.BaseList?.Types.Any(t => t.Type.ToString().EndsWith(baseName, StringComparison.Ordinal)) == true;
}

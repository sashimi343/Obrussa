using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Obrussa;

internal sealed record Finding(string Kind, string Where, string What);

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
/// <item>Sleep: Thread.Sleep / Task.Delay in test code</item>
/// <item>ConditionalLogic: if / for / foreach / while / do / switch in a test body (lambdas and local functions excluded)</item>
/// <item>Skipped: a test with Skip = ...</item>
/// <item>DiagnosticNoPositive: a diagnostic ID of a DiagnosticAnalyzer that no test of that analyzer references</item>
/// <item>AnalyzerNoNegative: a DiagnosticAnalyzer without a test that references no diagnostic ID</item>
/// <item>CodeFixUntested: a CodeFixProvider whose name no test references</item>
/// <item>PublicTypeUntested: a public top-level type in src that no test references by name
/// (static classes / interfaces: by a method or property name; abstract bases with a derived type in src are skipped)</item>
/// </list>
/// </summary>
internal static class StaticCheck
{
    public static int Run(string root, ObrussaConfig config, Options options, TextWriter output)
    {
        var src = options.Single("src") is { } s ? Path.GetFullPath(s, root) : config.SrcPath(root);
        var tests = options.Single("tests") is { } t ? Path.GetFullPath(t, root) : config.TestsPath(root);
        var patternText = options.Single("diagnostic-id-pattern") ?? config.DiagnosticIdPattern;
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

        var (findings, testCount) = Analyze(root, src, tests, pattern);
        foreach (var group in findings.GroupBy(f => f.Kind))
        {
            output.WriteLine($"## {group.Key} ({group.Count()})");
            foreach (var finding in group)
            {
                output.WriteLine($"  {finding.Where}  {finding.What}");
            }
        }
        output.WriteLine($"Test methods: {testCount}, findings: {findings.Count}");
        return findings.Count == 0 ? Cli.Passed : Cli.Failed;
    }

    public static (List<Finding> Findings, int TestCount) Analyze(string root, string srcDir, string testsDir, Regex diagnosticId)
    {
        var tests = SourceFiles.Parse(testsDir);
        var sources = SourceFiles.Parse(srcDir);
        var findings = new List<Finding>();

        string Loc(SyntaxNode n) =>
            $"{Path.GetRelativePath(root, n.SyntaxTree.FilePath).Replace('\\', '/')}:{n.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";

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
                    findings.Add(new("NoAssertion", Loc(m), name));
                }

                // statements inside lambdas / local functions (e.g. fake handlers) are not the test's own logic
                var body = (SyntaxNode?)m.Body ?? m.ExpressionBody;
                foreach (var s in body?.DescendantNodes(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                    .Where(n => n is IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax) ?? [])
                {
                    findings.Add(new("ConditionalLogic", Loc(s), $"{name}: {s.Kind()}"));
                }

                if (m.AttributeLists.SelectMany(a => a.Attributes).SelectMany(a => a.ArgumentList?.Arguments ?? default).Any(a => a.NameEquals?.Name.Identifier.Text == "Skip"))
                {
                    findings.Add(new("Skipped", Loc(m), name));
                }
            }

            foreach (var i in fileRoot.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var s = i.Expression.ToString();
                if (s.EndsWith("Thread.Sleep", StringComparison.Ordinal) || s.EndsWith("Task.Delay", StringComparison.Ordinal))
                {
                    findings.Add(new("Sleep", Loc(i), s));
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
                    findings.Add(new("DiagnosticNoPositive", Loc(analyzer), $"{name}: {id}"));
                }
            }
            if (!mine.Any(t => !MentionsDiagnostic(t.Method)))
            {
                findings.Add(new("AnalyzerNoNegative", Loc(analyzer), name));
            }
        }

        var testIdentifiers = tests.SelectMany(t => t.DescendantNodes().OfType<SimpleNameSyntax>()).Select(n => n.Identifier.Text).ToHashSet();
        foreach (var fix in sources.SelectMany(s => s.DescendantNodes().OfType<ClassDeclarationSyntax>()).Where(c => Derives(c, "CodeFixProvider")))
        {
            if (!testIdentifiers.Contains(fix.Identifier.Text))
            {
                findings.Add(new("CodeFixUntested", Loc(fix), fix.Identifier.Text));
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
                findings.Add(new("PublicTypeUntested", Loc(type), name));
            }
        }

        return (findings, testMethods.Count);
    }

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

    private static bool Derives(ClassDeclarationSyntax c, string baseName) =>
        c.BaseList?.Types.Any(t => t.Type.ToString().EndsWith(baseName, StringComparison.Ordinal)) == true;
}

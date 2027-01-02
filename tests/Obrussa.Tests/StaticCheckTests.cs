namespace Obrussa.Tests;

public sealed class StaticCheckTests : IDisposable
{
    private readonly TempRepository repo = new();

    public void Dispose() => repo.Dispose();

    private List<string> Findings(string kind)
    {
        var (exitCode, output, _) = repo.Run("check");
        var lines = output.Split('\n', StringSplitOptions.TrimEntries);
        var start = Array.FindIndex(lines, l => l.StartsWith($"## {kind} (", StringComparison.Ordinal));
        var found = start < 0 ? [] : lines.Skip(start + 1).TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal) && !l.StartsWith("Test methods:", StringComparison.Ordinal)).ToList();
        Assert.Equal(output.Contains("findings: 0", StringComparison.Ordinal) ? 0 : 1, exitCode);
        return found;
    }

    private TempRepository Test(string body) => repo.Write("src/Lib/Empty.cs", "").Write("tests/Lib.Tests/SampleTests.cs", $$"""
        public class SampleTests
        {
        {{body}}
        }
        """);

    [Fact]
    public void Reports_no_finding_for_a_test_with_an_assertion()
    {
        Test("[Fact] public void A() => Assert.True(true);");

        var (exitCode, output, _) = repo.Run("check");

        Assert.Equal(0, exitCode);
        Assert.Contains("Test methods: 1, findings: 0", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Reports_a_test_without_assertion_with_its_location()
    {
        Test("[Fact] public void A() { System.Console.WriteLine(); }");

        Assert.Equal(["tests/Lib.Tests/SampleTests.cs:3  SampleTests.A"], Findings("NoAssertion"));
    }

    [Fact]
    public void Accepts_an_assertion_reached_through_helpers_in_the_same_file()
    {
        Test("""
            [Fact] public void A() => Outer();
            private static void Outer() => Inner();
            private static void Inner() => Assert.True(true);
            """);

        Assert.Empty(Findings("NoAssertion"));
    }

    [Theory]
    [InlineData("FluentAssert.Equal(1, 1)")]
    [InlineData("mock.Verify(m => m.Run())")]
    [InlineData("result.ShouldBe(1)")]
    [InlineData("service.Received(1)")]
    [InlineData("AssertValid(1)")]
    [InlineData("test.RunAsync()")]
    public void Recognizes_assertion_libraries(string assertion)
    {
        Test($"[Fact] public void A() {{ {assertion}; }}");

        Assert.Empty(Findings("NoAssertion"));
    }

    [Fact]
    public void Treats_derived_test_attributes_as_tests()
    {
        Test("[StaFact] public void A() { } [Xunit.TheoryAttribute] public void B() { } [System.Obsolete] public void NotATest() { }");

        Assert.Equal(2, Findings("NoAssertion").Count);
    }

    [Fact]
    public void Reports_conditional_logic_in_a_test_but_not_in_lambdas_or_local_functions()
    {
        Test("""
            [Fact]
            public void A()
            {
                if (true) { }
                System.Action f = () => { if (true) { } };
                void Local() { foreach (var i in new int[0]) { } }
                Assert.True(true);
            }
            """);

        Assert.Equal(["tests/Lib.Tests/SampleTests.cs:6  SampleTests.A: IfStatement"], Findings("ConditionalLogic"));
    }

    [Fact]
    public void Reports_skipped_tests_and_sleeps()
    {
        Test("""
            [Fact(Skip = "later")] public void A() => Assert.True(true);
            [Fact] public async System.Threading.Tasks.Task B() { await System.Threading.Tasks.Task.Delay(1); System.Threading.Thread.Sleep(1); Assert.True(true); }
            """);

        Assert.Equal(["tests/Lib.Tests/SampleTests.cs:3  SampleTests.A"], Findings("Skipped"));
        Assert.Equal(2, Findings("FixedDelay").Count);
    }

    [Theory]
    [InlineData("var repo = new Mock<IRepo>(); repo.Setup(r => r.Get(1)).Returns(\"a\");", "Assert.Equal(\"a\", repo.Object.Get(1))")]
    [InlineData("Mock<IRepo> repo = new(); var o = repo.Object; var result = o.Get(1);", "Assert.Equal(\"a\", result)")]
    [InlineData("var repo = new Mock<IRepo>(); var expected = \"a\";", "Assert.Equal(expected, repo.Object.Get(1))")]
    [InlineData("var repo = new Moq.Mock<IRepo>();", "Assert.True(repo.Object.Name == \"a\")")]
    [InlineData("Moq.Mock<IRepo> repo = new(); var ok = repo.Object.Name == \"a\";", "Assert.True(ok)")]
    [InlineData("var repo = Mock.Of<IRepo>(); Moq.Mock.Get(repo).Setup(r => r.Get(1)).Returns(\"a\");", "Assert.Equal(\"a\", repo.Get(1))")]
    [InlineData("var repo = Mock.Of<IRepo>(r => r.Name == \"a\");", "repo.Name.Should().Be(\"a\")")]
    [InlineData("var calc = Substitute.For<ICalc>(); calc.Add(1, 2).Returns(3);", "calc.Add(1, 2).ShouldBe(3)")]
    [InlineData("var fake = A.Fake<IRepo>(); A.CallTo(() => fake.Get(1)).Throws<System.Exception>();", "Assert.Throws<System.Exception>(() => fake.Get(1))")]
    [InlineData("var fake = A.Fake<IRepo>();", "Assert.Throws<System.Exception>(() => { fake.Run(); })")]
    public void Reports_an_assertion_on_what_a_mock_was_set_up_to_return(string arrange, string assertion)
    {
        Test($"[Fact] public void A() {{ {arrange} {assertion}; }}");

        Assert.Equal([$"tests/Lib.Tests/SampleTests.cs:3  SampleTests.A: {assertion}"], Findings("TautologicalAssertion"));
    }

    [Theory]
    // the mock reaches the code under test: as an argument, through a member or an initializer, or in a helper
    [InlineData("var sut = new Service(repo.Object);")]
    [InlineData("Run(repo.Object);")]
    [InlineData("var sut = new Service(); sut.Repo = repo.Object;")]
    [InlineData("var sut = new Service { Repo = repo.Object };")]
    [InlineData("var sut = new Service(new[] { repo.Object });")]
    [InlineData("var dep = repo.Object; Run(dep); dep = null;")]
    [InlineData("var other = new Mock<IRepo>(); var dep = repo.Object; Run(dep); dep = other.Object;")]
    public void Accepts_an_assertion_on_a_mock_that_reaches_other_code(string act)
    {
        Test($$"""[Fact] public void A() { var repo = new Mock<IRepo>(); repo.SetupProperty(r => r.Name); {{act}} Assert.Equal("a", repo.Object.Name); }""");

        Assert.Empty(Findings("TautologicalAssertion"));
    }

    [Theory]
    // a value from the code under test, directly or through a local or a field
    [InlineData("Assert.Equal(repo.Object.Get(1), new Service().Get(1))")]
    [InlineData("var expected = repo.Object.Get(1); var actual = Compute(); Assert.Equal(expected, actual)")]
    [InlineData("Assert.Equal(repo.Object.Get(1), sut.Name)")]
    [InlineData("repo.Object.Get(1).Should().Be(Compute())")]
    [InlineData("var other = new Mock<IRepo>(); Run(other.Object); Assert.Equal(repo.Object.Get(1), other.Object.Get(1))")]
    [InlineData("var actual = repo.Object.Get(Compute()); Assert.Equal(\"a\", actual)")]
    [InlineData("var service = new Service(); Assert.Equal(repo.Object.Name, service.Name)")]
    [InlineData("Assert.Equal(\"a\", repo.Received(1).Get(1))")]
    // a local that no longer holds a mock value
    [InlineData("var name = repo.Object.Name; name = \"b\"; Assert.Equal(\"b\", name)")]
    // interactions are verified, not values
    [InlineData("repo.Verify(r => r.Get(1))")]
    [InlineData("repo.Object.Received().Get(1)")]
    public void Accepts_an_assertion_that_also_checks_code_under_test(string statements)
    {
        Test($$"""
            private readonly Service sut = new();
            [Fact] public void A() { var repo = new Mock<IRepo>(); {{statements}}; }
            """);

        Assert.Empty(Findings("TautologicalAssertion"));
    }

    [Fact]
    public void Follows_field_mocks_into_constructors_and_helpers_but_not_into_other_tests()
    {
        repo.Write("src/Lib/Empty.cs", "").Write("tests/Lib.Tests/T.cs", """
            public class Passed
            {
                private readonly Mock<IRepo> repo = new();
                private readonly Service sut;
                public Passed() => sut = new Service(repo.Object);
                [Fact] public void A() => Assert.Equal("a", repo.Object.Name);
            }
            public class Helper
            {
                private readonly IRepo repo;
                private const string Expected = "a";
                public Helper() { repo = Substitute.For<IRepo>(); }
                private Service Create() => new(this.repo);
                [Fact] public void A() => Assert.Equal(Expected, repo.Name);
            }
            public class NotPassed
            {
                private readonly IRepo repo = A.Fake<IRepo>();
                private IRepo Property { get; } = Substitute.For<IRepo>();
                private readonly IRepo assigned;
                private string Name { get; } = "a";
                public NotPassed() => assigned = A.Fake<IRepo>();
                [Fact] public void A() => Assert.Equal("a", this.repo.Name);
                [Fact] public void B() => new Service(repo).Run();
                [Fact] public void C() => Assert.Equal("a", Property.Name);
                [Fact] public void D() => Assert.Equal("a", assigned.Name);
            }
            public class MemberOfSut
            {
                private readonly Service sut = new();
                public MemberOfSut() { sut.Repo = Substitute.For<IRepo>(); }
                [Fact] public void A() => Assert.Equal(1, sut.Calculate());
            }
            """);

        Assert.Equal([
            "tests/Lib.Tests/T.cs:23  NotPassed.A: Assert.Equal(\"a\", this.repo.Name)",
            "tests/Lib.Tests/T.cs:25  NotPassed.C: Assert.Equal(\"a\", Property.Name)",
            "tests/Lib.Tests/T.cs:26  NotPassed.D: Assert.Equal(\"a\", assigned.Name)",
        ], Findings("TautologicalAssertion"));
    }

    [Fact]
    public void Judges_each_assertion_with_the_values_at_its_position()
    {
        repo.Write("src/Lib/Empty.cs", "").Write("tests/Lib.Tests/T.cs", """
            public class T
            {
                private IRepo repo = Substitute.For<IRepo>();
                [Theory] public void Parameter(Service actual) { var m = new Mock<IRepo>(); Assert.Equal(m.Object.Name, actual.Name); }
                [Fact] public void ThisField() { this.repo = new RealRepo(); Assert.Equal("a", this.repo.Get(1)); }
                [Fact] public void CallBase() { var m = new Mock<Service> { CallBase = true }; Assert.Equal(1, m.Object.Calculate()); }
                [Fact] public void CallBaseLater() { var m = new Mock<Service>(); m.CallBase = true; Assert.Equal(1, m.Object.Calculate()); }
                [Fact] public void Before() { var value = "a"; Assert.Equal("a", value); value = repo.Name; }
                [Fact] public void DidNotReceive() => Assert.Equal(0, repo.DidNotReceive().Get(1));
                [Fact] public void ThroughMockGet() { var m = Mock.Of<IRepo>(); var sut = new Service(Mock.Get(m).Object); Assert.Equal("a", m.Name); }
                [Fact] public void Overwritten() { var actual = Compute(); actual = repo.Name; Assert.Equal("a", actual); }
                [Fact] public void After() { var value = repo.Name; Assert.Equal("a", value); value = Compute(); }
                [Fact] public void MemberName() { var m = new Mock<IRepo>(); Consume(other.m); Assert.Equal("a", m.Object.Name); }
                [Fact] public void Fluent() { var expected = "a"; expected.Should().Be(repo.Name); Compute().Should().Be(repo.Name); Assert.Equal("a", repo.Name); }
            }
            public class Constructor
            {
                private readonly Mock<IRepo> repo = new();
                private readonly Service sut;
                public Constructor() { var dependency = repo.Object; sut = new Service(dependency); }
                [Fact] public void A() => Assert.Equal("a", repo.Object.Name);
            }
            public class SameNames
            {
                private void Helper() { var dep = new RealRepo(); Consume(dep); var repo = new Mock<IRepo>(); Consume(repo.Object); }
                [Fact] public void A() { var repo = new Mock<IRepo>(); var dep = repo.Object; Assert.Equal("a", dep.Name); }
            }
            """);

        Assert.Equal([
            "tests/Lib.Tests/T.cs:11  T.Overwritten: Assert.Equal(\"a\", actual)",
            "tests/Lib.Tests/T.cs:12  T.After: Assert.Equal(\"a\", value)",
            "tests/Lib.Tests/T.cs:13  T.MemberName: Assert.Equal(\"a\", m.Object.Name)",
            "tests/Lib.Tests/T.cs:14  T.Fluent: expected.Should().Be(repo.Name)",
            "tests/Lib.Tests/T.cs:14  T.Fluent: Assert.Equal(\"a\", repo.Name)",
            "tests/Lib.Tests/T.cs:26  SameNames.A: Assert.Equal(\"a\", dep.Name)",
        ], Findings("TautologicalAssertion"));
    }

    [Fact]
    public void Reports_public_types_that_no_test_references()
    {
        repo.Write("src/Lib/Types.cs", """
            public class Used { }
            public class Unused { public void Run() { } }
            internal class Hidden { }
            public static class Extensions { public static int Twice(this int x) => x * 2; }
            public interface IService { void Run(); }
            public abstract class Base { }
            public sealed class Derived : Base { }
            public abstract class Lonely { }
            public sealed class MarkerAttribute : System.Attribute { }
            """).Write("tests/Lib.Tests/T.cs", """
            public class T
            {
                [Fact, Marker] public void A() { new Used(); 1.Twice(); service.Run(); new Derived(); Assert.True(true); }
            }
            """);

        // Unused.Run shares its name with IService.Run, but only static classes and interfaces count their members
        Assert.Equal(["src/Lib/Types.cs:2  Unused", "src/Lib/Types.cs:8  Lonely"], Findings("PublicTypeUntested"));
    }

    [Fact]
    public void Reports_analyzers_without_positive_or_negative_tests_and_untested_code_fixes()
    {
        repo.Write("src/Lib/Analyzers.cs", """
            public class GoodAnalyzer : DiagnosticAnalyzer { void M() { Use(ABC001); } }
            public class BadAnalyzer : DiagnosticAnalyzer { void M() { Use(ABC002, ABC003); } }
            public class GoodFix : CodeFixProvider { }
            public class BadFix : CodeFixProvider { }
            """).Write("tests/Lib.Tests/GoodTests.cs", """
            using Verify = CodeFixVerifier<GoodAnalyzer, OtherFix>;
            public class GoodTests
            {
                [Fact] public void Reports() => Verify.VerifyAsync(ABC001);
                [Fact] public void Ignores() => Verify.VerifyAsync();
                // not a verifier of BadAnalyzer
                [Fact] public void Fixes() => Assert.NotNull(new System.Collections.Generic.List<BadAnalyzer>().Add(new GoodFix()));
            }
            """).Write("tests/Lib.Tests/BadTests.cs", """
            using Verify = AnalyzerVerifier<BadAnalyzer>;
            public class BadTests
            {
                [Fact] public void Reports() => Verify.VerifyAsync(ABC002);
            }
            """);

        Assert.Equal(["src/Lib/Analyzers.cs:2  BadAnalyzer: ABC003"], Findings("DiagnosticUntested"));
        Assert.Equal(["src/Lib/Analyzers.cs:2  BadAnalyzer"], Findings("NoDiagnosticCaseUntested"));
        Assert.Equal(["src/Lib/Analyzers.cs:4  BadFix"], Findings("CodeFixUntested"));
        Assert.Empty(Findings("PublicTypeUntested"));
    }

    [Fact]
    public void Narrows_diagnostic_ids_with_the_pattern_from_options_over_the_configuration()
    {
        repo.Write("obrussa.json", """{ "diagnosticIdPattern": "^NONE$" }""")
            .Write("src/Lib/A.cs", "public class XAnalyzer : DiagnosticAnalyzer { void M() { Use(XY001); } }")
            .Write("tests/Lib.Tests/T.cs", "public class T { [Fact] public void A() => AnalyzerVerifier<XAnalyzer>.VerifyAsync(); }");

        Assert.Equal(0, repo.Run("check").ExitCode);
        Assert.Contains("XAnalyzer: XY001", repo.Run("check", "--diagnostic-id-pattern", "^XY\\d+$").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Writes_the_findings_grouped_by_kind_as_json()
    {
        Test("""
            [Fact] public void A() { System.Threading.Thread.Sleep(1); }
            [Fact] public void B() { } // obrussa disable once NoAssertion : checks only that no exception is thrown
            [Fact] public void C() { }
            """).Write("obrussa.json", """{ "disabledChecks": ["Skipped"] }""");

        var (exitCode, output, _) = repo.Run("check", "--format", "json");

        Assert.Equal(1, exitCode);
        Assert.Equal("""
            {"testMethods":3,"suppressed":1,"coverageExclusions":0,"disabled":["Skipped"],"disabledByProject":{},"findings":[{"kind":"NoAssertion","file":"tests/Lib.Tests/SampleTests.cs","line":3,"message":"SampleTests.A"},{"kind":"NoAssertion","file":"tests/Lib.Tests/SampleTests.cs","line":5,"message":"SampleTests.C"},{"kind":"FixedDelay","file":"tests/Lib.Tests/SampleTests.cs","line":3,"message":"System.Threading.Thread.Sleep"}]}
            """, output.TrimEnd());
    }

    [Fact]
    public void Writes_an_empty_list_of_findings_as_json_when_passed()
    {
        Test("[Fact] public void A() => Assert.True(true);");

        var (exitCode, output, _) = repo.Run("check", "--format", "json");

        Assert.Equal(0, exitCode);
        Assert.Equal("""{"testMethods":1,"suppressed":0,"coverageExclusions":0,"disabled":[],"disabledByProject":{},"findings":[]}""", output.TrimEnd());
    }

    [Fact]
    public void Uses_the_directories_from_options_and_ignores_build_output()
    {
        repo.Write("code/A.cs", "public class Used { }")
            .Write("spec/T.cs", "public class T { [Fact] public void A() { new Used(); Assert.True(true); } }")
            .Write("spec/obj/Generated.cs", "public class G { [Fact] public void Untested() { } }");

        var (exitCode, output, _) = repo.Run("check", "--src", "code", "--tests", "spec");

        Assert.Equal(0, exitCode);
        Assert.Contains("Test methods: 1, findings: 0", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Suppresses_the_next_code_line_or_the_trailed_line_with_disable_once()
    {
        Test("""
            // obrussa disable once NoAssertion : checks only that no exception is thrown

            [Fact] public void A() { }
            [Fact] public void B() { }
            [Fact] public void C() { System.Threading.Thread.Sleep(1); Assert.True(true); } // obrussa disable once FixedDelay : waits for the clock
            """);

        var (_, output, _) = repo.Run("check");

        Assert.Equal(["tests/Lib.Tests/SampleTests.cs:6  SampleTests.B"], Findings("NoAssertion"));
        Assert.Empty(Findings("FixedDelay"));
        Assert.Contains("findings: 1, suppressed: 2", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Suppresses_from_disable_until_restore_or_the_end_of_the_file()
    {
        Test("""
            // obrussa disable NoAssertion, Skipped : legacy tests
            [Fact] public void A() { }
            // obrussa restore NoAssertion
            [Fact(Skip = "x")] public void B() { }
            // obrussa disable all : generated
            [Fact] public void C() { if (true) { } }
            """);

        Assert.Equal(["tests/Lib.Tests/SampleTests.cs:6  SampleTests.B"], Findings("NoAssertion"));
        Assert.Empty(Findings("Skipped"));
        Assert.Empty(Findings("ConditionalLogic"));
    }

    [Fact]
    public void Suppresses_findings_reported_in_src()
    {
        repo.Write("src/Lib/A.cs", "// obrussa disable PublicTypeUntested : used only through reflection\npublic class Unused { }")
            .Write("tests/Lib.Tests/T.cs", "public class T { [Fact] public void A() => Assert.True(true); }");

        Assert.Empty(Findings("PublicTypeUntested"));
    }

    [Theory]
    [InlineData("// Stryker disable all")]
    [InlineData("//Stryker disable once Arithmetic,Equality :  ")]
    [InlineData("// stryker Disable all")]
    [InlineData("/* Stryker disable once all */")]
    [InlineData("/* Stryker disable all : */")]
    [InlineData("[ExcludeFromCodeCoverage]")]
    [InlineData("[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute()]")]
    [InlineData("[ExcludeFromCodeCoverage(Justification = \" \")]")]
    [InlineData("[ExcludeFromCodeCoverage(Justification = null)]")]
    [InlineData("[CA::ExcludeFromCodeCoverage]")]
    [InlineData("[@ExcludeFromCodeCoverage]")]
    [InlineData("[ExcludeFromCodeCoverage]\n#if NET\n[ExcludeFromCodeCoverage(Justification = \" \")]\n#endif")]
    [InlineData("[ExcludeFromCodeCoverage]\n#if NET\n[ExcludeFromCodeCoverage(@Justification = @\"\")]\n#endif")]
    [InlineData("[ExcludeFromCodeCoverage]\n#if NET\n[ExcludeFromCodeCoverage(Justification =  null )]\n#endif")]
    [InlineData("[ExcludeFromCodeCoverage]\n#if NET\n[Obsolete]\n#endif")]
    [InlineData("[ExcludeFromCodeCoverage]\n#if NET\n[Other(Justification = \"x\")]\n#endif")]
    [InlineData("[ExcludeFromCodeCoverage]\n#if !NET\n[Obsolete]\n#else\n[Other]\n#endif")]
    public void Reports_an_exclusion_without_a_reason(string exclusion)
    {
        Test("[Fact] public void A() => Assert.True(true);").Write("src/Lib/A.cs", $"\n{exclusion}\ninternal class A {{ }}");

        Assert.Equal([$"src/Lib/A.cs:2  {exclusion.Split('\n')[0].TrimEnd()}"], Findings("ExclusionWithoutReason"));
    }

    [Theory]
    [InlineData("// Stryker disable once all : equivalent")]
    [InlineData("/* Stryker disable all : equivalent */")]
    [InlineData("// Stryker restore all")]
    [InlineData("// See the docs: Stryker disable all")]
    [InlineData("[ExcludeFromCodeCoverage(Justification = \"generated\")]")]
    [InlineData("[ExcludeFromCodeCoverage(Justification = Reasons.Generated)]")]
    [InlineData("[ExcludeFromCodeCoverage(@Justification = \"generated\")]")]
    [InlineData("#if NET\n[ExcludeFromCodeCoverage(@Justification = \"x\")]\n#else\n[ExcludeFromCodeCoverage]\n#endif")]
    [InlineData("[Obsolete]")]
    [InlineData("#if NET\n[ExcludeFromCodeCoverage(Justification = \"x\")]\n#else\n[ExcludeFromCodeCoverage]\n#endif")]
    [InlineData("#if !NET\n[ExcludeFromCodeCoverage]\n#else\n[ExcludeFromCodeCoverage(Justification = \"x\")]\n#endif")]
    [InlineData("#if NET\n[ExcludeFromCodeCoverage(Justification = \"x\")]\n#endif\n#if !NET\n[ExcludeFromCodeCoverage]\n#endif")]
    [InlineData("#if !NET\n[ExcludeFromCodeCoverage]\n#endif\n#if NET\n[ExcludeFromCodeCoverage(Justification = \"x\")]\n#endif")]
    [InlineData("#if !NET\n[ExcludeFromCodeCoverage] class B { }\n#else\n[ExcludeFromCodeCoverage(Justification = \"x\")] class B { }\n#endif")]
    [InlineData("/* Stryker disable all\n because x */")]
    [InlineData("#if NET\n// Stryker disable all\nclass B { }\n#endif")]
    [InlineData("[ExcludeFromCodeCoverage\n#if NET\n(Justification = \"x\")\n#endif\n]")]
    [InlineData("// obrussa disable once ExclusionWithoutReason : why\n// Stryker disable all")]
    [InlineData("// obrussa disable once ExclusionWithoutReason : no Justification on .NET Standard 2.0\n[ExcludeFromCodeCoverage]")]
    public void Accepts_an_exclusion_with_a_reason(string exclusion)
    {
        Test("[Fact] public void A() => Assert.True(true);").Write("src/Lib/A.cs", $"{exclusion}\ninternal class A {{ }}");

        Assert.Empty(Findings("ExclusionWithoutReason"));
    }

    [Fact]
    public void Counts_the_coverage_exclusions_in_src_but_not_in_tests_inside_it()
    {
        repo.Write("src/A.cs", """
                [assembly: ExcludeFromCodeCoverage]
                internal class A { [Obsolete, ExcludeFromCodeCoverage(Justification = "x")] void M() { } }
                """)
            .Write("src/tests/T.cs", "[ExcludeFromCodeCoverage] internal class T { [Fact] public void A() => Assert.True(true); }")
            .Write("obrussa.json", """{ "tests": "src/tests", "disabledChecks": ["ExclusionWithoutReason"] }""");

        var (exitCode, output, _) = repo.Run("check");

        Assert.Equal(0, exitCode);
        Assert.Equal("Test methods: 1, findings: 0, suppressed: 0, coverage exclusions: 2, disabled: ExclusionWithoutReason", output.TrimEnd());
        Assert.Contains("\"coverageExclusions\":2", repo.Run("check", "--format", "json").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Does_not_report_the_checks_disabled_in_the_configuration()
    {
        Test("""
            [Fact] public void A() { }
            [Fact(Skip = "x")] public void B() { System.Threading.Thread.Sleep(1); }
            """).Write("obrussa.json", """{ "disabledChecks": ["NoAssertion", "FixedDelay"] }""");

        var (_, output, _) = repo.Run("check");

        Assert.Empty(Findings("NoAssertion"));
        Assert.Empty(Findings("FixedDelay"));
        Assert.Equal(["tests/Lib.Tests/SampleTests.cs:4  SampleTests.B"], Findings("Skipped"));
        Assert.Contains("findings: 1, suppressed: 0, disabled: NoAssertion, FixedDelay", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Does_not_report_the_checks_disabled_for_the_project_that_owns_the_src_file()
    {
        repo.Project("src/A/A.csproj").Project("src/A/Inner/Inner.csproj").Project("src/B/B.csproj")
            .Write("src/A/X.cs", "public class InA { }")
            .Write("src/A/Inner/X.cs", "public class InInner { }")
            .Write("src/B/X.cs", "public class InB { }")
            .Write("tests/A.Tests/T.cs", "public class T { [Fact] public void A() => Assert.True(true); }")
            .Write("obrussa.json", """{ "projects": { "A": { "disabledChecks": ["PublicTypeUntested"] } } }""");

        Assert.Equal(["src/A/Inner/X.cs:1  InInner", "src/B/X.cs:1  InB"], Findings("PublicTypeUntested"));
    }

    [Fact]
    public void Does_not_report_the_checks_disabled_for_every_project_that_owns_the_test_directory()
    {
        repo.Project("src/A/A.csproj").Project("src/B/B.csproj").Project("src/C/C.csproj")
            .Write("src/A/X.cs", "internal class X { }")
            .Write("tests/A.Tests/T.cs", "public class TA { [Fact] public void A() { } }")
            .Write("tests/Shared.Tests/T.cs", "public class TS { [Fact] public void A() { } }")
            .Write("tests/Other/T.cs", "public class TO { [Fact] public void A() { } [Fact(Skip = \"x\")] public void B() => Assert.True(true); }")
            .Write("obrussa.json", """
                {
                  "disabledChecks": ["Skipped"],
                  "projects": {
                    "A": { "disabledChecks": ["NoAssertion"] },
                    "B": { "testDir": "Shared.Tests", "disabledChecks": ["NoAssertion"] },
                    "C": { "testDir": "Shared.Tests" }
                  }
                }
                """);

        Assert.Equal(["tests/Other/T.cs:1  TO.A", "tests/Shared.Tests/T.cs:1  TS.A"], Findings("NoAssertion"));
        Assert.Contains("disabled: Skipped; A: NoAssertion; B: NoAssertion", repo.Run("check").Output, StringComparison.Ordinal);
        Assert.Contains("""
            "disabled":["Skipped"],"disabledByProject":{"A":["NoAssertion"],"B":["NoAssertion"]}
            """, repo.Run("check", "--format", "json").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Does_not_report_the_checks_disabled_for_all_projects_sharing_the_test_directory()
    {
        repo.Project("src/B/B.csproj").Project("src/C/C.csproj")
            .Write("src/B/X.cs", "internal class X { }")
            .Write("tests/Shared.Tests/T.cs", "public class TS { [Fact] public void A() { } }")
            .Write("obrussa.json", """
                {
                  "projects": {
                    "B": { "testDir": "Shared.Tests", "disabledChecks": ["NoAssertion"] },
                    "C": { "testDir": "Shared.Tests", "disabledChecks": ["NoAssertion"] }
                  }
                }
                """);

        Assert.Empty(Findings("NoAssertion"));
    }

    [Fact]
    public void Rejects_disabled_checks_for_a_project_not_found_under_src()
    {
        repo.Project("src/A/A.csproj").Write("tests/T.cs", "")
            .Write("obrussa.json", """{ "projects": { "Missing": { "disabledChecks": ["NoAssertion"] } } }""");

        var (exitCode, _, error) = repo.Run("check");

        Assert.Equal(2, exitCode);
        Assert.Contains("not found under", error, StringComparison.Ordinal);
        Assert.Contains("Missing", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Accepts_a_tests_directory_inside_the_src_directory()
    {
        repo.Write("src/Lib/A.cs", "public class Used { }")
            .Write("src/tests/T.cs", "internal class T { [Fact] public void A() { new Used(); Assert.True(true); } }");

        var (exitCode, output, _) = repo.Run("check", "--src", "src", "--tests", "src/tests");

        Assert.Equal(0, exitCode);
        Assert.Contains("Test methods: 1, findings: 0", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("// obrussa disable NoAssertion", "without a reason")]
    [InlineData("// obrussa disable NoAsertion : typo", "Unknown check 'NoAsertion'")]
    [InlineData("// obrussa disabel NoAssertion : typo", "Invalid suppression")]
    public void Fails_with_exit_code_2_for_an_invalid_suppression(string comment, string message)
    {
        Test($"{comment}\n[Fact] public void A() {{ }}");

        var (exitCode, _, error) = repo.Run("check");

        Assert.Equal(2, exitCode);
        Assert.Contains(message, error, StringComparison.Ordinal);
        Assert.Contains("tests/Lib.Tests/SampleTests.cs:3", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_with_exit_code_2_for_a_missing_directory_or_an_invalid_pattern()
    {
        Assert.Equal(2, repo.Run("check").ExitCode);

        Test("[Fact] public void A() => Assert.True(true);");
        var (exitCode, _, error) = repo.Run("check", "--diagnostic-id-pattern", "(");

        Assert.Equal(2, exitCode);
        Assert.Contains("Invalid diagnostic ID pattern", error, StringComparison.Ordinal);
    }
}

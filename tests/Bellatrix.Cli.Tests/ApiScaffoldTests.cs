using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Bellatrix.Cli.Commands;
using Bellatrix.Cli.Config;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The api domain: API tests as code with the BELLATRIX API modules (C# Bellatrix.Api, Java bellatrix.api). It has no
/// CLI verbs, no snapshot/locator tooling and no live session, so its skills and agent are templates only. TypeScript has
/// no API module: the default set skips api with one line, an explicit request fails.
/// </summary>
public class ApiScaffoldTests : IDisposable
{
    private static readonly string[] Topics =
    {
        "project-structure", "client-and-config", "requests", "assertions", "bdd-logging",
        "test-lifecycle", "data-driven-tests", "recipes", "generate-code",
    };

    private const string Fragment = ".bellatrix/bellatrix.instructions.md";
    private const string Generator = ".claude/agents/bellatrix-api-system-tests-generator.md";
    private const string ScaffoldingSkill = ".claude/skills/bellatrix-project-scaffolding/SKILL.md"; // domain-less: every domain selection gets it

    public ApiScaffoldTests() => InitConfig.InteractiveOverride = false;

    public void Dispose() => InitConfig.InteractiveOverride = null;

    private static string SkillPath(string topic) => $".claude/skills/bellatrix-api-{topic}/SKILL.md";

    private static ScaffoldCommand.ScaffoldResult ApiOnly(TempRepo repo, string language, string agents = "claude")
        => ScaffoldCommand.Scaffold(repo.Root, agents, regenerate: false, domains: ScaffoldCommand.ParseDomains("api"), language: language);

    [Fact]
    public void ParseDomains_Default_IncludesApi_AndApiIsAccepted()
    {
        Assert.Contains("api", ScaffoldCommand.ParseDomains(null));
        Assert.Equal(new[] { "api" }, ScaffoldCommand.ParseDomains("api"));
    }

    [Fact]
    public void DomainOf_MatchesOnlyTheApiSlugPrefix()
    {
        Assert.Equal("api", ScaffoldCommand.DomainOf("bellatrix-api-requests"));
        Assert.Equal("api", ScaffoldCommand.DomainOf(".claude/skills/bellatrix-api-generate-code/SKILL.md"));
        Assert.Equal("web", ScaffoldCommand.DomainOf("bellatrix-web-api-helpers"));
        Assert.Null(ScaffoldCommand.DomainOf("my-api-tests"));
    }

    [Theory]
    [InlineData("csharp")]
    [InlineData("java")]
    public void ApiOnly_EmitsNineSkillsAndTheGenerator_ForClaude(string language)
    {
        using var repo = new TempRepo();
        var result = ApiOnly(repo, language);

        var expected = Topics.Select(SkillPath).Append(Generator).Append(ScaffoldingSkill).Append(Fragment).Order(StringComparer.Ordinal);
        Assert.Equal(expected, result.emitted.Order(StringComparer.Ordinal));
        Assert.Empty(result.unsupported);

        foreach (var topic in Topics)
        {
            Assert.Matches(new Regex($"(?m)^name: bellatrix-api-{topic}\\s*$"), repo.Read(SkillPath(topic)));
        }

        Assert.Matches(new Regex("(?m)^name: bellatrix-api-system-tests-generator\\s*$"), repo.Read(Generator));
    }

    [Theory]
    [InlineData("csharp")]
    [InlineData("java")]
    public void ApiOnly_EmitsTheSameTopicsForEveryAgent(string language)
    {
        foreach (var agent in AgentSelection.Names)
        {
            using var repo = new TempRepo();
            var result = ApiOnly(repo, language, agent);

            foreach (var topic in Topics.Append("system-tests-generator"))
            {
                Assert.True(result.emitted.Any(p => p.Contains($"bellatrix-api-{topic}", StringComparison.Ordinal)), $"{agent}/{language}: bellatrix-api-{topic}");
            }

            Assert.DoesNotContain(result.emitted, p => p.Contains("locator-specialist", StringComparison.Ordinal));
            Assert.DoesNotContain(result.emitted, p => Regex.IsMatch(p, "bellatrix-(web|desktop|mobile)-"));
        }
    }

    [Theory]
    [InlineData("csharp")]
    [InlineData("java")]
    public void ApiTemplates_CarryProjectSettings_AndTheRunRules(string language)
    {
        using var repo = new TempRepo();
        ApiOnly(repo, language);

        foreach (var path in Topics.Select(SkillPath).Append(Generator))
        {
            var text = repo.Read(path);
            Assert.Contains("domains.api.project", text);
            Assert.Contains("stop and ask the user", text);
            Assert.Contains("one test process at a time", text);
            Assert.Contains("free port", text);
        }
    }

    [Theory]
    [InlineData("csharp")]
    [InlineData("java")]
    public void ApiTemplates_HaveNoUiCliPartsAndNoSnapshotOrLocatorTooling(string language)
    {
        using var repo = new TempRepo();
        ApiOnly(repo, language);

        foreach (var path in Topics.Select(SkillPath).Append(Generator).Append(Fragment))
        {
            var text = repo.Read(path);
            Assert.DoesNotMatch(new Regex("bellatrix (web|desktop|mobile) [a-z]"), text);
            Assert.DoesNotContain("--allow-large", text);
            Assert.DoesNotContain("locator-specialist", text);
            Assert.DoesNotContain("Context Economy", text);
            Assert.DoesNotMatch(new Regex("bellatrix-(web|desktop|mobile)-"), text);
        }
    }

    [Fact]
    public void ApiOnlyFragment_DescribesTheApiDomain_AndNoUiCliMandate()
    {
        using var repo = new TempRepo();
        ApiOnly(repo, "csharp");

        var fragment = repo.Read(Fragment);
        Assert.Contains("API domain", fragment);
        Assert.Contains("bellatrix-api-system-tests-generator", fragment);
        Assert.DoesNotContain("Drive UI automation", fragment);
        Assert.DoesNotContain("delegate UI-state reads", fragment);
    }

    [Theory]
    [InlineData("csharp", "[ManualTestCase(")]
    [InlineData("java", "@ManualTestCase(")]
    public void ApiGenerateCode_AndGenerator_CarryTheFullSpectraLoop(string language, string marker)
    {
        using var repo = new TempRepo();
        ApiOnly(repo, language);

        foreach (var path in new[] { SkillPath("generate-code"), Generator })
        {
            var text = repo.Read(path);
            Assert.Contains(marker, text);
            Assert.Contains("automated_by", text);
            Assert.Contains("SPECTRA", text);
        }

        var generate = repo.Read(SkillPath("generate-code"));
        Assert.Contains("{testCasesDir}/{suite}/TC-{id}.md", generate); // 1. read the test case: steps and expected results
        Assert.Contains("Expected Result", generate);
        Assert.Contains("### 3b. Write the test with the TC-ID marker", generate); // 2. the traceability marker
        Assert.Contains("### 3c. Update the test case: `automated_by`", generate); // 3. automated_by, as the web bridge does
        Assert.Contains("spectra index --suite {suite}", generate);
        Assert.Contains("scan_patterns", generate);
        Assert.DoesNotContain("bellatrix web", generate);
    }

    [Fact]
    public void JavaApiTemplates_AreHonestAboutTheThinModule()
    {
        using var repo = new TempRepo();
        ApiOnly(repo, "java");

        Assert.Contains("**no** BDD-logging plugin", repo.Read(SkillPath("project-structure")));
        Assert.Contains("no assertion library of its own", repo.Read(SkillPath("assertions")));
        Assert.Contains("json-schema-validator", repo.Read(SkillPath("assertions")));
        Assert.Contains("has no BDD-logging plugin", repo.Read(SkillPath("bdd-logging")));
    }

    [Fact]
    public void TypeScript_DefaultSkipsApi_WithOneLine()
    {
        using var repo = new TempRepo();
        var (exit, _, errors) = CliHarness.Run(repo.Root, "init", "--agent", "claude", "--language", "typescript", "--no-interaction", "--json");

        Assert.Equal(0, exit);
        Assert.Single(Regex.Matches(errors, "api domain skipped: BELLATRIX TypeScript has no API module"));
        Assert.False(Directory.Exists(repo.Path(".claude/skills/bellatrix-api-requests")));
        Assert.False(repo.Exists(Generator));
    }

    [Fact]
    public void TypeScript_ExplicitApi_FailsAndWritesNothing()
    {
        using var repo = new TempRepo();
        var (exit, output, _) = CliHarness.Run(repo.Root, "init", "--agent", "claude", "--language", "typescript", "--domains", "api", "--no-interaction", "--json");

        Assert.Equal(2, exit);
        Assert.Contains("BELLATRIX TypeScript has no API module", output);
        Assert.False(Directory.Exists(repo.Path(".claude")));
        Assert.False(Directory.Exists(repo.Path(".bellatrix")));

        var (mixed, _, _) = CliHarness.Run(repo.Root, "init", "--agent", "claude", "--language", "typescript", "--domains", "web,api", "--no-interaction", "--json");
        Assert.Equal(2, mixed);
        Assert.False(Directory.Exists(repo.Path(".claude")));
    }

    [Fact]
    public void Default_ForCSharpAndJava_IncludesApi()
    {
        foreach (var language in new[] { "csharp", "java" })
        {
            using var repo = new TempRepo();
            var result = ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, language: language);

            Assert.Contains(result.emitted, p => p == SkillPath("requests"));
            Assert.Contains(result.emitted, p => p == Generator);
            Assert.Contains("api", result.domains);
        }
    }

    [Fact]
    public void Discovery_CSharp_FindsTheApiProject_ByReference()
    {
        using var repo = new TempRepo();
        repo.Write("src/Acme.ApiTests/Acme.ApiTests.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Bellatrix.API\" Version=\"1.0.0\" /></ItemGroup></Project>");

        var found = ProjectDiscovery.Find(repo.Root, "csharp");

        Assert.Equal(new[] { "api src/Acme.ApiTests/Acme.ApiTests.csproj" }, found.Select(c => $"{c.Domain} {c.Project.Path}"));
    }

    [Fact]
    public void Discovery_Java_FindsTheApiProject_ByArtifact()
    {
        using var repo = new TempRepo();
        repo.Write("acme-api-tests/pom.xml", """
            <project><groupId>com.acme</groupId><artifactId>acme-api-tests</artifactId>
              <dependencies><dependency><groupId>solutions.bellatrix</groupId><artifactId>bellatrix.api</artifactId><version>1.0</version></dependency></dependencies>
            </project>
            """);

        var found = ProjectDiscovery.Find(repo.Root, "java");

        Assert.Equal(new[] { "api acme-api-tests/pom.xml" }, found.Select(c => $"{c.Domain} {c.Project.Path}"));
    }

    [Fact]
    public void ProjectFlag_RecordsTheApiProject_InTheConfig()
    {
        using var repo = new TempRepo();
        repo.Write("src/Acme.ApiTests/Acme.ApiTests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Bellatrix.API\" Version=\"1.0.0\" /></ItemGroup></Project>");

        var (exit, _, _) = CliHarness.Run(repo.Root, "init", "--agent", "claude", "--language", "csharp", "--domains", "api",
            "--project", "api=src/Acme.ApiTests/Acme.ApiTests.csproj", "--no-interaction");

        Assert.Equal(0, exit);
        var config = BellatrixConfig.Load(repo.Root).Document!;
        Assert.Equal("src/Acme.ApiTests/Acme.ApiTests.csproj", config["domains"]!["api"]!["project"]!["path"]!.GetValue<string>());
    }
}

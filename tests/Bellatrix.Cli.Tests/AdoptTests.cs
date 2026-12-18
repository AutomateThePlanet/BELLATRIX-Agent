using System.Text.Json;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>bellatrix init --adopt</c>: initialize a repository that already has a BELLATRIX test project without touching its
/// code, and refuse (exit 2, nothing written) when the language, a test project or a supported test framework cannot be found.
/// </summary>
public class AdoptTests
{
    private const string NUnitProject =
        "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><RootNamespace>Shop.Tests</RootNamespace></PropertyGroup><ItemGroup>" +
        "<PackageReference Include=\"Bellatrix.Web\" Version=\"4.6.0.0\" /><PackageReference Include=\"NUnit\" Version=\"4.4.0\" /></ItemGroup></Project>";

    private static TempRepo Existing(string project = NUnitProject)
    {
        var repo = new TempRepo();
        repo.Write("Shop.sln", "Microsoft Visual Studio Solution File\n");
        repo.Write("Tests/Shop.Tests.csproj", project);
        repo.Write("Tests/LoginTests.cs", "namespace Shop.Tests;\npublic class LoginTests { }\n");
        return repo;
    }

    private static (int Exit, JsonElement Body, string Output) Adopt(TempRepo repo, params string[] extra)
    {
        var (exit, output, _) = CliHarness.Run(repo.Root, new[] { "init", "--adopt", "--agent", "claude", "--no-interaction", "--out", repo.Root }.Concat(extra).ToArray());
        var line = output.Split('\n').FirstOrDefault(l => l.StartsWith('{'));
        return (exit, line is null ? default : JsonDocument.Parse(line).RootElement, output);
    }

    private static string Refusal(TempRepo repo, params string[] extra)
    {
        var before = AddDomainTests.Tree(repo);

        var (exit, body, _) = Adopt(repo, extra);

        Assert.Equal(2, exit);
        Assert.Equal("adopt_refused", body.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(before, AddDomainTests.Tree(repo)); // nothing written: no config, manifest, skill or host file
        return body.GetProperty("error").GetProperty("message").GetString()!;
    }

    // ---------------------------------------------------------------- success

    [Fact]
    public void Adopt_CSharpProject_ScaffoldsOnlyItsDomains_AndNeverTouchesTheCode()
    {
        using var repo = Existing();
        var before = AddDomainTests.Tree(repo);

        var (exit, body, _) = Adopt(repo);

        Assert.Equal(0, exit);
        var adopt = body.GetProperty("adopt");
        Assert.Equal("csharp", adopt.GetProperty("language").GetString());
        var project = Assert.Single(adopt.GetProperty("projects").EnumerateArray());
        Assert.Equal("web", project.GetProperty("domain").GetString());
        Assert.Equal("Tests/Shop.Tests.csproj", project.GetProperty("path").GetString());
        Assert.Equal("NUnit", project.GetProperty("testFramework").GetString());
        Assert.Equal(new[] { "web" }, body.GetProperty("domains").EnumerateArray().Select(d => d.GetString())); // not desktop, mobile or api

        // Every pre-existing file is byte-identical; everything new is under .bellatrix/, .claude/ or is the one host file.
        var after = AddDomainTests.Tree(repo);
        foreach (var (path, hash) in before)
        {
            Assert.Equal(hash, after[path]);
        }

        var added = after.Keys.Except(before.Keys).ToArray();
        Assert.NotEmpty(added);
        Assert.All(added, path => Assert.True(
            path.StartsWith(".bellatrix/", StringComparison.Ordinal) || path.StartsWith(".claude/", StringComparison.Ordinal) || path == "CLAUDE.md", path));
        Assert.Equal("Tests/Shop.Tests.csproj", JsonDocument.Parse(repo.Read(".bellatrix/config.json")).RootElement
            .GetProperty("domains").GetProperty("web").GetProperty("project").GetProperty("path").GetString());
    }

    [Fact]
    public void Adopt_DryRun_ReportsEverything_AndWritesNothing()
    {
        using var repo = Existing();
        var before = AddDomainTests.Tree(repo);

        var (exit, body, _) = Adopt(repo, "--dry-run");

        Assert.Equal(0, exit);
        Assert.True(body.GetProperty("dryRun").GetBoolean());
        Assert.Equal("web", body.GetProperty("adopt").GetProperty("projects")[0].GetProperty("domain").GetString());
        Assert.NotEmpty(body.GetProperty("plan").EnumerateArray());
        Assert.Equal(before, AddDomainTests.Tree(repo));
    }

    [Fact]
    public void Adopt_WithDomainsNamingOneThatHasAProject_AdoptsIt()
    {
        using var repo = Existing();

        var (exit, body, _) = Adopt(repo, "--domains", "web");

        Assert.Equal(0, exit);
        Assert.Equal(new[] { "web" }, body.GetProperty("domains").EnumerateArray().Select(d => d.GetString()));
    }

    [Fact]
    public void Adopt_ProjectWithSeveralDomains_AdoptsEachOfThem()
    {
        using var repo = Existing(
            "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Bellatrix.Web\" Version=\"4.6.0.0\" /><PackageReference Include=\"Bellatrix.API\" Version=\"4.6.0.0\" />" +
            "<PackageReference Include=\"MSTest.TestFramework\" Version=\"4.0.2\" /></ItemGroup></Project>");

        var (exit, body, _) = Adopt(repo);

        Assert.Equal(0, exit);
        Assert.Equal(new[] { "web", "api" }, body.GetProperty("domains").EnumerateArray().Select(d => d.GetString()).OrderByDescending(d => d == "web"));
        Assert.All(body.GetProperty("adopt").GetProperty("projects").EnumerateArray(), p => Assert.Equal("MSTest", p.GetProperty("testFramework").GetString()));
    }

    [Fact]
    public void Adopt_JavaProject_DetectsJavaAndJUnit5_OrTestNG()
    {
        const string pom = "<project><artifactId>shop-tests</artifactId><dependencies>" +
                           "<dependency><groupId>solutions.bellatrix</groupId><artifactId>bellatrix.web</artifactId><version>1.0</version></dependency>" +
                           "<dependency><groupId>{0}</groupId><artifactId>{1}</artifactId></dependency></dependencies></project>";
        using var junit = new TempRepo();
        junit.Write("pom.xml", string.Format(pom, "org.junit.jupiter", "junit-jupiter"));
        using var testng = new TempRepo();
        testng.Write("pom.xml", string.Format(pom, "org.testng", "testng"));

        var j = Adopt(junit);
        var t = Adopt(testng);

        Assert.Equal(0, j.Exit);
        Assert.Equal("java", j.Body.GetProperty("adopt").GetProperty("language").GetString());
        Assert.Equal("JUnit 5", j.Body.GetProperty("adopt").GetProperty("projects")[0].GetProperty("testFramework").GetString());
        Assert.Equal(0, t.Exit);
        Assert.Equal("TestNG", t.Body.GetProperty("adopt").GetProperty("projects")[0].GetProperty("testFramework").GetString());
    }

    [Fact]
    public void Adopt_TypeScriptProject_DetectsPlaywright()
    {
        using var repo = new TempRepo();
        repo.Write("package.json", "{ \"name\": \"shop-tests\", \"devDependencies\": { \"@bellatrix/web\": \"^0.1.0\", \"@playwright/test\": \"^1.50.0\" } }");

        var (exit, body, _) = Adopt(repo);

        Assert.Equal(0, exit);
        Assert.Equal("typescript", body.GetProperty("adopt").GetProperty("language").GetString());
        Assert.Equal("playwright", body.GetProperty("adopt").GetProperty("projects")[0].GetProperty("testFramework").GetString());
    }

    // ---------------------------------------------------------------- refusals

    [Fact]
    public void Adopt_RefusesWhenThereIsNoBellatrixProject_AndDoesNotFallBackToCSharp()
    {
        using var repo = new TempRepo();
        repo.Write("README.md", "# nothing here\n");

        var message = Refusal(repo);

        Assert.Contains("No BELLATRIX test project found", message);
        Assert.Contains("Bellatrix.Desktop/Web/Playwright/Mobile/API", message); // what it looked for
    }

    [Fact]
    public void Adopt_RefusesAProjectWithoutBellatrix()
    {
        using var repo = Existing("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"NUnit\" Version=\"4.4.0\" /></ItemGroup></Project>");

        Assert.Contains("No BELLATRIX test project found", Refusal(repo));
    }

    [Theory]
    [InlineData("<PackageReference Include=\"xunit\" Version=\"2.9.0\" />", "xUnit")]
    [InlineData("", "No test framework found")]
    public void Adopt_RefusesAnUnsupportedOrUndetectableTestFramework_AndNamesIt(string reference, string expected)
    {
        using var repo = Existing("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Bellatrix.Web\" Version=\"4.6.0.0\" />" + reference + "</ItemGroup></Project>");

        var message = Refusal(repo);

        Assert.Contains(expected, message);
        Assert.Contains("NUnit or MSTest", message);
    }

    [Fact]
    public void Adopt_RefusesANamedDomainThatHasNoProject()
    {
        using var repo = Existing();

        var message = Refusal(repo, "--domains", "web,api");

        Assert.Contains("api", message);
        Assert.Contains("--project", message);
    }

    [Fact]
    public void Adopt_RefusesWhenSeveralLanguagesHaveProjects_UnlessOneIsNamed()
    {
        using var repo = Existing();
        repo.Write("web/package.json", "{ \"devDependencies\": { \"@bellatrix/web\": \"^0.1.0\", \"vitest\": \"^3.0.0\" } }");

        Assert.Contains("several languages", Refusal(repo));

        var (exit, body, _) = Adopt(repo, "--language", "typescript");
        Assert.Equal(0, exit);
        Assert.Equal("vitest", body.GetProperty("adopt").GetProperty("projects")[0].GetProperty("testFramework").GetString());
    }

    [Fact]
    public void Adopt_CannotBeCombinedWithATemplateSource()
    {
        using var repo = Existing();
        repo.Write("my-templates/core/x/y.md", "x");

        var (exit, output, _) = CliHarness.Run(repo.Root, "init", "--adopt", "--template-source", repo.Path("my-templates"), "--agent", "claude", "--out", repo.Root);

        Assert.Equal(2, exit);
        Assert.Contains("--adopt applies to the built-in", output);
    }

    // ---------------------------------------------------------------- the detector

    [Theory]
    [InlineData("csharp", "<PackageReference Include=\"NUnit3TestAdapter\" Version=\"5\" />", "NUnit", "")]
    [InlineData("csharp", "<PackageReference Include=\"MSTest.TestAdapter\" Version=\"4\" />", "MSTest", "")]
    [InlineData("csharp", "<PackageReference Include=\"NUnit\" /><PackageReference Include=\"MSTest.TestFramework\" />", "NUnit+MSTest", "")]
    [InlineData("csharp", "<PackageReference Include=\"xunit.v3\" />", "", "xUnit")]
    [InlineData("java", "<artifactId>junit-jupiter-params</artifactId>", "JUnit 5", "")]
    [InlineData("java", "testImplementation 'org.testng:testng:7.10.2'", "TestNG", "")]
    [InlineData("java", "<artifactId>junit</artifactId>", "", "JUnit 4")]
    [InlineData("typescript", "{ \"devDependencies\": { \"vitest\": \"^3\" } }", "vitest", "")]
    [InlineData("typescript", "{ \"dependencies\": { \"mocha\": \"^11\" } }", "", "mocha")]
    public void TestFrameworkDetector_ReadsTheProjectFile(string language, string content, string supported, string unsupported)
    {
        using var repo = new TempRepo();
        var file = language switch { "csharp" => "My.csproj", "java" => "pom.xml", _ => "package.json" };
        repo.Write(file, content);

        var result = TestFrameworkDetector.Detect(repo.Root, language, file);

        Assert.Equal(supported, result.Name);
        Assert.Equal(unsupported, string.Join("+", result.Unsupported));
    }
}

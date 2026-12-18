using System.Text.Json.Nodes;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>What <see cref="FrameworkDetector"/> reads from a project (files only) and how it compares with a pin.</summary>
public class FrameworkDetectorTests
{
    private const string Sha = "c29bdd943b46f4a245ff1eed39e5d5502d356512";
    private const string OtherSha = "1111111111111111111111111111111111111111";

    private static void Submodule(TempRepo repo, string head, params string[] packedRefs)
    {
        repo.Write(".gitmodules", "[submodule \"BELLATRIX\"]\n\tpath = lib/BELLATRIX\n\turl = https://github.com/" + "AutomateThePlanet/" + "BELLATRIX" + ".git\n");
        repo.Write("lib/BELLATRIX/.git", "gitdir: ../../.git/modules/lib/BELLATRIX\n");
        repo.Write(".git/modules/lib/BELLATRIX/HEAD", head + "\n");
        if (packedRefs.Length > 0)
        {
            repo.Write(".git/modules/lib/BELLATRIX/packed-refs", "# pack-refs with: peeled fully-peeled sorted\n" + string.Join("\n", packedRefs) + "\n");
        }
    }

    private static void CsProject(TempRepo repo, string items)
        => repo.Write("Tests/My.Tests.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{items}</ItemGroup></Project>");

    [Fact]
    public void Submodule_ReadsTheCheckedOutCommitAndItsTags_FromTheGitFiles()
    {
        using var repo = new TempRepo();
        Submodule(repo, Sha, $"{OtherSha} refs/tags/4.5.0.0", $"{Sha} refs/tags/4.6.0.0", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa refs/tags/4.7.0.0", $"^{Sha}");
        CsProject(repo, "<PackageReference Include=\"Bellatrix.Web\" Version=\"1.0.0\" />");

        var detection = FrameworkDetector.Detect(repo.Root, "csharp", "Tests/My.Tests.csproj");

        Assert.Equal("submodule", detection.Kind); // a submodule wins over a package reference
        Assert.Equal(Sha, detection.Sha);
        Assert.Equal(new[] { "4.6.0.0", "4.7.0.0" }, detection.Tags); // a lightweight tag and an annotated one (peeled line)
        Assert.Equal($"submodule@{Sha}+4.6.0.0+4.7.0.0", detection.Detected);
    }

    [Fact]
    public void Submodule_FollowsABranchHeadThroughALooseRef()
    {
        using var repo = new TempRepo();
        Submodule(repo, "ref: refs/heads/main");
        repo.Write(".git/modules/lib/BELLATRIX/refs/heads/main", Sha + "\n");
        repo.Write(".git/modules/lib/BELLATRIX/refs/tags/v1", Sha + "\n");
        CsProject(repo, "");

        var detection = FrameworkDetector.Detect(repo.Root, "csharp", "Tests/My.Tests.csproj");

        Assert.Equal(Sha, detection.Sha);
        Assert.Equal(new[] { "v1" }, detection.Tags);
    }

    [Fact]
    public void Submodule_OfAnotherRepository_IsNotTheFramework()
    {
        using var repo = new TempRepo();
        Submodule(repo, Sha);
        repo.Write(".gitmodules", "[submodule \"x\"]\n\tpath = lib/BELLATRIX\n\turl = https://example.test/team/Other-Repo.git\n");
        CsProject(repo, "");

        Assert.Equal("unknown", FrameworkDetector.Detect(repo.Root, "csharp", "Tests/My.Tests.csproj").Kind);
    }

    [Fact]
    public void NestedClone_ReferencedByAProjectReference_IsReadLikeASubmodule()
    {
        using var repo = new TempRepo();
        repo.Write("vendor/BELLATRIX/.git/HEAD", Sha + "\n");
        CsProject(repo, "<ProjectReference Include=\"..\\vendor\\BELLATRIX\\src\\Bellatrix.Web\\Bellatrix.Web.csproj\" />");

        var detection = FrameworkDetector.Detect(repo.Root, "csharp", "Tests/My.Tests.csproj");

        Assert.Equal("submodule", detection.Kind);
        Assert.Equal(Sha, detection.Sha);
    }

    [Fact]
    public void CSharpPackage_VersionFromTheProjectOrCentralPackageManagement()
    {
        using var inline = new TempRepo();
        CsProject(inline, "<PackageReference Include=\"Bellatrix.Web\" Version=\"4.6.0.0\" />");
        Assert.Equal("package:Bellatrix.Web@4.6.0.0", FrameworkDetector.Detect(inline.Root, "csharp", "Tests/My.Tests.csproj").Detected);

        using var central = new TempRepo();
        CsProject(central, "<PackageReference Include=\"Bellatrix.API\" />");
        central.Write("Directory.Packages.props", "<Project><ItemGroup><PackageVersion Include=\"Bellatrix.API\" Version=\"4.5.1.0\" /></ItemGroup></Project>");
        Assert.Equal("package:Bellatrix.API@4.5.1.0", FrameworkDetector.Detect(central.Root, "csharp", "Tests/My.Tests.csproj").Detected);
    }

    [Fact]
    public void JavaPackage_PlainAndPropertyVersions_AndGradle()
    {
        using var pom = new TempRepo();
        pom.Write("pom.xml", "<project><properties><bellatrix.version>1.0</bellatrix.version></properties><dependencies>" +
                             "<dependency><groupId>solutions.bellatrix</groupId><artifactId>bellatrix.web</artifactId><version>${bellatrix.version}</version></dependency>" +
                             "</dependencies></project>");
        Assert.Equal("package:bellatrix.web@1.0", FrameworkDetector.Detect(pom.Root, "java", "pom.xml").Detected);

        using var gradle = new TempRepo();
        gradle.Write("build.gradle", "dependencies { testImplementation 'solutions.bellatrix:bellatrix.api:1.0' }");
        Assert.Equal("package:bellatrix.api@1.0", FrameworkDetector.Detect(gradle.Root, "java", "build.gradle").Detected);
    }

    [Fact]
    public void TypeScriptPackage_VersionFromPackageJson()
    {
        using var repo = new TempRepo();
        repo.Write("package.json", "{ \"name\": \"my-tests\", \"devDependencies\": { \"@bellatrix/web\": \"^0.1.0\" } }");

        Assert.Equal("package:@bellatrix/web@^0.1.0", FrameworkDetector.Detect(repo.Root, "typescript", "package.json").Detected);
    }

    [Fact]
    public void NothingToGoOn_IsUnknown()
    {
        using var repo = new TempRepo();
        CsProject(repo, "<PackageReference Include=\"NUnit\" Version=\"4.4.0\" />");

        var detection = FrameworkDetector.Detect(repo.Root, "csharp", "Tests/My.Tests.csproj");

        Assert.Equal("unknown", detection.Detected);
        Assert.Equal("unknown", FrameworkDetector.Status(detection, Sha));
    }

    [Theory]
    [InlineData("submodule", Sha, "", Sha, "", "match")] // a commit pin is compared as it is
    [InlineData("submodule", OtherSha, "", Sha, "", "differs")]
    [InlineData("submodule", Sha, "", "4.7.1.0", Sha, "match")] // a tag pin: the commit the tag names in the clone
    [InlineData("submodule", Sha, "", "v0.1.0", Sha, "match")]
    [InlineData("submodule", Sha, "", "4.7.1.0", OtherSha, "differs")]
    [InlineData("submodule", Sha, "", "4.7.1.0", "", "unknown")] // git missing or the tag absent: cannot tell, never "differs"
    [InlineData("package", "", "1.0", "4.7.1.0", "", "unknown")] // Java artifact 1.0 is not a release tag
    [InlineData("package", "", "4.7.1.0", "4.7.1.0", "", "match")]
    [InlineData("package", "", "4.6.0.0", Sha, "", "unknown")]
    [InlineData("unknown", "", "", Sha, "", "unknown")]
    public void Status_ComparesWithThePin(string kind, string sha, string version, string pin, string resolvedCommit, string expected)
    {
        var detection = kind == "submodule"
            ? new FrameworkDetection(kind, "x", sha, Array.Empty<string>(), null, "clone")
            : new FrameworkDetection(kind, "x", null, Array.Empty<string>(), version.Length > 0 ? version : null);

        Assert.Equal(expected, FrameworkDetector.Status(detection, pin, (_, _) => resolvedCommit.Length > 0 ? resolvedCommit : null));
    }

    [Fact]
    public void Status_ACommitPin_NeverAsksGit()
    {
        var detection = new FrameworkDetection("submodule", "x", Sha, Array.Empty<string>(), null, "clone");

        Assert.Equal("match", FrameworkDetector.Status(detection, Sha, (_, _) => throw new InvalidOperationException("git must not run for a commit pin")));
    }

    [Fact]
    public void Rows_UseTheConfigProjects_OneRowPerProject()
    {
        using var repo = new TempRepo();
        CsProject(repo, "<PackageReference Include=\"Bellatrix.Web\" Version=\"4.6.0.0\" /><PackageReference Include=\"Bellatrix.API\" Version=\"4.6.0.0\" />");
        var config = JsonNode.Parse("{\"version\":1,\"testCasesDir\":\"test-cases\",\"domains\":{" +
                                    "\"web\":{\"project\":{\"path\":\"Tests/My.Tests.csproj\",\"name\":\"My.Tests\",\"buildCommand\":\"dotnet build\"}}," +
                                    "\"api\":{\"project\":{\"path\":\"Tests/My.Tests.csproj\",\"name\":\"My.Tests\",\"buildCommand\":\"dotnet build\"}}}}")!.AsObject();

        var rows = FrameworkDetector.Rows(repo.Root, "csharp", config);

        var row = Assert.Single(rows);
        Assert.Equal(new[] { "api", "web" }, row.domains.OrderBy(d => d, StringComparer.Ordinal));
        Assert.Equal("Tests/My.Tests.csproj", row.project);
        Assert.Equal(FrameworkPins.RefFor("csharp"), row.templatePin);
    }
}

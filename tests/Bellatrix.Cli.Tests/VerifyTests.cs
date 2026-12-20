using System.Text.Json;
using Bellatrix.Cli.Commands;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>bellatrix verify</c>: exit 0 for a consistent project, 1 with a report otherwise; read-only and offline; warnings fail
/// only with <c>--strict</c>.
/// </summary>
public class VerifyTests
{
    private const string WebSkill = ".claude/skills/bellatrix-web-components/SKILL.md";
    private const string Manifest = ".bellatrix/manifest.claude.json";

    private static readonly string Pin = FrameworkPins.RefFor("csharp")!;

    // The C# pin is a release tag (a commit only between releases): a tag is resolved with git in the framework clone, so then
    // the clone is a real repository whose first commit carries the tag; a commit pin needs only the HEAD file.
    private static readonly bool PinIsCommit = System.Text.RegularExpressions.Regex.IsMatch(Pin, "^[0-9a-f]{40}$");

    private static void FrameworkClone(TempRepo repo, string head)
    {
        if (PinIsCommit)
        {
            repo.Write("vendor/BELLATRIX/.git/HEAD", (head.Length > 0 ? head : Pin) + "\n");
            return;
        }

        var clone = repo.Path("vendor/BELLATRIX");
        Directory.CreateDirectory(clone);
        FrameworkTagPinTests.Git(clone, "init", "-q");
        repo.Write("vendor/BELLATRIX/a.txt", "one");
        FrameworkTagPinTests.Git(clone, "add", "a.txt");
        FrameworkTagPinTests.Git(clone, "commit", "-q", "-m", "first");
        FrameworkTagPinTests.Git(clone, "tag", "-a", Pin, "-m", "release");
        if (head.Length > 0)
        {
            repo.Write("vendor/BELLATRIX/a.txt", "two");
            FrameworkTagPinTests.Git(clone, "commit", "-q", "-a", "-m", "second");
        }

        FrameworkTagPinTests.Git(clone, "checkout", "-q", "--detach"); // HEAD holds the commit, as in a submodule
    }

    /// <summary>The commit the pin means in this project's framework clone.</summary>
    private static string PinCommit(TempRepo repo)
        => PinIsCommit ? Pin : FrameworkTagPinTests.Git(repo.Path("vendor/BELLATRIX"), "rev-parse", Pin + "^{commit}");

    /// <summary>The commit a clone made with a non-empty <c>head</c> is at.</summary>
    private static string AnotherCommit(TempRepo repo, string head)
        => PinIsCommit ? head : FrameworkTagPinTests.Git(repo.Path("vendor/BELLATRIX"), "rev-parse", "HEAD");

    /// <summary>A test project that references a nested BELLATRIX clone at <paramref name="head"/>, scaffolded for web.</summary>
    private static TempRepo Project(string agents = "claude", string head = "", string domains = "web")
    {
        var repo = new TempRepo();
        FrameworkClone(repo, head);
        repo.Write("Tests/My.Tests.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"..\\vendor\\BELLATRIX\\src\\Bellatrix.Web\\Bellatrix.Web.csproj\" />" +
            "<ProjectReference Include=\"..\\vendor\\BELLATRIX\\src\\Bellatrix.API\\Bellatrix.API.csproj\" /></ItemGroup></Project>");
        var (exit, _, _) = CliHarness.Run(repo.Root, "init", "--agent", agents, "--language", "csharp", "--domains", domains, "--no-interaction", "--out", repo.Root);
        Assert.Equal(0, exit);
        return repo;
    }

    private static (int Exit, JsonElement Body) Verify(TempRepo repo, params string[] extra)
    {
        var (exit, output, _) = CliHarness.Run(repo.Root, new[] { "verify", "--out", repo.Root }.Concat(extra).ToArray());
        return (exit, JsonDocument.Parse(output).RootElement);
    }

    private static JsonElement Details(JsonElement body) => body.GetProperty("error").GetProperty("details");

    private static string[] Kinds(JsonElement findings) => findings.EnumerateArray().Select(f => f.GetProperty("kind").GetString()!).ToArray();

    private static JsonElement Finding(JsonElement findings, string kind, string? path = null)
        => findings.EnumerateArray().Single(f => f.GetProperty("kind").GetString() == kind
                                                 && (path is null || f.GetProperty("path").GetString() == path));

    // ---------------------------------------------------------------- consistent

    [Fact]
    public void CleanProject_ExitsZero_WithNoWarnings_AndTheFrameworkMatching()
    {
        using var repo = Project();

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit);
        Assert.True(body.GetProperty("ok").GetBoolean());
        Assert.Empty(body.GetProperty("warnings").EnumerateArray());
        var agent = Assert.Single(body.GetProperty("agents").EnumerateArray());
        Assert.Equal("claude", agent.GetProperty("agent").GetString());
        Assert.Equal("csharp", agent.GetProperty("language").GetString());
        Assert.Equal(new[] { "web" }, agent.GetProperty("domains").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal(CliRunner.Version, agent.GetProperty("cli").GetString());
        Assert.Equal(Pin, agent.GetProperty("templatePin").GetString());
        var files = agent.GetProperty("files");
        Assert.True(files.GetProperty("recorded").GetInt32() > 0);
        Assert.Equal(files.GetProperty("recorded").GetInt32(), files.GetProperty("ok").GetInt32());
        var row = Assert.Single(body.GetProperty("framework").EnumerateArray());
        Assert.Equal("match", row.GetProperty("status").GetString());
        Assert.Equal(Pin, row.GetProperty("templatePin").GetString());
        Assert.StartsWith("submodule@" + PinCommit(repo), row.GetProperty("detected").GetString());
    }

    [Fact]
    public void CleanProject_PassesStrictToo()
    {
        using var repo = Project();

        Assert.Equal(0, Verify(repo, "--strict").Exit);
    }

    [Fact]
    public void Verify_IsReadOnly_EvenWhenEverythingIsBroken()
    {
        using var repo = Project();
        repo.Write(WebSkill, repo.Read(WebSkill) + "\nmine\n");
        File.Delete(repo.Path(".claude/skills/bellatrix-web-app-services/SKILL.md"));
        repo.Write(".claude/skills/bellatrix-hand-written/SKILL.md", "x");
        var before = AddDomainTests.Tree(repo);

        var (exit, _) = Verify(repo);

        Assert.Equal(1, exit);
        Assert.Equal(before, AddDomainTests.Tree(repo)); // no manifest, config, session store or host-file change
    }

    // ---------------------------------------------------------------- what is wrong, and how bad

    [Fact]
    public void NotInitialized_IsAnError()
    {
        using var repo = new TempRepo();

        var (exit, output, _) = CliHarness.Run(repo.Root, "verify", "--out", repo.Root);

        Assert.Equal(1, exit);
        Assert.Contains("not_initialized", output);
        Assert.Empty(Directory.GetFileSystemEntries(repo.Root));
    }

    [Fact]
    public void MissingFile_IsAProblem()
    {
        using var repo = Project();
        const string gone = ".claude/skills/bellatrix-web-app-services/SKILL.md";
        File.Delete(repo.Path(gone));

        var (exit, body) = Verify(repo);

        Assert.Equal(1, exit);
        Assert.Equal("verify_failed", body.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(new[] { "claude" }, Finding(Details(body).GetProperty("problems"), "missing", gone).GetProperty("agents").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(1, Details(body).GetProperty("agents")[0].GetProperty("files").GetProperty("missing").GetInt32());
    }

    [Fact]
    public void FileYouEdited_IsAWarning_ExitZero_AndStrictFails()
    {
        using var repo = Project();
        repo.Write(WebSkill, repo.Read(WebSkill) + "\nmine\n");

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit);
        Assert.Equal("modified", Assert.Single(body.GetProperty("warnings").EnumerateArray()).GetProperty("kind").GetString());
        Assert.Equal(1, body.GetProperty("agents")[0].GetProperty("files").GetProperty("modified").GetInt32());

        var (strictExit, strictBody) = Verify(repo, "--strict");

        Assert.Equal(1, strictExit);
        Assert.Empty(Details(strictBody).GetProperty("problems").EnumerateArray());
        Assert.Equal(WebSkill, Finding(Details(strictBody).GetProperty("warnings"), "modified").GetProperty("path").GetString());
    }

    [Fact]
    public void FileFromAnOlderTemplate_IsOutdated_NotModified()
    {
        using var repo = Project();
        repo.Write(WebSkill, "an older template\n");
        var manifest = ScaffoldManifest.Load(repo.Path(Manifest));
        manifest.Files.Single(f => f.Path == WebSkill).Sha256 = ScaffoldManifest.Sha256Hex(System.Text.Encoding.UTF8.GetBytes("an older template\n"));
        manifest.Save(repo.Path(Manifest));

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit);
        Assert.Equal("outdated", Assert.Single(body.GetProperty("warnings").EnumerateArray()).GetProperty("kind").GetString());
    }

    [Fact]
    public void HandWrittenScaffold_IsAProblem_ButYourOwnFoldersAreNot()
    {
        using var repo = Project();
        repo.Write(".claude/skills/bellatrix-web-my-recipe/SKILL.md", "written by hand");
        repo.Write(".claude/skills/our-own-skill/SKILL.md", "ours");

        var (exit, body) = Verify(repo);

        Assert.Equal(1, exit);
        var problem = Assert.Single(Details(body).GetProperty("problems").EnumerateArray());
        Assert.Equal("extra", problem.GetProperty("kind").GetString());
        Assert.Equal(".claude/skills/bellatrix-web-my-recipe", problem.GetProperty("path").GetString());
    }

    [Fact]
    public void FileAtAScaffoldPath_NoManifestRecords_IsAProblem()
    {
        using var repo = Project();
        var manifest = ScaffoldManifest.Load(repo.Path(Manifest));
        manifest.Files.RemoveAll(f => f.Path == WebSkill);
        manifest.Save(repo.Path(Manifest));
        repo.Write(WebSkill, "mine\n");

        var (exit, body) = Verify(repo);

        Assert.Equal(1, exit);
        Assert.Equal("unrecorded", Finding(Details(body).GetProperty("problems"), "unrecorded", WebSkill).GetProperty("kind").GetString());
    }

    [Fact]
    public void ConfigNamingADomainThatIsNotInstalled_IsAProblem_WithTheCommandToFixIt()
    {
        using var repo = Project();
        var config = System.Text.Json.Nodes.JsonNode.Parse(repo.Read(".bellatrix/config.json"))!.AsObject();
        config["domains"]!["api"] = System.Text.Json.Nodes.JsonNode.Parse(
            "{\"project\":{\"path\":\"Tests/My.Tests.csproj\",\"name\":\"My.Tests\",\"buildCommand\":\"dotnet build\"}}");
        repo.Write(".bellatrix/config.json", config.ToJsonString());

        var (exit, body) = Verify(repo);

        Assert.Equal(1, exit);
        var problem = Finding(Details(body).GetProperty("problems"), "domain-not-installed");
        Assert.Contains("bellatrix add-domain api", problem.GetProperty("message").GetString());
    }

    [Fact]
    public void ConfigMissingOrInvalid_IsAProblem()
    {
        using var missing = Project();
        File.Delete(missing.Path(".bellatrix/config.json"));
        Assert.Contains("config-missing", Kinds(Details(Verify(missing).Body).GetProperty("problems")));

        using var invalid = Project();
        invalid.Write(".bellatrix/config.json", "{ not json");
        Assert.Contains("config-invalid", Kinds(Details(Verify(invalid).Body).GetProperty("problems")));
    }

    [Fact]
    public void UnreadableManifest_IsAProblem_NotACrash()
    {
        using var repo = Project();
        repo.Write(Manifest, "{ not json");

        var (exit, body) = Verify(repo);

        Assert.Equal(1, exit);
        Assert.Equal("manifest-unreadable", Assert.Single(Details(body).GetProperty("problems").EnumerateArray()).GetProperty("kind").GetString());
    }

    [Fact]
    public void LineMissingFromTheHostFile_IsAWarning()
    {
        using var repo = Project();
        File.WriteAllText(repo.Path("CLAUDE.md"), "# My project\n");

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit);
        Assert.Equal("CLAUDE.md", Finding(body.GetProperty("warnings"), "host-file").GetProperty("path").GetString());
    }

    // ---------------------------------------------------------------- manifests of several agents

    [Fact]
    public void AgentsThatDisagreeOnDomains_AreReportedPerAgent()
    {
        using var repo = Project("claude,cursor");
        Assert.Equal(0, CliHarness.Run(repo.Root, "add-domain", "api", "--agent", "cursor", "--out", repo.Root).Exit);

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit); // a warning
        var agents = body.GetProperty("agents").EnumerateArray().ToDictionary(a => a.GetProperty("agent").GetString()!);
        Assert.Equal(new[] { "web" }, agents["claude"].GetProperty("domains").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal(new[] { "web", "api" }, agents["cursor"].GetProperty("domains").EnumerateArray().Select(d => d.GetString()));
        var disagree = Finding(body.GetProperty("warnings"), "manifests-disagree");
        Assert.Contains("claude=web", disagree.GetProperty("message").GetString());
        Assert.Contains("cursor=web,api", disagree.GetProperty("message").GetString());
        Assert.Equal(1, Verify(repo, "--strict").Exit);
    }

    [Fact]
    public void AgentFlag_LimitsTheReport_AndAnAgentWithoutAManifestIsAUsageError()
    {
        using var repo = Project("claude,cursor");

        var (exit, body) = Verify(repo, "--agent", "cursor");

        Assert.Equal(0, exit);
        Assert.Equal(new[] { "cursor" }, body.GetProperty("agents").EnumerateArray().Select(a => a.GetProperty("agent").GetString()));
        Assert.Equal(2, CliHarness.Run(repo.Root, "verify", "--agent", "codex", "--out", repo.Root).Exit);
    }

    [Fact]
    public void ManifestsOfDifferentLanguages_AreAProblem()
    {
        using var repo = Project("claude,cursor");
        var manifest = ScaffoldManifest.Load(repo.Path(".bellatrix/manifest.cursor.json"));
        manifest.Language = "java";
        manifest.Save(repo.Path(".bellatrix/manifest.cursor.json"));

        var (exit, body) = Verify(repo);

        Assert.Equal(1, exit);
        Assert.Contains("language-mismatch", Kinds(Details(body).GetProperty("problems")));
    }

    [Fact]
    public void ManifestFromAnOlderBellatrix_IsAWarning_NotAProblem()
    {
        using var repo = Project();
        var files = JsonDocument.Parse(repo.Read(Manifest)).RootElement.GetProperty("files").GetRawText();
        repo.Write(Manifest, $"{{ \"version\": \"2.5\", \"target\": \"claude\", \"language\": \"csharp\", \"files\": {files} }}");

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit);
        Assert.Contains("manifest-old", Kinds(body.GetProperty("warnings")));
    }

    // ---------------------------------------------------------------- framework version

    [Fact]
    public void FrameworkAtAnotherCommit_Differs_IsAWarning_WithDetectedAndPin()
    {
        const string other = "1111111111111111111111111111111111111111";
        using var repo = Project(head: other);

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit);
        var warning = Finding(body.GetProperty("warnings"), "framework-differs");
        Assert.Contains(AnotherCommit(repo, other), warning.GetProperty("message").GetString());
        Assert.Contains(Pin, warning.GetProperty("message").GetString());
        Assert.Equal("differs", body.GetProperty("framework")[0].GetProperty("status").GetString());
        Assert.DoesNotContain("framework-unknown", Kinds(body.GetProperty("warnings")));
        Assert.Equal(1, Verify(repo, "--strict").Exit);
    }

    [Fact]
    public void FrameworkThatCannotBeTold_IsUnknown_AndReportedSeparatelyFromDiffers()
    {
        using var repo = new TempRepo();
        repo.Write("Tests/My.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Bellatrix.Web\" Version=\"4.5.1.0\" /></ItemGroup></Project>");
        CliHarness.Run(repo.Root, "init", "--agent", "claude", "--language", "csharp", "--domains", "web", "--no-interaction", "--out", repo.Root);

        var (exit, body) = Verify(repo);

        Assert.Equal(0, exit);
        var warning = Finding(body.GetProperty("warnings"), "framework-unknown");
        Assert.Contains("package:Bellatrix.Web@4.5.1.0", warning.GetProperty("message").GetString());
        Assert.DoesNotContain("framework-differs", Kinds(body.GetProperty("warnings")));
        Assert.Equal("unknown", body.GetProperty("framework")[0].GetProperty("status").GetString());
    }

    [Fact]
    public void Verify_NeverOpensTheNetwork_OrTheSessionStore()
    {
        using var repo = Project();

        Verify(repo);

        Assert.False(repo.Exists(".bellatrix/sessions.db"));
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using Bellatrix.Cli.Commands;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>bellatrix add-domain &lt;domain&gt;</c>: init narrowed to one domain, for the agents in the manifests, with the ownership
/// rules of init and a refusal (exit 3, nothing written) when its own files collide with files that are not BELLATRIX's.
/// </summary>
public class AddDomainTests
{
    private static string[] Init(string root, string agents, string domains, params string[] extra)
        => new[] { "init", "--agent", agents, "--language", "csharp", "--domains", domains, "--no-interaction", "--out", root }.Concat(extra).ToArray();

    private static (int Exit, JsonElement Json, string Errors) Run(TempRepo repo, params string[] args)
    {
        var (exit, output, errors) = CliHarness.Run(repo.Root, args);
        return (exit, string.IsNullOrWhiteSpace(output) ? default : JsonDocument.Parse(output).RootElement, errors);
    }

    /// <summary>Every file under the repository, with a hash of its content.</summary>
    internal static SortedDictionary<string, string> Tree(TempRepo repo)
        => new(Directory.EnumerateFiles(repo.Root, "*", SearchOption.AllDirectories).ToDictionary(
            f => Path.GetRelativePath(repo.Root, f).Replace('\\', '/'),
            f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))), StringComparer.Ordinal);

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    [Theory]
    [InlineData("banana")]
    [InlineData("web,banana")]
    public void Init_WithAnUnknownDomain_IsAUsageError_Exit2_AndWritesNothing(string domains)
    {
        using var repo = new TempRepo();

        foreach (var extra in new[] { Array.Empty<string>(), new[] { "--dry-run" } }) // the same answer as add-domain gives
        {
            var (exit, result, _) = Run(repo, Init(repo.Root, "claude", domains, extra));

            Assert.Equal(2, exit);
            Assert.Equal("usage", result.GetProperty("error").GetProperty("code").GetString());
            Assert.Contains("banana", result.GetProperty("error").GetProperty("message").GetString());
            Assert.Empty(Tree(repo));
        }
    }

    [Fact]
    public void AddDomain_AfterInit_GivesExactlyWhatInitWithBothDomainsGives()
    {
        using var stepwise = new TempRepo();
        using var together = new TempRepo();
        Run(stepwise, Init(stepwise.Root, "claude,cursor", "web"));

        var (exit, _, _) = Run(stepwise, "add-domain", "api", "--out", stepwise.Root);
        Run(together, Init(together.Root, "claude,cursor", "web,api"));

        Assert.Equal(0, exit);
        Assert.Equal(Tree(together), Tree(stepwise)); // same files, same bytes, same manifests (domains, cli, framework, hashes)
    }

    [Fact]
    public void AddDomain_AcceptsTheDomainAsAFlagToo_AndReportsTheInstalledDomains()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));

        var (exit, result, _) = Run(repo, "add-domain", "--domain", "desktop", "--out", repo.Root);

        Assert.Equal(0, exit);
        Assert.Equal("desktop", result.GetProperty("addedDomain").GetString());
        Assert.False(result.GetProperty("alreadyInstalled").GetBoolean());
        Assert.Equal(new[] { "desktop", "web" }, Strings(result.GetProperty("domains")));
        Assert.True(repo.Exists(".claude/skills/bellatrix-desktop-components/SKILL.md"));
        Assert.Equal(new[] { "desktop", "web" }, ScaffoldManifest.Load(repo.Path(".bellatrix/manifest.claude.json")).Domains);
    }

    [Fact]
    public void AddDomain_DefaultsToEveryAgentInTheManifests_AndAgentLimitsIt()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude,cursor", "web"));

        var limited = Run(repo, "add-domain", "api", "--agent", "cursor", "--out", repo.Root);

        Assert.Equal(0, limited.Exit);
        Assert.Equal(new[] { "cursor" }, Strings(limited.Json.GetProperty("agents")));
        Assert.Contains("api", ScaffoldManifest.Load(repo.Path(".bellatrix/manifest.cursor.json")).Domains!);
        Assert.DoesNotContain("api", ScaffoldManifest.Load(repo.Path(".bellatrix/manifest.claude.json")).Domains!); // the manifests now disagree

        var all = Run(repo, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(0, all.Exit);
        Assert.Equal(new[] { "claude", "cursor" }, Strings(all.Json.GetProperty("agents")));
        Assert.Contains("api", ScaffoldManifest.Load(repo.Path(".bellatrix/manifest.claude.json")).Domains!);
    }

    [Fact]
    public void AddDomain_Twice_ChangesNothingTheSecondTime()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));
        Run(repo, "add-domain", "api", "--out", repo.Root);
        var before = Tree(repo);

        var (exit, result, _) = Run(repo, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(0, exit);
        Assert.True(result.GetProperty("alreadyInstalled").GetBoolean());
        Assert.Empty(Strings(result.GetProperty("emitted")));
        Assert.Equal(before, Tree(repo));
    }

    [Fact]
    public void AddDomain_DryRun_ShowsThePlan_AndWritesNothing()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));
        var before = Tree(repo);

        var (exit, result, _) = Run(repo, "add-domain", "api", "--dry-run", "--out", repo.Root);

        Assert.Equal(0, exit);
        Assert.True(result.GetProperty("dryRun").GetBoolean());
        Assert.Contains(result.GetProperty("plan").EnumerateArray(), r => r.GetProperty("action").GetString() == "create"
            && r.GetProperty("path").GetString()!.Contains("bellatrix-api-requests"));
        Assert.Equal(before, Tree(repo));
    }

    // ---------------------------------------------------------------- refusals

    [Fact]
    public void AddDomain_TypeScriptApi_IsAUsageError_AndWritesNothing()
    {
        using var repo = new TempRepo();
        Run(repo, "init", "--agent", "claude", "--language", "typescript", "--domains", "web", "--no-interaction", "--out", repo.Root);
        var before = Tree(repo);

        var (exit, output, _) = CliHarness.Run(repo.Root, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(2, exit);
        Assert.Contains("no API module", output);
        Assert.Equal(before, Tree(repo));
    }

    [Fact]
    public void AddDomain_NotInitialized_IsAnError_AndWritesNothing()
    {
        using var repo = new TempRepo();

        var (exit, output, _) = CliHarness.Run(repo.Root, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(1, exit);
        Assert.Contains("not_initialized", output);
        Assert.Empty(Directory.GetFileSystemEntries(repo.Root));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("web,api")]
    public void AddDomain_UnknownOrSeveralDomains_IsAUsageError(string domain)
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));

        Assert.Equal(2, CliHarness.Run(repo.Root, "add-domain", domain, "--out", repo.Root).Exit);
    }

    [Fact]
    public void AddDomain_WithoutADomain_IsAUsageError()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));

        Assert.Equal(2, CliHarness.Run(repo.Root, "add-domain", "--out", repo.Root).Exit);
    }

    [Fact]
    public void AddDomain_LanguageMustBeTheRecordedOne_AndAnAgentNeedsAManifest()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));
        var before = Tree(repo);

        Assert.Equal(2, CliHarness.Run(repo.Root, "add-domain", "api", "--language", "java", "--out", repo.Root).Exit);
        Assert.Equal(2, CliHarness.Run(repo.Root, "add-domain", "api", "--agent", "codex", "--out", repo.Root).Exit);
        Assert.Equal(before, Tree(repo));
    }

    [Fact]
    public void AddDomain_RefusesBeforeWritingAnything_WhenItsOwnFilesCollide()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));
        const string mine = ".claude/skills/bellatrix-api-requests/SKILL.md";
        repo.Write(mine, "a skill of mine, not written by BELLATRIX\n");
        var before = Tree(repo);

        var (exit, result, _) = Run(repo, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(ScaffoldCommand.ExitConflict, exit);
        Assert.Equal("conflict", result.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(new[] { mine }, Strings(result.GetProperty("error").GetProperty("details").GetProperty("conflicts")));
        Assert.Equal(before, Tree(repo)); // not one file written, no manifest change, no config change
    }

    [Fact]
    public void AddDomain_RefusesWhenOneOfTheDomainsFilesWasEditedByYou()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web,api"));
        const string edited = ".claude/skills/bellatrix-api-requests/SKILL.md";
        repo.Write(edited, repo.Read(edited) + "\nmine\n");
        var before = Tree(repo);

        var (exit, _, _) = Run(repo, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(ScaffoldCommand.ExitConflict, exit);
        Assert.Equal(before, Tree(repo));
    }

    [Fact]
    public void AddDomain_KeepsAFragmentYouEdited_AndSaysSo()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));
        const string fragment = ".bellatrix/bellatrix.instructions.md";
        repo.Write(fragment, repo.Read(fragment) + "\nOur team rule.\n");
        var mine = repo.Read(fragment);

        var (exit, result, _) = Run(repo, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(0, exit);
        Assert.Equal(mine, repo.Read(fragment));
        Assert.True(repo.Exists(".claude/skills/bellatrix-api-requests/SKILL.md"));
        Assert.Contains(result.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains(fragment) && w.GetString()!.Contains("api"));
    }

    // ---------------------------------------------------------------- config and other domains

    [Fact]
    public void AddDomain_OnlyAddsTheNewDomainToConfig_AndNeverTouchesOtherDomainsFiles()
    {
        using var repo = new TempRepo();
        repo.Write("Web/Web.Tests.csproj", "<Project><ItemGroup><PackageReference Include=\"Bellatrix.Web\" Version=\"4.6.0.0\" /></ItemGroup></Project>");
        repo.Write("Api/Api.Tests.csproj", "<Project><ItemGroup><PackageReference Include=\"Bellatrix.API\" Version=\"4.6.0.0\" /></ItemGroup></Project>");
        Run(repo, Init(repo.Root, "claude", "web", "--test-cases-dir", "my-cases"));
        var webSkill = ".claude/skills/bellatrix-web-components/SKILL.md";
        repo.Write(webSkill, repo.Read(webSkill) + "\nmine\n"); // an edited web file stays exactly as it is
        var configBefore = JsonDocument.Parse(repo.Read(".bellatrix/config.json")).RootElement;
        var webBefore = configBefore.GetProperty("domains").GetProperty("web").GetRawText();

        var (exit, _, _) = Run(repo, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(0, exit);
        var configAfter = JsonDocument.Parse(repo.Read(".bellatrix/config.json")).RootElement;
        Assert.Equal(webBefore, configAfter.GetProperty("domains").GetProperty("web").GetRawText());
        Assert.Equal("my-cases", configAfter.GetProperty("testCasesDir").GetString());
        Assert.Equal("Api/Api.Tests.csproj", configAfter.GetProperty("domains").GetProperty("api").GetProperty("project").GetProperty("path").GetString());
        Assert.EndsWith("mine\n", repo.Read(webSkill));
    }

    [Fact]
    public void AddDomain_AnInvalidConfig_IsLeftAlone_AndNothingIsAdded()
    {
        using var repo = new TempRepo();
        Run(repo, Init(repo.Root, "claude", "web"));
        repo.Write(".bellatrix/config.json", "{ not json");
        var before = Tree(repo);

        var (exit, output, _) = CliHarness.Run(repo.Root, "add-domain", "api", "--out", repo.Root);

        Assert.Equal(1, exit);
        Assert.Contains("config_invalid", output);
        Assert.Equal(before, Tree(repo));
    }

    [Fact]
    public void AddDomain_Help_IsPrintedAndNothingIsRun()
    {
        using var repo = new TempRepo();

        var (exit, output, _) = CliHarness.Run(repo.Root, "add-domain", "--help", "--json");

        Assert.Equal(0, exit);
        Assert.Contains("add-domain", output);
        Assert.Contains("\"positional\":true", output);
        Assert.Empty(Directory.GetFileSystemEntries(repo.Root));
    }
}

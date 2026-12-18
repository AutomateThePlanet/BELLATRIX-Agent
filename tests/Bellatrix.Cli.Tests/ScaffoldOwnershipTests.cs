using System.Text.Json;
using Bellatrix.Cli.Commands;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// Hard rule 6 and R6: BELLATRIX only rewrites files it wrote and that you did not edit. A file at a scaffold path that no
/// manifest records is a conflict (skipped, exit 3, <c>--regenerate</c> overwrites it); <c>--dry-run</c> and the real run
/// report the same <c>plan[]</c> with a reason per path.
/// </summary>
public class ScaffoldOwnershipTests
{
    private const string Skill = ".claude/skills/bellatrix-desktop-components/SKILL.md";
    private const string Manifest = ".bellatrix/manifest.claude.json";
    private static readonly IReadOnlySet<string> Desktop = new HashSet<string> { "desktop" };

    private static string[] Init(string root, params string[] extra)
        => new[] { "init", "--agent", "claude", "--domains", "desktop", "--no-interaction", "--out", root }.Concat(extra).ToArray();

    private static JsonElement Json(string output) => JsonDocument.Parse(output).RootElement;

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    // ---------------------------------------------------------------- dry run: the plan

    [Fact]
    public void DryRun_ListsEveryPathWithAnActionAndAReason_AndWritesNothing()
    {
        using var repo = new TempRepo();

        var (exit, output, _) = CliHarness.Run(repo.Root, Init(repo.Root, "--dry-run"));

        Assert.Equal(0, exit);
        Assert.Empty(Directory.GetFileSystemEntries(repo.Root)); // no manifest, no config, no host file, nothing
        var result = Json(output);
        Assert.True(result.GetProperty("dryRun").GetBoolean());
        var plan = result.GetProperty("plan").EnumerateArray().ToArray();
        Assert.NotEmpty(plan);
        Assert.All(plan, row =>
        {
            Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("action").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("reason").GetString()));
        });
        foreach (var path in Strings(result.GetProperty("emitted")))
        {
            Assert.Contains(plan, row => row.GetProperty("path").GetString() == path && row.GetProperty("action").GetString() == "create");
        }

        Assert.Contains(plan, row => row.GetProperty("path").GetString() == "CLAUDE.md" && row.GetProperty("action").GetString() == "create");
    }

    [Fact]
    public void Plan_RealRunReportsTheSameRowsAsTheDryRunBefore()
    {
        using var repo = new TempRepo();
        var dry = Json(CliHarness.Run(repo.Root, Init(repo.Root, "--dry-run")).Output).GetProperty("plan").GetRawText();

        var real = Json(CliHarness.Run(repo.Root, Init(repo.Root)).Output).GetProperty("plan").GetRawText();

        Assert.Equal(dry, real);
    }

    [Fact]
    public void Plan_NamesEveryActionAndItsReason()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: Desktop);

        // update: the file is unchanged since BELLATRIX wrote it, but the templates are newer (recorded hash = old bytes).
        const string components = ".claude/skills/bellatrix-desktop-components/SKILL.md";
        repo.Write(components, "older template\n");
        var manifest = ScaffoldManifest.Load(repo.Path(Manifest));
        manifest.Files.Single(f => f.Path == components).Sha256 = ScaffoldManifest.Sha256Hex(System.Text.Encoding.UTF8.GetBytes("older template\n"));
        manifest.Save(repo.Path(Manifest));
        // skip-edited: a file you changed.
        const string recipes = ".claude/skills/bellatrix-desktop-system-tests-recipes/SKILL.md";
        repo.Write(recipes, repo.Read(recipes) + "\nmine\n");

        var rows = ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: Desktop, dryRun: true).plan!;

        Assert.Equal("update", rows.Single(r => r.path == components).action);
        Assert.Equal("skip-edited", rows.Single(r => r.path == recipes).action);
        Assert.Contains(rows, r => r.action == "unchanged");
        Assert.All(rows, r => Assert.False(string.IsNullOrWhiteSpace(r.reason)));
    }

    // ---------------------------------------------------------------- strict ownership

    [Fact]
    public void UnrecordedFile_WithDifferentContent_IsKept_Reported_AndExitsWithConflict()
    {
        using var repo = new TempRepo();
        repo.Write(Skill, "my own skill, not written by BELLATRIX\n");

        var (exit, output, _) = CliHarness.Run(repo.Root, Init(repo.Root));

        Assert.Equal(ScaffoldCommand.ExitConflict, exit);
        var result = Json(output); // a normal result, not an error envelope
        Assert.Equal(new[] { Skill }, Strings(result.GetProperty("conflicts")));
        Assert.Contains(Skill, Strings(result.GetProperty("skipped")));
        Assert.Equal("my own skill, not written by BELLATRIX\n", repo.Read(Skill));
        Assert.True(repo.Exists(".claude/skills/bellatrix-desktop-system-tests-recipes/SKILL.md")); // everything else was written
        Assert.DoesNotContain(ScaffoldManifest.Load(repo.Path(Manifest)).Files, f => f.Path == Skill); // not BELLATRIX's: never recorded
        Assert.Equal("skip-unrecorded", result.GetProperty("plan").EnumerateArray().Single(r => r.GetProperty("path").GetString() == Skill).GetProperty("action").GetString());
    }

    [Fact]
    public void UnrecordedFile_DryRun_ShowsTheSameConflict_AndExitsZero()
    {
        using var repo = new TempRepo();
        repo.Write(Skill, "mine\n");

        var (exit, output, _) = CliHarness.Run(repo.Root, Init(repo.Root, "--dry-run"));

        Assert.Equal(0, exit);
        Assert.Equal("skip-unrecorded", Json(output).GetProperty("plan").EnumerateArray().Single(r => r.GetProperty("path").GetString() == Skill).GetProperty("action").GetString());
        Assert.Equal("mine\n", repo.Read(Skill));
        Assert.False(repo.Exists(".bellatrix/manifest.claude.json"));
    }

    [Fact]
    public void UnrecordedFile_Regenerate_Overwrites_AndListsEveryOverwrittenPath()
    {
        using var repo = new TempRepo();
        repo.Write(Skill, "mine\n");

        var (exit, output, _) = CliHarness.Run(repo.Root, Init(repo.Root, "--regenerate"));

        Assert.Equal(0, exit);
        var result = Json(output);
        Assert.Equal(new[] { Skill }, Strings(result.GetProperty("overwritten")));
        Assert.Empty(Strings(result.GetProperty("conflicts")));
        Assert.DoesNotContain("mine", repo.Read(Skill));
        Assert.Contains(ScaffoldManifest.Load(repo.Path(Manifest)).Files, f => f.Path == Skill);
    }

    [Fact]
    public void UnrecordedFile_IdenticalToTheTemplate_IsRecordedNotRewritten()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: Desktop);
        File.Delete(repo.Path(Manifest)); // the files stay, nothing records them any more
        var stamp = File.GetLastWriteTimeUtc(repo.Path(Skill));
        Thread.Sleep(30);

        var (exit, output, _) = CliHarness.Run(repo.Root, Init(repo.Root));

        Assert.Equal(0, exit);
        var result = Json(output);
        Assert.Empty(Strings(result.GetProperty("conflicts")));
        Assert.Equal("record", result.GetProperty("plan").EnumerateArray().Single(r => r.GetProperty("path").GetString() == Skill).GetProperty("action").GetString());
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(repo.Path(Skill))); // not rewritten
        Assert.Contains(ScaffoldManifest.Load(repo.Path(Manifest)).Files, f => f.Path == Skill);
    }

    [Fact]
    public void RecordedButEditedFile_StaysSkipped_WithExitZero()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: Desktop);
        repo.Write(Skill, repo.Read(Skill) + "\nmine\n");

        var (exit, output, _) = CliHarness.Run(repo.Root, Init(repo.Root));

        Assert.Equal(0, exit); // R6 as before: skipped and reported
        Assert.Contains(Skill, Strings(Json(output).GetProperty("skipped")));
        Assert.Empty(Strings(Json(output).GetProperty("conflicts")));
    }

    // ---------------------------------------------------------------- manifest record and the fragment

    [Fact]
    public void Manifest_RecordsDomainsCliAndFramework()
    {
        using var repo = new TempRepo();

        CliHarness.Run(repo.Root, Init(repo.Root));

        var manifest = ScaffoldManifest.Load(repo.Path(Manifest));
        Assert.Equal("2.6", manifest.Version);
        Assert.Equal("csharp", manifest.Language);
        Assert.Equal(new[] { "desktop" }, manifest.Domains);
        Assert.Equal(CliRunner.Version, manifest.Cli);
        Assert.Equal("unknown", manifest.Framework!.Detected); // no BELLATRIX project in an empty repo
        Assert.Equal(FrameworkPins.RefFor("csharp"), manifest.Framework.TemplatePin);
    }

    [Fact]
    public void Manifest_WrittenBeforeTheNewFields_LoadsAndIsUpgradedOnTheNextRun()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: Desktop);
        var json = JsonDocument.Parse(repo.Read(Manifest)).RootElement;
        var old = $"{{ \"version\": \"2.5\", \"target\": \"claude\", \"language\": \"csharp\", \"files\": {json.GetProperty("files").GetRawText()} }}";
        repo.Write(Manifest, old);
        Assert.Null(ScaffoldManifest.Load(repo.Path(Manifest)).Domains);

        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: Desktop);

        var upgraded = ScaffoldManifest.Load(repo.Path(Manifest));
        Assert.Equal("2.6", upgraded.Version);
        Assert.Equal(new[] { "desktop" }, upgraded.Domains);
    }

    [Fact]
    public void NarrowerDomains_KeepTheOtherDomainsBlocksInTheSharedFragment()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false);
        const string fragment = ".bellatrix/bellatrix.instructions.md";
        var before = repo.Read(fragment);

        var rerun = ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: new HashSet<string> { "web" });

        Assert.Equal(before, repo.Read(fragment)); // the desktop, mobile and api blocks are still there
        Assert.DoesNotContain(fragment, rerun.emitted);
    }
}

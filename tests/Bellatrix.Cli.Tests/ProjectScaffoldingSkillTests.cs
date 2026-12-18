using System.Text.RegularExpressions;
using Bellatrix.Cli.Commands;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The thin <c>bellatrix-project-scaffolding</c> skill: emitted for every agent and language whatever the domains, says when
/// to run init / init --adopt / add-domain / verify and never to hand-write scaffold files, and is pointed at from the
/// instruction fragment. (Its commands and flags are checked against the registry by <c>HelpDriftTests</c>.)
/// </summary>
public class ProjectScaffoldingSkillTests
{
    private const string Slug = "bellatrix-project-scaffolding";

    public static TheoryData<string, string> AgentsAndLanguages()
    {
        var data = new TheoryData<string, string>();
        foreach (var agent in AgentSelection.Names)
        {
            foreach (var language in LanguageSelection.Known)
            {
                data.Add(agent, language);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AgentsAndLanguages))]
    public void IsEmittedForEveryAgentAndLanguage(string agent, string language)
    {
        using var repo = new TempRepo();

        var result = ScaffoldCommand.Scaffold(repo.Root, agent, regenerate: false, language: language);

        Assert.Contains(result.emitted, p => p.Contains(Slug, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("desktop")]
    [InlineData("web")]
    [InlineData("mobile")]
    [InlineData("api")]
    public void IsEmittedWhateverTheDomains(string domain)
    {
        using var repo = new TempRepo();

        var result = ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: ScaffoldCommand.ParseDomains(domain));

        Assert.Contains($".claude/skills/{Slug}/SKILL.md", result.emitted);
        Assert.Null(ScaffoldCommand.DomainOf(Slug));
    }

    [Fact]
    public void Skill_NamesTheFourCommands_AndForbidsHandWrittenScaffold()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false);
        var text = repo.Read($".claude/skills/{Slug}/SKILL.md");

        Assert.Matches(new Regex($"(?m)^name: {Slug}\\s*$"), text);
        foreach (var command in new[] { "bellatrix init --dry-run", "bellatrix init --adopt", "bellatrix add-domain <domain>", "bellatrix verify" })
        {
            Assert.Contains(command, text);
        }

        Assert.Contains("Never create or edit by hand", text);
        Assert.Contains("bellatrix-*", text);
        Assert.Contains("--regenerate", text); // only on the user's say-so
        Assert.Contains("exits 3", text);
        Assert.DoesNotContain("{{", text); // no unresolved template marker
    }

    [Fact]
    public void Skill_UsesNoFrameworkApiNames_AndNoProjectNamesOrPaths()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false);
        var text = repo.Read($".claude/skills/{Slug}/SKILL.md");

        Assert.DoesNotMatch(new Regex(@"\b(Bellatrix\.[A-Z]\w+|solutions\.bellatrix|@bellatrix/)"), text);
        Assert.DoesNotMatch(new Regex(@"[A-Za-z]:[\\/]|(?<![\w.])/(?:home|Users)/"), text);
    }

    [Fact]
    public void Fragment_PointsAtTheSkill_WhateverTheDomains()
    {
        foreach (var domain in new[] { "desktop", "web", "mobile", "api" })
        {
            using var repo = new TempRepo();

            ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: ScaffoldCommand.ParseDomains(domain));

            var fragment = repo.Read(".bellatrix/bellatrix.instructions.md");
            Assert.Contains("## Scaffolding: use the CLI", fragment);
            Assert.Contains(Slug, fragment);
        }
    }
}

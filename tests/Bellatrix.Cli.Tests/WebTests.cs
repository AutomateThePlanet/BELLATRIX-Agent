using Bellatrix.Cli;
using Bellatrix.Cli.Commands;
using Bellatrix.Execution.Web;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// Web domain tests: dispatcher grammar (W2) and the session caps. The snapshot format has its own tests
/// (SnapshotLines*, WebSnapshot*). No live browser/Selenium server.
/// </summary>
public class WebTests
{
    // ===== W2: dispatch grammar =====

    [Fact]
    public void Run_WebUnknownVerb_ReturnsError()
        => Assert.Equal(1, CliRunner.Run(new[] { "web", "frobnicate" }));

    [Fact]
    public void Run_WebMissingVerb_ReturnsError()
        => Assert.Equal(1, CliRunner.Run(new[] { "web" }));

    [Fact]
    public void Run_WebClick_MissingSelector_ReturnsUsageError()
    {
        // No session named 'default' and no --selector → fails before any Selenium access.
        Assert.Equal(1, CliRunner.Run(new[] { "web", "click", "--session", "nope-" + Guid.NewGuid().ToString("N") }));
    }

    [Fact]
    public void KnownVerbs_CoverTheWebSurface()
    {
        foreach (var verb in new[]
                 {
                     "start-session", "close-session", "list-sessions", "navigate", "back", "forward",
                     "refresh", "get-title", "get-url", "get-page-source", "snapshot", "find", "click",
                     "type-text", "clear", "select", "get-text", "get-attribute", "is-visible",
                     "is-enabled", "wait-for-element", "wait-for-page-ready", "execute-js", "take-screenshot",
                 })
        {
            Assert.Contains(verb, WebCommands.KnownVerbs);
        }
    }

    [Fact]
    public void Web_HasNo_XpathGeneratePrompt_Verb()
        => Assert.DoesNotContain("xpath-generate-prompt", WebCommands.KnownVerbs);

    [Fact]
    public void BuildCapsJson_CarriesBrowserName()
    {
        Assert.Contains("chrome", WebDriverSessionManager.BuildCapsJson("chrome"));
        Assert.Contains("MicrosoftEdge", WebDriverSessionManager.BuildCapsJson("edge"));
        Assert.Contains("firefox", WebDriverSessionManager.BuildCapsJson("firefox"));
    }

    // ===== scaffolding: --domains web emits web templates, no MCP server =====

    [Fact]
    public void Scaffold_WebOnly_EmitsWeb_SkipsDesktop_AndRegistersNoMcp()
    {
        using var repo = new TempRepo();
        var domains = ScaffoldCommand.ParseDomains("web");
        var result = ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false, domains: domains);

        Assert.True(repo.Exists(".claude/skills/bellatrix-web-locators-and-waits/SKILL.md"));
        Assert.True(repo.Exists(".claude/agents/bellatrix-web-locator-specialist.md"));
        Assert.False(repo.Exists(".claude/skills/bellatrix-desktop-components/SKILL.md"));
        Assert.Empty(result.mcpMerged); // web has no MCP server
    }
}

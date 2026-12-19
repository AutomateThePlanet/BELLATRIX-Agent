using Bellatrix.Cli.Commands;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The locator-specialist subagent as scaffolded: Claude restricts its tools, and web, desktop and mobile return one
/// schema (a drift in one file fails here).
/// </summary>
public class LocatorSpecialistTemplateTests
{
    private static readonly string[] Domains = { "web", "desktop", "mobile" };

    [Fact]
    public void Claude_SpecialistsHaveAnExplicitToolsLine_InEveryDomain()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false);

        foreach (var domain in Domains)
        {
            var text = repo.Read($".claude/agents/bellatrix-{domain}-locator-specialist.md");

            Assert.Contains("\ntools: Read, Grep, Glob, Bash\n", text);
            Assert.Equal(1, text.Split("tools:").Length - 1);
        }
    }

    [Fact]
    public void Specialists_ReturnTheSameSchema_AndNoOldFormat()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false);

        var blocks = Domains.Select(d => SchemaBlock(repo.Read($".claude/agents/bellatrix-{d}-locator-specialist.md"))).ToArray();

        Assert.All(blocks, b => Assert.Contains("\"candidates\"", b));
        Assert.Equal(blocks[0], blocks[1]);
        Assert.Equal(blocks[0], blocks[2]);
        foreach (var domain in Domains)
        {
            var text = repo.Read($".claude/agents/bellatrix-{domain}-locator-specialist.md");
            Assert.DoesNotContain("\"locatorType\"", text);
            Assert.DoesNotContain("{ strategy, selector }", text);
            Assert.DoesNotContain("SINGLE XPath", text);
            Assert.DoesNotContain("Return ONLY the XPath", text);
        }
    }

    [Fact]
    public void DesktopSpecialist_BuildsNothingItself_AndVerifiesThroughTheLocatorVerb()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false);

        var text = repo.Read(".claude/agents/bellatrix-desktop-locator-specialist.md");

        Assert.Contains("bellatrix desktop locator --session", text);
        Assert.Contains("--ref", text);
        Assert.Contains("snapshot_stale", text);
        Assert.Contains("--allow-brittle", text);
        Assert.Contains("--max 5", text);
        Assert.DoesNotContain("not checked on the live window", text);
        Assert.DoesNotContain("There is no `locator` verb", text);
    }

    [Fact]
    public void DesktopTemplates_DescribeTheLinesReply_NotTheOldElementCount()
    {
        using var repo = new TempRepo();
        ScaffoldCommand.Scaffold(repo.Root, "claude", regenerate: false);

        var desktopFiles = Directory.EnumerateFiles(repo.Root, "*.md", SearchOption.AllDirectories)
            .Where(f => f.Replace('\\', '/').Contains("desktop", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(desktopFiles);
        foreach (var file in desktopFiles)
        {
            var text = File.ReadAllText(file);
            Assert.False(text.Contains("elementCount", StringComparison.Ordinal), $"{file} still says elementCount");
            Assert.False(text.Contains("not checked on the live window", StringComparison.Ordinal), $"{file} still says the candidates are unchecked");
        }
    }

    /// <summary>The text between the two <c>schema</c> markers every specialist file carries.</summary>
    private static string SchemaBlock(string text)
    {
        const string start = "<!-- schema:start -->";
        const string end = "<!-- schema:end -->";
        var a = text.IndexOf(start, StringComparison.Ordinal);
        var b = text.IndexOf(end, StringComparison.Ordinal);
        Assert.True(a >= 0 && b > a, "schema markers missing");
        return text[(a + start.Length)..b].Trim();
    }
}

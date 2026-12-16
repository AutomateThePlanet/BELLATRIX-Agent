using System.Text.RegularExpressions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// Guards on the shipped template text (src/Bellatrix.Cli/Templates): the context-economy rules cannot be undone by an
/// edit, and no template tells the main agent to guess a locator.
/// </summary>
public class TemplateGuardTests
{
    private static string TemplatesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Bellatrix.Cli", "Templates")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "src", "Bellatrix.Cli", "Templates");
    }

    private static IEnumerable<(string Path, string[] Lines)> Templates()
        => Directory.GetFiles(TemplatesDir(), "*.md", SearchOption.AllDirectories)
            .Select(p => (Path.GetRelativePath(TemplatesDir(), p).Replace('\\', '/'), File.ReadAllLines(p)));

    // A line that mentions a context-heavy call must be the line that forbids it.
    private static readonly Regex Forbids = new(@"\b(never|NEVER|Never|NOT|not|blocked|guard|guarded|forbid|forbidden|FORBIDDEN|no `?--inline)\b", RegexOptions.Compiled);

    [Theory]
    [InlineData("--inline")]
    [InlineData("get-page-source")]
    public void ContextHeavyCalls_AreOnlyMentionedWhereTheyAreForbidden(string token)
    {
        var offenders = Templates()
            .SelectMany(t => t.Lines.Select((line, i) => (t.Path, Line: i + 1, Text: line)))
            .Where(x => x.Text.Contains(token, StringComparison.Ordinal) && !Forbids.IsMatch(x.Text))
            .Select(x => $"{x.Path}:{x.Line}: {x.Text.Trim()}")
            .ToList();

        Assert.True(offenders.Count == 0, "These lines use " + token + " without forbidding it:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void NoTemplate_TellsTheAgentToTryAnAlternativeLocator()
    {
        var offenders = Templates()
            .SelectMany(t => t.Lines.Select((line, i) => (t.Path, Line: i + 1, Text: line)))
            .Where(x => Regex.IsMatch(x.Text, "alternative (xpath|locator)", RegexOptions.IgnoreCase))
            .Select(x => $"{x.Path}:{x.Line}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoTemplate_ShowsTheOldSpecialistReturnFormats()
    {
        var offenders = Templates()
            .SelectMany(t => t.Lines.Select((line, i) => (t.Path, Line: i + 1, Text: line)))
            .Where(x => x.Text.Contains("\"locatorType\"") || x.Text.Contains("{ strategy, selector }") || x.Text.Contains("single XPath", StringComparison.OrdinalIgnoreCase))
            .Select(x => $"{x.Path}:{x.Line}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoTemplate_TellsTheMainAgentToPassAllowLarge()
    {
        var offenders = Templates()
            .SelectMany(t => t.Lines.Select((line, i) => (t.Path, Line: i + 1, Text: line)))
            .Where(x => x.Text.Contains("--allow-large", StringComparison.Ordinal) && !Forbids.IsMatch(x.Text))
            .Select(x => $"{x.Path}:{x.Line}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void WebSpecialist_UsesTheLocatorVerb_AndMainAgentTemplatesPassShadowPath()
    {
        var all = Templates().ToDictionary(t => t.Path, t => string.Join("\n", t.Lines));

        Assert.Contains("bellatrix web locator --session <name> --ref", all["core/web/agents/locator-specialist.md"]);
        foreach (var file in new[] { "bellatrix-instructions.md", "core/web/execute-scenario.md", "core/web/agents/system-tests-generator.md" })
        {
            Assert.Contains("--shadow-path", all[file]);
            Assert.Contains("rejected", all[file]);
        }
    }

    [Theory]
    [InlineData("csharp", "CreateByCss<ShadowRoot>", "using Bellatrix.Web.Components;")]
    [InlineData("java", "getShadowRoot()", "createByCss(Div.class")]
    [InlineData("typescript", "getShadowRoot()", "create(TextField).byCss")]
    public void LanguageWebTemplates_ExplainTheShadowChain_CssOnly(string language, string first, string second)
    {
        var text = File.ReadAllText(Path.Combine(TemplatesDir(), "lang", language, "web", "locators-and-waits.md"));

        Assert.Contains("shadowPath", text);
        Assert.Contains(first, text);
        Assert.Contains(second, text);
        Assert.Contains("never generate XPath inside a shadow root", text);
    }
}

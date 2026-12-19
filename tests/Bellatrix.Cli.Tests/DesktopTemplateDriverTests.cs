using System.Text.RegularExpressions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The desktop templates are written for WinAppDriver, the default driver: NovaWindows is named exactly once, as an alternative, and
/// nothing calls it the default.
/// </summary>
public class DesktopTemplateDriverTests
{
    private static string TemplatesDir([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src", "Bellatrix.Cli", "Templates"));

    private static IEnumerable<string> DesktopTemplates()
        => Directory.EnumerateFiles(TemplatesDir(), "*.md", SearchOption.AllDirectories)
            .Where(f => f.Replace('\\', '/').Contains("/desktop/", StringComparison.Ordinal)
                        || Path.GetFileName(f) == "bellatrix-instructions.md");

    [Fact]
    public void NovaWindows_IsNamedOnceInTheDesktopTemplates_AsAnAlternative()
    {
        var hits = DesktopTemplates()
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: Path.GetRelativePath(TemplatesDir(), f), Line: i + 1, Text: line)))
            .Where(x => x.Text.Contains("NovaWindows", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var only = Assert.Single(hits);
        Assert.Contains("Alternative", only.Text);
        Assert.Contains("WinAppDriver", only.Text);
    }

    [Fact]
    public void NoDesktopTemplate_CallsNovaWindowsTheDefault()
    {
        var claim = new Regex(@"NovaWindows[^.\n]{0,80}default|default[^.\n]{0,80}NovaWindows", RegexOptions.IgnoreCase);

        Assert.All(DesktopTemplates(), f => Assert.DoesNotMatch(claim, File.ReadAllText(f)));
    }

    [Fact]
    public void TheDesktopTemplates_NameWinAppDriverAsTheDefaultDriver()
    {
        var instructions = File.ReadAllText(Path.Combine(TemplatesDir(), "bellatrix-instructions.md"));
        var skill = File.ReadAllText(Path.Combine(TemplatesDir(), "core", "desktop", "execute-scenario.md"));

        Assert.Contains("over WinAppDriver (default driver URL", instructions);
        Assert.Contains("WinAppDriver at `http://127.0.0.1:4723`", skill);
        Assert.Contains("it is the default", skill);
    }
}

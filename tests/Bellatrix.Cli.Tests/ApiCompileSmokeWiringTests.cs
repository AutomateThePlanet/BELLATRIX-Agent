using System.Runtime.CompilerServices;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The api compile smoke (scripts/api-compile-smoke.ps1) is run by its workflow and before every release pack.</summary>
public class ApiCompileSmokeWiringTests
{
    private static string RepoRoot([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepoRoot(), relative));

    [Fact]
    public void Workflow_RunsOnApiTemplatesPinsAndTheSmokeItself_ForBothLanguages()
    {
        var workflow = Read(".github/workflows/api-compile-smoke.yml");

        foreach (var trigger in new[] { "pull_request:", "push:", "workflow_dispatch:" })
        {
            Assert.Contains(trigger, workflow);
        }

        foreach (var path in new[]
        {
            "src/Bellatrix.Cli/Templates/core/api/**",
            "src/Bellatrix.Cli/Templates/lang/*/api/**",
            "framework-pins.json",
            "scripts/api-compile-smoke.ps1",
            ".github/workflows/api-compile-smoke.yml",
        })
        {
            // Once under push and once under pull_request.
            Assert.Equal(2, workflow.Split($"- '{path}'").Length - 1);
        }

        Assert.Contains("api-compile-smoke.ps1 -Language csharp", workflow);
        Assert.Contains("api-compile-smoke.ps1 -Language java", workflow);
    }

    [Fact]
    public void Release_RunsTheSmokeAfterTheTemplateApiCheck_AndBeforePack()
    {
        var release = Read(".github/workflows/release.yml");

        var check = release.IndexOf("template-api-check.ps1 -RequireTags", StringComparison.Ordinal);
        var smoke = release.IndexOf("api-compile-smoke.ps1 -Language all", StringComparison.Ordinal);
        var pack = release.IndexOf("dotnet pack", StringComparison.Ordinal);

        Assert.True(check >= 0 && smoke > check, "the api compile smoke must run after the template API check");
        Assert.True(pack > smoke, "the api compile smoke must run before the package is packed");
    }

    [Fact]
    public void Script_ClonesThePinsAndBuildsWithTheRecordedCommand_WithoutRunningTests()
    {
        var script = Read("scripts/api-compile-smoke.ps1");

        Assert.Contains("framework-pins.json", script);
        Assert.Contains("buildCommand", script);
        Assert.DoesNotContain("dotnet test", script);
        Assert.DoesNotContain("\"test\"", script);
        Assert.DoesNotContain("surefire", script, StringComparison.OrdinalIgnoreCase);
    }
}

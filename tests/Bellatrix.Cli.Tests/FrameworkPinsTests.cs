using System.Runtime.CompilerServices;
using System.Text.Json;
using Bellatrix.Cli.Scaffolding;
using Bellatrix.TemplateApiCheck;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>framework-pins.json and framework-api-exceptions.json: the pins the template API check runs against.</summary>
public class FrameworkPinsTests
{
    private static string RepoRoot([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    [Fact]
    public void PinFile_ParsesAndCoversExactlyTheTemplateLanguages()
    {
        var pins = PinFile.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "framework-pins.json")));

        Assert.Equal(LanguageSelection.Known.OrderBy(l => l, StringComparer.Ordinal), pins.Keys.OrderBy(l => l, StringComparer.Ordinal));
        Assert.Equal(pins.Keys.OrderBy(l => l, StringComparer.Ordinal), Rules.LoadEmbedded().Languages.Keys.OrderBy(l => l, StringComparer.Ordinal));
        foreach (var (language, pin) in pins)
        {
            Assert.True(PinFile.IsPinnedRef(pin.Ref), $"{language}: '{pin.Ref}' must be a 40-character SHA or a version tag");
        }
    }

    [Theory]
    [InlineData("c29bdd943b46f4a245ff1eed39e5d5502d356512", true)]
    [InlineData("4.7.1.0", true)]
    [InlineData("5.0.0.0", true)]
    [InlineData("v0.1.0", true)]
    [InlineData("main", false)]
    [InlineData("master", false)]
    [InlineData("origin/main", false)]
    [InlineData("c29bdd9", false)]
    [InlineData("C29BDD943B46F4A245FF1EED39E5D5502D356512", false)]
    [InlineData("4.7", true)]
    [InlineData("4", false)]
    [InlineData("", false)]
    public void PinnedRef_IsAFullShaOrAVersionTag(string value, bool expected)
        => Assert.Equal(expected, PinFile.IsPinnedRef(value));

    [Fact]
    public void PinFile_RejectsBranchesAndNonPublicRepositories()
    {
        const string repo = "https://github.com/AutomateThePlanet/BELLATRIX";
        Assert.Throws<PinFileException>(() => PinFile.Parse("{\"frameworks\":{\"csharp\":{\"repo\":\"" + repo + "\",\"ref\":\"master\"}}}"));
        Assert.Throws<PinFileException>(() => PinFile.Parse("{\"frameworks\":{\"csharp\":{\"repo\":\"https://example.com/x.git\",\"ref\":\"1.0.0.0\"}}}"));
        Assert.Throws<PinFileException>(() => PinFile.Parse("{\"frameworks\":{\"csharp\":{\"repo\":\"" + repo + "\"}}}"));
        Assert.Throws<PinFileException>(() => PinFile.Parse("{}"));
        Assert.Throws<PinFileException>(() => PinFile.Parse("not json"));
    }

    private const string CSharpRepo = "https://github.com/AutomateThePlanet/BELLATRIX";
    private const string JavaRepo = "https://github.com/AutomateThePlanet/BELLATRIX-Java";
    private const string TypeScriptRepo = "https://github.com/AutomateThePlanet/BELLATRIX-JavaScript";
    private const string Sha = "f1ed4c263358cb605f625f376ba4a0eb0c4e6b5a";

    private static string PinsJson(string csharpRef, string javaRef, string typescriptRef, string typescriptExtra = "")
        => "{\"frameworks\":{" +
           "\"csharp\":{\"repo\":\"" + CSharpRepo + "\",\"ref\":\"" + csharpRef + "\"}," +
           "\"java\":{\"repo\":\"" + JavaRepo + "\",\"ref\":\"" + javaRef + "\"}," +
           "\"typescript\":{\"repo\":\"" + TypeScriptRepo + "\",\"ref\":\"" + typescriptRef + "\"" + typescriptExtra + "}}}";

    [Fact]
    public void PinFile_ReadsPreview_DefaultsToFalse_AndTheRepositoryMarksOnlyTypeScript()
    {
        var pins = PinFile.Parse(PinsJson("4.6.0.0", "4.7.1.0", Sha, ",\"preview\":true"));
        Assert.False(pins["csharp"].Preview);
        Assert.False(pins["java"].Preview);
        Assert.True(pins["typescript"].Preview);

        var file = PinFile.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "framework-pins.json")));
        Assert.False(file["csharp"].Preview);
        Assert.False(file["java"].Preview);
        Assert.Equal(file["typescript"].Preview, !PinFile.IsTag(file["typescript"].Ref));
    }

    [Theory]
    [InlineData("csharp")]
    [InlineData("java")]
    public void PinFile_RejectsPreviewOnCSharpAndJava(string language)
    {
        var csharp = language == "csharp" ? ",\"preview\":true" : "";
        var java = language == "java" ? ",\"preview\":true" : "";
        var json = "{\"frameworks\":{\"" + language + "\":{\"repo\":\"" + (language == "csharp" ? CSharpRepo : JavaRepo) + "\",\"ref\":\"" + Sha + "\"" + csharp + java + "}}}";

        var e = Assert.Throws<PinFileException>(() => PinFile.Parse(json));
        Assert.Contains("'preview' is not allowed", e.Message);
    }

    [Fact]
    public void PinFile_RejectsAPreviewThatIsNotABoolean()
    {
        Assert.Throws<PinFileException>(() => PinFile.Parse(PinsJson("4.6.0.0", "4.7.1.0", Sha, ",\"preview\":\"yes\"")));
    }

    [Fact]
    public void RequireTags_AcceptsTags_AndACommitOnlyForAPreviewPin_WithALogLine()
    {
        var all = new[] { "csharp", "java", "typescript" };

        var tags = PinFile.Parse(PinsJson("4.6.0.0", "4.7.1.0", "v0.1.0"));
        var quiet = new StringWriter();
        PinFile.RequireReleaseTags(tags, all, quiet);
        Assert.Equal(string.Empty, quiet.ToString());

        var preview = PinFile.Parse(PinsJson("4.6.0.0", "4.7.1.0", Sha, ",\"preview\":true"));
        var log = new StringWriter();
        PinFile.RequireReleaseTags(preview, all, log);
        Assert.Contains("typescript pin '" + Sha + "' is a commit, accepted because framework-pins.json marks it \"preview\": true", log.ToString());
        Assert.DoesNotContain("csharp", log.ToString());
        Assert.DoesNotContain("java pin", log.ToString());
    }

    [Theory]
    [InlineData("csharp", "c29bdd943b46f4a245ff1eed39e5d5502d356512")]
    [InlineData("java", "c29bdd943b46f4a245ff1eed39e5d5502d356512")]
    [InlineData("typescript", Sha)]
    public void RequireTags_RejectsACommit_WhenThePinIsNotMarkedPreview(string language, string commit)
    {
        var pins = PinFile.Parse(PinsJson(
            language == "csharp" ? commit : "4.6.0.0",
            language == "java" ? commit : "4.7.1.0",
            language == "typescript" ? commit : "v0.1.0"));

        var e = Assert.Throws<PinFileException>(() => PinFile.RequireReleaseTags(pins, new[] { language }, new StringWriter()));
        Assert.Contains($"the {language} pin '{commit}' is not a version tag", e.Message);
    }

    [Fact]
    public void RequireTags_OnlyChecksTheSelectedLanguages()
    {
        var pins = PinFile.Parse(PinsJson("4.6.0.0", "4.7.1.0", Sha, ",\"preview\":true"));

        PinFile.RequireReleaseTags(pins, new[] { "csharp" }, new StringWriter());
        Assert.Throws<PinFileException>(() => PinFile.RequireReleaseTags(pins, new[] { "go" }, new StringWriter()));
    }

    [Fact]
    public void Program_WithRequireTags_ExitsWith2ForACommitPin_AndNamesTheLanguage()
    {
        var path = Path.Combine(Path.GetTempPath(), "bx-pins-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, PinsJson("c29bdd943b46f4a245ff1eed39e5d5502d356512", "4.7.1.0", Sha, ",\"preview\":true"));
        try
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var exit = Bellatrix.TemplateApiCheck.Program.Run(new[] { "--pins", path, "--language", "csharp", "--require-tags" }, output, error);

            Assert.Equal(2, exit);
            Assert.Contains("--require-tags: the csharp pin", error.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Script_PassesRequireTagsToTheTool_AndTheReleaseWorkflowUsesIt()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "template-api-check.ps1"));
        Assert.Contains("\"--require-tags\"", script);

        var release = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "release.yml"));
        Assert.Contains("template-api-check.ps1 -RequireTags", release);
    }

    [Fact]
    public void EmbeddedPins_AreTheRepositoryFile_AsTheCliReadsThem()
    {
        var file = PinFile.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "framework-pins.json")));

        Assert.Equal(file.Keys.OrderBy(l => l, StringComparer.Ordinal), FrameworkPins.All.Keys.OrderBy(l => l, StringComparer.Ordinal));
        foreach (var (language, pin) in file)
        {
            Assert.Equal(pin.Ref, FrameworkPins.All[language].Ref);
            Assert.Equal(pin.Repo, FrameworkPins.All[language].Repo);
        }
    }

    [Fact]
    public void ExceptionsFile_ParsesAndEveryEntryHasAReason()
    {
        var entries = ExceptionsFile.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "framework-api-exceptions.json")));

        Assert.All(entries, e => Assert.False(string.IsNullOrWhiteSpace(e.Reason)));
        Assert.Throws<PinFileException>(() => ExceptionsFile.Parse("{\"exceptions\":[{\"language\":\"csharp\",\"file\":\"*\",\"name\":\"X\"}]}"));
        Assert.Throws<PinFileException>(() => ExceptionsFile.Parse("{\"exceptions\":[{\"language\":\"csharp\",\"file\":\"*\",\"name\":\"X\",\"reason\":\" \"}]}"));
    }

    [Fact]
    public void Rules_CoverTheSameLanguagesAndDomains_AsTheTemplates()
    {
        var rules = Rules.LoadEmbedded();
        // api only where the framework has an API module (C# Bellatrix.Api, Java bellatrix.api; TypeScript has none).
        Assert.Equal(new[] { "api", "desktop", "mobile", "web" }, rules.Languages["csharp"].Domains.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "api", "desktop", "mobile", "web" }, rules.Languages["java"].Domains.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "desktop", "mobile", "web" }, rules.Languages["typescript"].Domains.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.All(rules.Languages.Values, l => Assert.NotEmpty(l.Families));
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "framework-pins.json"))).Dispose();
    }
}

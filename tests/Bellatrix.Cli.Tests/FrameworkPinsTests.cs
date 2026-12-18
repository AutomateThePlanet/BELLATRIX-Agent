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

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// "lines v1" on the recorded raw records of <c>tests/fixtures/snapshot-lines/</c> (recorded from real pages by the
/// browser test in Bellatrix.Cli.E2E). The goldens (<c>*.lines.txt</c>) are owned by this class: regenerate them with
/// <c>BELLATRIX_UPDATE_GOLDEN=1</c>, read the diff, and explain it. No browser is needed here.
/// </summary>
public class SnapshotLinesFixtureTests
{
    public static readonly string[] Fixtures = { "react-hashed", "angular-vue", "shadow-dom", "deep-wrappers", "no-stable-signal", "locator-targets" };

    public static TheoryData<string> FixtureNames()
    {
        var data = new TheoryData<string>();
        foreach (var fixture in Fixtures)
        {
            data.Add(fixture);
        }

        return data;
    }

    public static TheoryData<string, string, bool> Goldens()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var fixture in Fixtures)
        {
            data.Add(fixture, fixture + ".lines.txt", false);
        }

        data.Add("no-stable-signal", "no-stable-signal.brittle.lines.txt", true);
        data.Add("locator-targets", "locator-targets.brittle.lines.txt", true);
        return data;
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void RecordedRecords_FormatToTheGoldenLines(string fixture, string golden, bool includeBrittle)
    {
        var actual = Format(fixture, includeBrittle).Text;
        var path = Path.Combine(Dir(), golden);

        if (Environment.GetEnvironmentVariable("BELLATRIX_UPDATE_GOLDEN") == "1" || !File.Exists(path))
        {
            File.WriteAllText(path, actual + "\n");
            Assert.True(Environment.GetEnvironmentVariable("BELLATRIX_UPDATE_GOLDEN") == "1",
                $"Golden '{golden}' was written; review it and re-run.");
            return;
        }

        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n").TrimEnd('\n'), actual);
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Lines_AreNumberedFromOneInOrder_AndFollowDocumentOrder(string fixture)
    {
        var lines = Format(fixture).Lines;

        Assert.NotEmpty(lines);
        for (var i = 0; i < lines.Count; i++)
        {
            Assert.StartsWith($"n{i + 1} ", lines[i]);
        }
    }

    [Theory]
    [InlineData("react-hashed", new[] { "Products", "Cart", "menu-toggle", "Sign in", "login-email", "login-password", "Remember me", "login-submit", "Cancel", "Need an account?", "Register" })]
    [InlineData("angular-vue", new[] { "Your cart", "Falcon 9 model", "Remove", "Coupon code", "Write the fixtures", "todo-delete", "Review the golden files", "Details" })]
    [InlineData("shadow-dom", new[] { "Shadow DOM", "Menu", "Search users", "Edit (slotted)", "Save", "Light DOM note", "After the shadow roots" })]
    [InlineData("deep-wrappers", new[] { "Checkout", "ships in two days", "Order total", "1,299.00", "Need help?", "Pay now", "Sign in" })]
    public void KnownMarkers_AppearInDocumentOrder(string fixture, string[] markers)
    {
        var text = Format(fixture).Text;

        var last = -1;
        foreach (var marker in markers)
        {
            var at = text.IndexOf(marker, last + 1, StringComparison.Ordinal);
            Assert.True(at > last, $"'{marker}' is missing or out of order in:\n{text}");
            last = at;
        }
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void DefaultOutput_ContainsNoGeneratedToken(string fixture)
    {
        var text = Format(fixture).Text;
        var generated = LoadRecords(fixture)
            .SelectMany(r => new[] { r.Attr("id"), r.Attr("for") }.Where(v => VolatilityRules.IsGeneratedId(v))
                .Concat((r.Attr("class") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(VolatilityRules.IsGeneratedClass)))
            .Distinct()
            .ToList();

        Assert.True(generated.Count > 0 || fixture is "deep-wrappers" or "shadow-dom", $"{fixture} should exercise generated tokens");
        foreach (var token in generated)
        {
            Assert.False(Regex.IsMatch(text, "(?<![\\w:-])" + Regex.Escape(token!) + "(?![\\w:-])"), $"generated token '{token}' leaked into:\n{text}");
        }

        Assert.DoesNotContain("~class", text);
    }

    [Fact]
    public void ReactFixture_KeepsStableSignals_AndDropsGeneratedOnes()
    {
        var text = Format("react-hashed").Text;

        Assert.Contains("data-testid=login-submit", text);
        Assert.Contains("class=\"MuiButton-root btn-primary\"", text);
        Assert.Contains("nav class=nav-item", text);
        Assert.Contains("class=is-active", text);
        Assert.Contains("id=remember", text);
        Assert.DoesNotContain("value=", text);
        Assert.DoesNotContain("checked", text);
        Assert.DoesNotContain("disabled", text);
        Assert.DoesNotContain("typed-by-user", text);
    }

    [Fact]
    public void ShadowFixture_HasHostChains_AndNothingFromTheClosedRoot()
    {
        var text = Format("shadow-dom").Text;

        Assert.Matches(new Regex(@"n\d+ \[S:app-shell\] button id=shell-menu "), text);
        Assert.Matches(new Regex(@"n\d+ \[S:app-shell>user-card\] input "), text);
        Assert.Matches(new Regex(@"n\d+ \[S:app-shell>user-card\] button class=primary-action "), text);
        Assert.Matches(new Regex(@"n\d+ \[S:app-shell\] button data-testid=slotted-edit "), text); // slotted: lives in the outer root
        Assert.Matches(new Regex(@"n\d+ p class=light-note "), text);
        Assert.Matches(new Regex(@"n\d+ button id=after-shadow "), text);
        Assert.DoesNotContain("SECRET-IN-CLOSED-ROOT", text);
        Assert.DoesNotContain("secret-button", text);

        // Every record the collector reported inside a shadow root carries its host chain.
        var hosted = LoadRecords("shadow-dom").Where(r => r.HostChain.Count > 0).ToList();
        Assert.NotEmpty(hosted);
        Assert.All(hosted, r => Assert.Contains(r.HostChain[0], new[] { "app-shell" }));
        Assert.Contains(hosted, r => r.HostChain.SequenceEqual(new[] { "app-shell", "user-card" }));
    }

    [Fact]
    public void WrapperFixture_PrintsEachTextOnce_AtTheLeaf()
    {
        var text = Format("deep-wrappers").Text;

        foreach (var leaf in new[] { "Checkout", "Your order ships in two days.", "Order total", "$1,299.00", "Need help?", "Pay now" })
        {
            Assert.Single(Regex.Matches(text, Regex.Escape(leaf)));
        }

        Assert.Contains("a href=/help {Need help?}", text);
        Assert.Contains("button data-testid=pay {Pay now}", text);
        Assert.Contains("div class=card", text); // the keyed wrapper is shown, without any of its descendants' text
        Assert.DoesNotContain("class=card {", text);
        Assert.Contains("{A deliberately long paragraph with irregular whitespace that keeps going until i...}", text);
        Assert.DoesNotContain("div {", text); // no anonymous wrapper repeats text
    }

    [Fact]
    public void TextTransformUppercase_DoesNotChangeThePrintedText()
    {
        var text = Format("deep-wrappers").Text;

        // The button is styled text-transform: uppercase (innerText would be "SIGN IN"); the DOM text is printed.
        Assert.Contains("button data-testid=shout {Sign in}", text);
        Assert.DoesNotContain("SIGN IN", text);
        Assert.DoesNotContain("{Sign}", text); // the spans inside the button are not repeated
        Assert.Single(Regex.Matches(text, "Sign in"));
    }

    [Fact]
    public void ReactFixture_DropsCounterClasses_ButKeepsTheReadableOne()
    {
        var text = Format("react-hashed").Text;

        Assert.Contains("section class=panel", text);
        Assert.DoesNotContain("page-item-3342", text);
        Assert.DoesNotContain("row-1287", text);
    }

    [Fact]
    public void NoStableSignalFixture_BrittleOptionBehavesAsSpecified()
    {
        var normal = Format("no-stable-signal").Text;
        var brittle = Format("no-stable-signal", includeBrittle: true).Text;

        // The icon button and the select have no stable signal and are dropped; the options and the labelled button stay.
        Assert.Equal("n1 option {Small}\nn2 option {Large}\nn3 button {Save}", normal);
        Assert.Contains("button ~class=css-7lk2dd", brittle);
        Assert.Contains("select ~class=sc-bdVaJa", brittle);
        Assert.Contains("button {Save}", brittle); // has text: needs no brittle key
        Assert.Single(Regex.Matches(brittle, "~class=css-7lk2dd"));
        Assert.DoesNotContain("div ", brittle); // wrappers are never brittle-listed
        Assert.DoesNotContain("svg", brittle);
        Assert.Equal(2, Regex.Matches(brittle, "~class=").Count); // the icon button and the select, nothing else
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void CollectorAndFormatter_AgreeOnWhichElementsAreInteractive(string fixture)
    {
        // textContent is collected for interactive elements only; the formatter's list must match the collector's.
        Assert.All(LoadRecords(fixture), r => Assert.Equal(r.IsInteractive, r.TextContent is not null));
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Records_ParentsPointBackwards_AndEveryFixtureReportsAnOverviewOfTheSize(string fixture)
    {
        var records = LoadRecords(fixture);
        var result = SnapshotLinesFormatter.Format(records);

        for (var i = 0; i < records.Count; i++)
        {
            Assert.True(records[i].Parent < i);
        }

        Assert.Equal(result.Lines.Count, result.TotalLines);
        Assert.True(result.ApproxTokens > 0);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void CollectorScript_IsEmbeddedAndMentionsEveryCollectedAttribute()
    {
        var script = SnapshotLinesCollector.Script;

        Assert.StartsWith("//", script);
        Assert.Contains("return (function", script);
        foreach (var attribute in new[] { "id", "data-testid", "data-test", "data-qa", "aria-label", "role", "name", "placeholder", "type", "href", "for", "class" })
        {
            Assert.Contains("'" + attribute + "'", script);
        }
    }

    private static SnapshotLinesResult Format(string fixture, bool includeBrittle = false)
        => SnapshotLinesFormatter.Format(LoadRecords(fixture), new SnapshotLinesOptions { IncludeBrittle = includeBrittle });

    private static IReadOnlyList<RawElementRecord> LoadRecords(string fixture)
        => RawElementRecord.ParseArray(File.ReadAllText(Path.Combine(Dir(), fixture + ".records.json")));

    private static string Dir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshot-lines"));
}

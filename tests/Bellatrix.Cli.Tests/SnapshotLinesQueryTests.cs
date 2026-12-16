using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The <c>find</c> modes over the printed lines (never over raw records): document order, max, total, truncated.</summary>
public class SnapshotLinesQueryTests
{
    private static SnapshotLinesQueryResult Run(string fixture, SnapshotLinesQueryMode mode, string? value, int max = 10)
        => SnapshotLinesQuery.Run(Entries(fixture), mode, value, max);

    [Fact]
    public void Text_MatchesTextAriaLabelAndPlaceholder_CaseInsensitive()
    {
        var byText = Run("react-hashed", SnapshotLinesQueryMode.Text, "SIGN IN");
        var byAria = Run("react-hashed", SnapshotLinesQueryMode.Text, "open MENU");
        var byPlaceholder = Run("react-hashed", SnapshotLinesQueryMode.Text, "you@example");

        Assert.Equal(new[] { "n6 h1 {Sign in}", "n13 button data-testid=login-submit type=submit class=\"MuiButton-root btn-primary\" {Sign in}" }, byText.Lines);
        Assert.Single(byAria.Lines);
        Assert.StartsWith("n5 button data-testid=menu-toggle", byAria.Lines[0]);
        Assert.Single(byPlaceholder.Lines);
        Assert.StartsWith("n8 input", byPlaceholder.Lines[0]);
    }

    [Fact]
    public void Text_IsMatchedUncut_ThoughThePrintedLineIsCut()
    {
        var result = Run("deep-wrappers", SnapshotLinesQueryMode.Text, "well past the eighty");

        Assert.Single(result.Lines);
        Assert.DoesNotContain("well past", result.Lines[0]); // the line itself stops at 80 characters
    }

    [Fact]
    public void Id_MatchesPrintedIdsOnly_GeneratedOnesNeverMatch()
    {
        Assert.Single(Run("react-hashed", SnapshotLinesQueryMode.Id, "remember").Lines);
        Assert.Single(Run("react-hashed", SnapshotLinesQueryMode.Id, "ROO").Lines); // contains, ci: id=root
        Assert.Empty(Run("react-hashed", SnapshotLinesQueryMode.Id, ":r0:").Lines);
        Assert.Empty(Run("react-hashed", SnapshotLinesQueryMode.Id, "input-48213").Lines);
        Assert.Empty(Run("react-hashed", SnapshotLinesQueryMode.Id, "panel-3f9a8c7d1e").Lines);
    }

    [Fact]
    public void DataTestid_AlsoMatchesDataTestAndDataQa()
    {
        Assert.Equal(4, Run("react-hashed", SnapshotLinesQueryMode.DataTestid, "login").Total);
        Assert.Single(Run("angular-vue", SnapshotLinesQueryMode.DataTestid, "remove-item").Lines);  // data-qa
        Assert.Single(Run("angular-vue", SnapshotLinesQueryMode.DataTestid, "todo-1").Lines);       // data-test
        Assert.Equal(3, Run("angular-vue", SnapshotLinesQueryMode.DataTestid, "todo").Total);
    }

    [Fact]
    public void Name_IsContains_Role_IsEquals()
    {
        Assert.Single(Run("react-hashed", SnapshotLinesQueryMode.Name, "EMAIL").Lines);
        Assert.Single(Run("web-demo", SnapshotLinesQueryMode.Role, "BANNER").Lines);
        Assert.Empty(Run("web-demo", SnapshotLinesQueryMode.Role, "ban").Lines);
        Assert.Empty(Run("web-demo", SnapshotLinesQueryMode.Role, "").Lines);
    }

    [Fact]
    public void Grep_MatchesEachPrintedFieldSeparately_SoAnchorsWork()
    {
        Assert.Single(Run("web-demo", SnapshotLinesQueryMode.Grep, "^Falcon 9$").Lines);          // the h2 text, not the link whose text starts with it
        Assert.Single(Run("web-demo", SnapshotLinesQueryMode.Grep, "^cart-contents$").Lines);     // one class token
        Assert.Single(Run("web-demo", SnapshotLinesQueryMode.Grep, "^submit$").Lines);            // the type
        Assert.Equal(6, Run("web-demo", SnapshotLinesQueryMode.Grep, "^button$").Total);          // the tag, and the class token of five links
        Assert.Single(Run("web-demo", SnapshotLinesQueryMode.Grep, "Falcon 9. to your cart").Lines); // aria-label
        Assert.Equal(2, Run("react-hashed", SnapshotLinesQueryMode.Grep, "^password$").Total); // the label's text and the input's name/type
    }

    [Fact]
    public void Grep_NeverMatchesGeneratedTokens_OrAnythingNotPrinted()
    {
        foreach (var hidden in new[] { "css-1m3qz4e", "Header_nav__x7Fk2", "sc-bdVaJa", ":r0:", "input-48213", "page-item-3342", "typed-by-user", "checked", "panel-3f9a8c7d1e" })
        {
            Assert.Empty(Run("react-hashed", SnapshotLinesQueryMode.Grep, Regex.Escape(hidden)).Lines);
        }

        Assert.Empty(Run("web-demo", SnapshotLinesQueryMode.Grep, "page-item-3342").Lines);
        Assert.Single(Run("react-hashed", SnapshotLinesQueryMode.Grep, "^btn-primary$").Lines);   // a printed class token matches on its own
    }

    [Fact]
    public void Interactive_ReturnsTheInteractiveLines_InDocumentOrder()
    {
        var result = Run("react-hashed", SnapshotLinesQueryMode.Interactive, null, max: 100);

        Assert.Equal(12, result.Total);
        Assert.Equal(12, result.Count);
        Assert.False(result.Truncated);
        var refs = result.Lines.Select(l => int.Parse(Regex.Match(l, @"^n(\d+) ").Groups[1].Value)).ToList();
        Assert.Equal(refs.Order().ToList(), refs);
        Assert.Contains(result.Lines, l => l.StartsWith("n7 label ", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Lines, l => l.StartsWith("n2 nav", StringComparison.Ordinal));
    }

    [Fact]
    public void Max_CapsTheLines_AndTotalAndTruncatedSayHowMuchWasLeftOut()
    {
        var capped = Run("web-demo", SnapshotLinesQueryMode.Interactive, null, max: 5);
        var all = Run("web-demo", SnapshotLinesQueryMode.Interactive, null, max: 100);

        Assert.Equal(5, capped.Count);
        Assert.Equal(46, capped.Total);
        Assert.True(capped.Truncated);
        Assert.Equal(all.Lines.Take(5), capped.Lines);
        Assert.Equal(46, all.Count);
        Assert.False(all.Truncated);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Max_MustBePositive(int max)
        => Assert.Throws<ArgumentOutOfRangeException>(() => Run("react-hashed", SnapshotLinesQueryMode.Interactive, null, max));

    [Fact]
    public void NoValue_MatchesNothing()
    {
        Assert.Empty(Run("react-hashed", SnapshotLinesQueryMode.Text, null).Lines);
        Assert.Empty(Run("react-hashed", SnapshotLinesQueryMode.Grep, "").Lines);
    }

    private static IReadOnlyList<SnapshotLinesEntry> Entries(string fixture)
        => WebSnapshotStore.Format(fixture == "web-demo"
            ? new WebSnapshotStore().LoadRecords(Path.Combine(ShopDir(), "web-demo-shop.records.json"))
            : WebSnapshotStoreTests.Records(fixture)).Entries;

    private static string ShopDir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshots"));
}

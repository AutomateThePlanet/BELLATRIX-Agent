using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>"lines v1" formatter rules on hand-built records (the fixture goldens are in <see cref="SnapshotLinesFixtureTests"/>).</summary>
public class SnapshotLinesFormatterTests
{
    private static RawElementRecord Rec(string tag, string? own = null, string? content = null, int parent = -1,
        bool visible = true, string[]? host = null, params (string Key, string Value)[] attrs)
        => new()
        {
            Tag = tag,
            Parent = parent,
            OwnText = own,
            TextContent = content,
            Visible = visible,
            HostChain = host?.ToList() ?? new List<string>(),
            Attrs = attrs.ToDictionary(a => a.Key, a => a.Value),
        };

    private static string Format(params RawElementRecord[] records) => SnapshotLinesFormatter.Format(records).Text;

    [Fact]
    public void Keys_AreInTheSpecifiedOrder_WithFullNames()
    {
        var record = Rec("input", attrs: new[]
        {
            ("class", "form-control wide"), ("for", "email"), ("href", "/x"), ("placeholder", "Email"), ("name", "email"),
            ("role", "textbox"), ("aria-label", "Email address"), ("data-qa", "qa"), ("data-test", "t"),
            ("data-testid", "tid"), ("id", "email"), ("type", "email"),
        });

        Assert.Equal(
            "n1 input id=email data-testid=tid data-test=t data-qa=qa aria-label=\"Email address\" role=textbox name=email "
            + "placeholder=Email type=email href=/x for=email class=\"form-control wide\"",
            Format(record));
    }

    [Fact]
    public void ValueAndStateAttributes_AreNeverPrinted()
    {
        var record = Rec("input", attrs: new[] { ("id", "agree"), ("value", "secret"), ("checked", ""), ("disabled", ""), ("selected", "") });

        Assert.Equal("n1 input id=agree", Format(record));
    }

    [Fact]
    public void Type_IsPrintedForInputAndButtonOnly()
    {
        var lines = Format(
            Rec("input", attrs: ("type", "text")),
            Rec("button", own: "Go", attrs: ("type", "submit")),
            Rec("a", own: "Home", attrs: new[] { ("type", "text/html"), ("href", "/") }));

        Assert.Equal("n1 input type=text\nn2 button type=submit {Go}\nn3 a href=/ {Home}", lines);
    }

    [Fact]
    public void Quoting_IsAppliedToValuesWithSpacesQuotesOrBackslashes()
    {
        var line = Format(Rec("button", attrs: new[] { ("aria-label", "Say \"hi\" now"), ("name", "a\\b") }));

        Assert.Equal("n1 button aria-label=\"Say \\\"hi\\\" now\" name=\"a\\\\b\"", line);
    }

    [Fact]
    public void GeneratedIdAndFor_AreDropped_ReadableOnesKept()
    {
        var lines = Format(
            Rec("input", attrs: new[] { ("id", ":r0:"), ("name", "q") }),
            Rec("label", own: "Search", attrs: new[] { ("for", ":r0:") }),
            Rec("label", own: "Name", attrs: new[] { ("for", "name") }));

        Assert.Equal("n1 input name=q\nn2 label {Search}\nn3 label for=name {Name}", lines);
    }

    [Fact]
    public void Class_KeepsOnlyReadableTokens_AtMostThree_WithoutDuplicates()
    {
        var line = Format(Rec("div", attrs: ("class", "css-1m3qz4e btn-primary Button_root__3xK9a nav-item is-active extra btn-primary")));

        Assert.Equal("n1 div class=\"btn-primary nav-item is-active\"", line);
    }

    [Fact]
    public void Href_IsCutAtSixtyCharacters()
    {
        var href = "https://demos.bellatrix.solutions/" + new string('a', 60);

        var line = Format(Rec("a", attrs: ("href", href)));

        Assert.Equal("n1 a href=" + href[..60] + "...", line);
    }

    [Fact]
    public void Text_IsOwnText_OrTextContentForAControlWithoutOwnText_Collapsed()
    {
        var lines = Format(
            Rec("p", own: "  Hello \n   world  "),
            Rec("button", content: "  Pay\n now ", attrs: ("name", "pay")),
            Rec("button", own: "Own", content: "Own and more", attrs: ("name", "own")),
            Rec("div", content: "textContent of a wrapper is not collected", attrs: ("id", "w")));

        Assert.Equal("n1 p {Hello world}\nn2 button name=pay {Pay now}\nn3 button name=own {Own}\nn4 div id=w", lines);
    }

    [Fact]
    public void Text_IsCutAtEightyCharacters()
    {
        var text = new string('x', 80) + "tail";

        var line = Format(Rec("p", own: text));

        Assert.Equal("n1 p {" + new string('x', 80) + "...}", line);
    }

    [Fact]
    public void SelectAndTextarea_ShowNoText_ButTheirOptionsDo()
    {
        var lines = Format(
            Rec("select", content: "Small\nLarge", attrs: ("name", "size")),
            Rec("option", own: "Small", content: "Small", parent: 0),
            Rec("textarea", own: "typed content", content: "typed content", attrs: ("name", "notes")));

        Assert.Equal("n1 select name=size\nn2 option {Small}\nn3 textarea name=notes", lines);
    }

    [Fact]
    public void AnonymousWrappersAndInvisibleElements_AreDropped()
    {
        var lines = Format(
            Rec("div"),
            Rec("div", attrs: ("class", "css-1m3qz4e")),
            Rec("span", own: "hidden text", visible: false),
            Rec("button", own: "Shown", visible: true));

        Assert.Equal("n1 button {Shown}", lines);
    }

    [Fact]
    public void Refs_AreSequentialInRecordOrder_AndShadowHostsArePrinted()
    {
        var lines = Format(
            Rec("h1", own: "Title"),
            Rec("div"),
            Rec("button", own: "Inner", host: new[] { "app-shell", "user-card" }),
            Rec("a", own: "Outer", host: new[] { "app-shell" }, attrs: ("href", "/")),
            Rec("p", own: "Light"));

        Assert.Equal(
            "n1 h1 {Title}\nn2 [S:app-shell>user-card] button {Inner}\nn3 [S:app-shell] a href=/ {Outer}\nn4 p {Light}", lines);
    }

    [Fact]
    public void KeylessTextInsideAControl_IsNotRepeated_ButKeyedOrUncoveredTextIs()
    {
        var lines = Format(
            Rec("a", content: "Need help?", attrs: ("href", "/help")),
            Rec("span", own: "Need help?", parent: 0),
            Rec("span", own: "Need", parent: 1),
            Rec("span", own: "keyed", parent: 0, attrs: ("class", "label")),
            Rec("label", own: "Name", content: "Name (required)", attrs: ("for", "n")),
            Rec("span", own: "(required)", parent: 4),
            Rec("span", own: "elsewhere", parent: 4));

        Assert.Equal(
            "n1 a href=/help {Need help?}\nn2 span class=label {keyed}\nn3 label for=n {Name}\nn4 span {elsewhere}", lines);
    }

    [Fact]
    public void Brittle_IsOffByDefault_AndGivesAnInteractiveElementOneGeneratedClass()
    {
        var records = new[]
        {
            Rec("div", attrs: ("class", "css-1m3qz4e")),
            Rec("button", attrs: ("class", "css-7lk2dd Foo_bar__a1B2c")),
            Rec("button", own: "Save", attrs: ("class", "css-4tt9xw")),
            Rec("select", attrs: ("class", "sc-bdVaJa")),
            Rec("button", attrs: new[] { ("class", "css-9xyz1k"), ("aria-label", "Close") }),
            Rec("span", attrs: ("class", "readable")),
        };

        var normal = SnapshotLinesFormatter.Format(records).Text;
        var brittle = SnapshotLinesFormatter.Format(records, new SnapshotLinesOptions { IncludeBrittle = true }).Text;

        Assert.Equal("n1 button {Save}\nn2 button aria-label=Close\nn3 span class=readable", normal);
        Assert.Equal(
            "n1 button ~class=css-7lk2dd\nn2 button {Save}\nn3 select ~class=sc-bdVaJa\nn4 button aria-label=Close\nn5 span class=readable",
            brittle);
    }

    [Fact]
    public void SizeGuard_ReportsTotalsAndTokens_AndMaxLinesSetsTruncated()
    {
        var records = Enumerable.Range(1, 10).Select(i => Rec("p", own: "line " + i)).ToArray();

        var full = SnapshotLinesFormatter.Format(records);
        var capped = SnapshotLinesFormatter.Format(records, new SnapshotLinesOptions { MaxLines = 4 });
        var exact = SnapshotLinesFormatter.Format(records, new SnapshotLinesOptions { MaxLines = 10 });

        Assert.Equal(10, full.TotalLines);
        Assert.False(full.Truncated);
        Assert.Equal((full.Text.Length + 3) / 4, full.ApproxTokens);

        Assert.True(capped.Truncated);
        Assert.Equal(10, capped.TotalLines);
        Assert.Equal(4, capped.Lines.Count);
        Assert.Equal(4, capped.Text.Split('\n').Length);
        Assert.Equal("n4 p {line 4}", capped.Lines[^1]);
        Assert.Equal((capped.Text.Length + 3) / 4, capped.ApproxTokens);
        Assert.True(capped.ApproxTokens < full.ApproxTokens);

        Assert.False(exact.Truncated);
    }

    [Fact]
    public void ShadowHosts_ArePrintedAsTagHashId_WhenTheIdIsStable_ElseAsTag()
    {
        var record = Rec("button", own: "Go", host: new[] { "div", "gen-host", "user-card", "x-card", "plain-host" });
        record.HostIds = new List<string> { "basicShadowHost", "host-3f9a8c7d1e", "", "has space", "" };

        var line = Format(record);

        Assert.Equal("n1 [S:div#basicShadowHost>gen-host>user-card>x-card>plain-host] button {Go}", line);
        Assert.Equal(new[] { "div#basicShadowHost", "gen-host", "user-card", "x-card", "plain-host" },
            SnapshotLinesFormatter.Format(new[] { record }).Entries[0].HostChain);
    }

    [Fact]
    public void ShadowHosts_WithoutIds_PrintAsBefore()
        => Assert.Equal("n1 [S:app-shell>user-card] button {Save}", Format(Rec("button", own: "Save", host: new[] { "app-shell", "user-card" })));

    [Fact]
    public void Entries_DescribeEveryPrintedLine_AndAreNotCappedByMaxLines()
    {
        var records = new[]
        {
            Rec("div"),
            Rec("a", content: "Home", host: new[] { "app-shell" }, attrs: new[] { ("href", "/"), ("class", "css-1m3qz4e nav-item") }),
            Rec("p", own: new string('x', 100)),
            Rec("button", own: "Go"),
        };

        var result = SnapshotLinesFormatter.Format(records, new SnapshotLinesOptions { MaxLines = 1 });

        Assert.Single(result.Lines);
        Assert.Equal(3, result.Entries.Count);
        var link = result.Entries[0];
        Assert.Equal((1, 1, "a"), (link.Ref, link.RecordIndex, link.Tag));
        Assert.Equal(result.Lines[0], link.Line);
        Assert.Equal(new[] { "app-shell" }, link.HostChain);
        Assert.Equal("/", link.Key("href"));
        Assert.Equal("nav-item", link.Key("class")); // the printed tokens only
        Assert.True(link.IsInteractive);
        Assert.Equal(100, result.Entries[1].Text.Length); // the full text, though the line is cut at 80
        Assert.Equal((3, 3), (result.Entries[2].Ref, result.Entries[2].RecordIndex));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MaxLines_MustBePositive(int maxLines)
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => SnapshotLinesFormatter.Format(Array.Empty<RawElementRecord>(), new SnapshotLinesOptions { MaxLines = maxLines }));

    [Fact]
    public void NoRecords_GiveAnEmptyResult()
    {
        var result = SnapshotLinesFormatter.Format(Array.Empty<RawElementRecord>());

        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(0, result.TotalLines);
        Assert.Equal(0, result.ApproxTokens);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void ParseArray_ReadsTheCollectorJson()
    {
        var records = RawElementRecord.ParseArray(
            "[{\"tag\":\"button\",\"parent\":0,\"attrs\":{\"role\":\"Tab Other\"},\"textContent\":\"x\",\"visible\":true,\"hostChain\":[\"a-b\"]}]");

        var record = Assert.Single(records);
        Assert.Equal("button", record.Tag);
        Assert.Equal(new[] { "a-b" }, record.HostChain);
        Assert.True(record.IsInteractive);
        Assert.True(new RawElementRecord { Tag = "div", Attrs = { ["role"] = "Tab Other" } }.IsInteractive);
        Assert.False(new RawElementRecord { Tag = "div", Attrs = { ["role"] = "presentation" } }.IsInteractive);
        Assert.Empty(RawElementRecord.ParseArray(""));
    }
}

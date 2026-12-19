using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The desktop half of lines v1: UIA page source -> raw records -> lines (docs/snapshot-lines-v1.md, "Desktop (UIA)").</summary>
public class DesktopLinesFormatterTests
{
    private static RawElementRecord Rec(string tag, string? automationId = null, string? name = null, string? className = null, bool visible = true, int parent = -1)
    {
        var record = new RawElementRecord { Tag = tag, Parent = parent, Visible = visible };
        if (automationId is not null) record.Attrs["AutomationId"] = automationId;
        if (name is not null) record.Attrs["Name"] = name;
        if (className is not null) record.Attrs["ClassName"] = className;
        return record;
    }

    private static string[] Lines(params RawElementRecord[] records) => DesktopLinesFormatter.Format(records).Lines.ToArray();

    [Fact]
    public void ALine_IsTheRefTheControlTypeAndTheKeysThatArePresent_InFixedOrder()
    {
        var lines = Lines(
            Rec("Window", name: "Calculator", className: "ApplicationFrameWindow"),
            Rec("Button", automationId: "num7Button", name: "Seven", className: "Button", parent: 0),
            Rec("Text", automationId: "CalculatorResults", name: "Display is 0", className: "TextBlock", parent: 0));

        Assert.Equal(new[]
        {
            "n1 Window Name=Calculator ClassName=ApplicationFrameWindow",
            "n2 Button AutomationId=num7Button Name=Seven",
            "n3 Text AutomationId=CalculatorResults Name=\"Display is 0\" ClassName=TextBlock",
        }, lines);
    }

    [Fact]
    public void ClassName_EqualToTheControlType_IsNotPrinted_EvenWithOtherCasing()
    {
        Assert.Equal(new[] { "n1 Button Name=OK" }, Lines(Rec("Button", name: "OK", className: "BUTTON")));
    }

    [Fact]
    public void GeneratedAutomationIdsAndClassNames_AreNotPrinted_AndNeitherAreTheirNeighboursAffected()
    {
        var lines = Lines(
            Rec("Edit", automationId: "1048593", name: "Customer", className: "WindowsForms10.EDIT.app.0.141b42a_r6_ad1"),
            Rec("Button", automationId: "btnSave", name: "Save"));

        Assert.Equal(new[] { "n1 Edit Name=Customer", "n2 Button AutomationId=btnSave Name=Save" }, lines);
    }

    [Fact]
    public void Name_IsCollapsed_Quoted_AndCutAtEighty_ButTheEntryKeepsTheWholeName()
    {
        var longName = "Open the  very\tlong " + new string('x', 100);
        var result = DesktopLinesFormatter.Format(new[]
        {
            Rec("Button", name: longName),
            Rec("Button", name: "Say \"hi\" \\ now"),
        });

        Assert.StartsWith("n1 Button Name=\"Open the very long xxx", result.Lines[0]);
        Assert.EndsWith("...\"", result.Lines[0]);
        Assert.Equal("Open the very long " + new string('x', 100), result.Entries[0].Text);
        Assert.Equal("n2 Button Name=\"Say \\\"hi\\\" \\\\ now\"", result.Lines[1]);
    }

    [Fact]
    public void AnUnnamedInteractiveControl_StillGetsALine_ButAnUnnamedContainerDoesNot()
    {
        var records = new[]
        {
            Rec("Pane"),
            Rec("Group", className: "NamedContainerAutomationPeer"),
            Rec("Edit", className: "Edit"),
            Rec("ComboBox"),
            Rec("Text"),
        };

        Assert.Equal(new[] { "n1 Edit", "n2 ComboBox" }, Lines(records));
    }

    [Fact]
    public void ANamedOrIdentifiedElement_IsKept_WhateverItsType()
    {
        Assert.Equal(new[] { "n1 Pane AutomationId=TitleBar", "n2 Group Name=\"Number pad\"", "n3 Image Name=Logo" },
            Lines(Rec("Pane", automationId: "TitleBar"), Rec("Group", name: "Number pad"), Rec("Image", name: "Logo")));
    }

    [Fact]
    public void ElementsThatAreOffscreen_HaveNoLine_ButStayInTheRecords()
    {
        var records = new[] { Rec("Button", name: "Shown"), Rec("Button", name: "Hidden", visible: false), Rec("Button", name: "Shown too") };

        var result = DesktopLinesFormatter.Format(records);

        Assert.Equal(new[] { "n1 Button Name=Shown", "n2 Button Name=\"Shown too\"" }, result.Lines);
        Assert.Equal(new[] { 0, 2 }, result.Entries.Select(e => e.RecordIndex));
        Assert.Equal(3, records.Length);
    }

    [Fact]
    public void ARefIsTheLinesOrdinal_InDocumentOrder()
    {
        var result = DesktopLinesFormatter.Format(new[] { Rec("Window", name: "W"), Rec("Pane"), Rec("Button", name: "A"), Rec("Button", name: "B") });

        Assert.Equal(new[] { 1, 2, 3 }, result.Entries.Select(e => e.Ref));
        Assert.Equal(new[] { 0, 2, 3 }, result.Entries.Select(e => e.RecordIndex));
    }

    [Fact]
    public void Brittle_PrintsTheGeneratedHandle_OnlyOnRequest_AndOnlyWhenNothingElseIdentifiesTheControl()
    {
        var records = new[]
        {
            Rec("Edit", automationId: "1048593"),
            Rec("Edit", className: "WindowsForms10.EDIT.app.0.141b42a_r6_ad1"),
            Rec("Edit", automationId: "5113850", name: "Named"),
        };

        Assert.Equal(new[] { "n1 Edit", "n2 Edit", "n3 Edit Name=Named" },
            DesktopLinesFormatter.Format(records).Lines);
        Assert.Equal(new[] { "n1 Edit ~AutomationId=1048593", "n2 Edit ~ClassName=WindowsForms10.EDIT.app.0.141b42a_r6_ad1", "n3 Edit Name=Named" },
            DesktopLinesFormatter.Format(records, new SnapshotLinesOptions { IncludeBrittle = true }).Lines);
    }

    [Fact]
    public void Brittle_DoesNotMarkAClassThatIsJustTheControlType()
    {
        // A nameless WPF CheckBox has ClassName=CheckBox: not generated, only redundant, and the builder offers no brittle candidate for it.
        var records = new[] { Rec("CheckBox", className: "CheckBox") };

        Assert.Equal(new[] { "n1 CheckBox" },
            DesktopLinesFormatter.Format(records, new SnapshotLinesOptions { IncludeBrittle = true }).Lines);
    }

    [Fact]
    public void MaxLines_CapsTheOutput_ButCountsEveryLine()
    {
        var records = Enumerable.Range(1, 5).Select(i => Rec("Button", name: "B" + i)).ToArray();

        var result = DesktopLinesFormatter.Format(records, new SnapshotLinesOptions { MaxLines = 2 });

        Assert.Equal(2, result.Lines.Count);
        Assert.Equal(5, result.TotalLines);
        Assert.True(result.Truncated);
        Assert.Equal(5, result.Entries.Count);
        Assert.Equal("n1 Button Name=B1\nn2 Button Name=B2", result.Text);
        Assert.Equal((result.Text.Length + 3) / 4, result.ApproxTokens);
    }

    [Fact]
    public void Entries_CarryThePrintedKeys_TheWholeName_AndInteractivity()
    {
        var entry = DesktopLinesFormatter.Format(new[] { Rec("Button", automationId: "ok", name: "OK") }).Entries.Single();

        Assert.Equal("Button", entry.Tag);
        Assert.Equal("ok", entry.Key("AutomationId"));
        Assert.Equal("OK", entry.Key("Name"));
        Assert.Equal("OK", entry.Text);
        Assert.True(entry.IsInteractive);
        Assert.False(DesktopLinesFormatter.Format(new[] { Rec("Text", name: "label") }).Entries.Single().IsInteractive);
    }

    [Fact]
    public void RuntimeId_AndOtherStateAttributes_NeverReachALine()
    {
        var record = Rec("Button", automationId: "ok", name: "OK");
        record.Attrs["RuntimeId"] = "42.1018";
        record.Attrs["IsEnabled"] = "False";

        var line = Lines(record).Single();

        Assert.Equal("n1 Button AutomationId=ok Name=OK", line);
        Assert.DoesNotContain("42.1018", line);
    }

    // ---- page source -> records ----

    private const string Source = """
        <?xml version="1.0" encoding="utf-16"?>
        <Window AutomationId="" ClassName="ApplicationFrameWindow" IsOffscreen="False" Name="Sample &amp; Co" RuntimeId="42.1050" ProcessId="1">
        <Pane AutomationId="TitleBar" ClassName="" IsOffscreen="False" Name="" RuntimeId="42.1044">
        <Button AutomationId="Minimize" ClassName="Button" IsOffscreen="False" Name="Minimize" RuntimeId="42.1041" />
        <Button AutomationId="Close" ClassName="Button" IsOffscreen="False" Name="Close" RuntimeId="42.1042" />
        </Pane>
        <ListItem AutomationId="" ClassName="ListViewItem" IsOffscreen="True" Name="Hidden" RuntimeId="42.1060" />
        <Edit AutomationId="Search" ClassName="TextBox" Name="" RuntimeId="42.1061" />
        </Window>
        """;

    [Fact]
    public void ThePageSource_BecomesOneRecordPerElement_WithTheParentIndex_AndOriginalCasing()
    {
        var records = DesktopPageSourceParser.Parse(Source);

        Assert.Equal(new[] { "Window", "Pane", "Button", "Button", "ListItem", "Edit" }, records.Select(r => r.Tag));
        Assert.Equal(new[] { -1, 0, 1, 1, 0, 0 }, records.Select(r => r.Parent));
        Assert.Equal(new[] { true, true, true, true, false, true }, records.Select(r => r.Visible));
    }

    [Fact]
    public void TheRecords_KeepOnlyTheNonEmptyIdentityAttributes_AndRuntimeId_Decoded()
    {
        var records = DesktopPageSourceParser.Parse(Source);

        Assert.Equal("Sample & Co", records[0].Attr("Name"));
        Assert.Null(records[0].Attr("AutomationId"));
        Assert.Equal("42.1050", records[0].Attr("RuntimeId"));
        Assert.Null(records[0].Attr("ProcessId"));
        Assert.Null(records[1].Attr("Name"));
        Assert.Equal("TitleBar", records[1].Attr("AutomationId"));
    }

    [Fact]
    public void ThePageSource_FormatsToTheLines_WithoutHiddenOrUnnamedContainers()
    {
        var result = DesktopLinesFormatter.Format(DesktopPageSourceParser.Parse(Source));

        Assert.Equal(new[]
        {
            "n1 Window Name=\"Sample & Co\" ClassName=ApplicationFrameWindow",
            "n2 Pane AutomationId=TitleBar",
            "n3 Button AutomationId=Minimize Name=Minimize",
            "n4 Button AutomationId=Close Name=Close",
            "n5 Edit AutomationId=Search ClassName=TextBox",
        }, result.Lines);
    }

    [Fact]
    public void AnEmptyPageSource_GivesNoRecords()
    {
        Assert.Empty(DesktopPageSourceParser.Parse(""));
        Assert.Empty(DesktopLinesFormatter.Format(Array.Empty<RawElementRecord>()).Lines);
    }
}

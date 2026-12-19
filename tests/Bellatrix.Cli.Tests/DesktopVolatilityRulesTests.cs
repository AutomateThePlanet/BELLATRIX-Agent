using Bellatrix.Execution.Snapshots.Desktop;
using Xunit;

namespace Bellatrix.Cli.Tests;

public class DesktopVolatilityRulesTests
{
    public static readonly TheoryData<string, string> GeneratedAutomationIds = new()
    {
        { "0b9f3c1e-4a5b-4c6d-8e7f-1a2b3c4d5e6f", "guid" },
        { "{0B9F3C1E-4A5B-4C6D-8E7F-1A2B3C4D5E6F}", "guid" },
        { "ListItem_0b9f3c1e-4a5b-4c6d-8e7f-1a2b3c4d5e6f", "guid" },
        { "0x0003A2F4", "hex-handle" },
        { "1A2B3C4D5E", "hex-suffix" },
        { "panel-3f9a8c7d1e", "hex-suffix" },
        { "1048593", "numeric-id" },
        { "5113850", "numeric-id" },
        { "66052", "numeric-id" },     // window handles seen in real WinForms recordings
        { "66150", "numeric-id" },
        { "131586", "numeric-id" },
        { "65536", "numeric-id" },
        { "99999", "numeric-id" },
        { "row_12871", "numeric-suffix" },
        { "ember12345", "numeric-suffix" },
    };

    public static readonly TheoryData<string> HandWrittenAutomationIds = new()
    {
        "num7Button", "equalButton", "CalculatorResults", "TitleBar", "PART_Content", "txtName1", "button1", "15", "1001", "Item-24", "65535", "40001",
        "StandardOperators", "deadbeef", "menuItem_File", "AppBar",
    };

    public static readonly TheoryData<string, string> GeneratedClassNames = new()
    {
        { "WindowsForms10.EDIT.app.0.141b42a_r6_ad1", "winforms-hashed" },
        { "WindowsForms10.Window.8.app.0.2bf8098_r11_ad1", "winforms-hashed" },
        { "HwndWrapper[App.exe;;3f9a8c7d-1e2b-4c5d-9e8f-0a1b2c3d4e5f]", "hwndwrapper" },
        { ".NET-BroadcastEventWindow.4.0.0.0.34f5e9", "hex-suffix" },
        { "Widget_0b9f3c1e-4a5b-4c6d-8e7f-1a2b3c4d5e6f", "guid" },
    };

    public static readonly TheoryData<string> HandWrittenClassNames = new()
    {
        "Button", "Edit", "TextBlock", "ApplicationFrameWindow", "NamedContainerAutomationPeer", "Windows.UI.Core.CoreWindow",
        "Chrome_WidgetWin_1", "ListViewItem", "WindowsForms10", "deadbeef", "Qt5QWindowIcon",
    };

    [Theory]
    [MemberData(nameof(GeneratedAutomationIds))]
    public void GeneratedAutomationIds_AreReportedWithTheirRule(string id, string rule)
    {
        Assert.Equal(rule, DesktopVolatilityRules.MatchingRule(id, DesktopTokenKind.AutomationId));
        Assert.True(DesktopVolatilityRules.IsGeneratedAutomationId(id));
    }

    [Theory]
    [MemberData(nameof(HandWrittenAutomationIds))]
    public void HandWrittenAutomationIds_AreNotGenerated(string id)
        => Assert.Null(DesktopVolatilityRules.MatchingRule(id, DesktopTokenKind.AutomationId));

    [Theory]
    [MemberData(nameof(GeneratedClassNames))]
    public void GeneratedClassNames_AreReportedWithTheirRule(string name, string rule)
    {
        Assert.Equal(rule, DesktopVolatilityRules.MatchingRule(name, DesktopTokenKind.ClassName));
        Assert.True(DesktopVolatilityRules.IsGeneratedClassName(name));
    }

    [Theory]
    [MemberData(nameof(HandWrittenClassNames))]
    public void HandWrittenClassNames_AreNotGenerated(string name)
        => Assert.Null(DesktopVolatilityRules.MatchingRule(name, DesktopTokenKind.ClassName));

    [Fact]
    public void EmptyTokens_AreNeverGenerated()
    {
        Assert.False(DesktopVolatilityRules.IsGeneratedAutomationId(null));
        Assert.False(DesktopVolatilityRules.IsGeneratedAutomationId("  "));
        Assert.False(DesktopVolatilityRules.IsGeneratedClassName(""));
    }

    [Fact]
    public void ClassOnlyRules_DoNotApplyToAutomationIds_AndTheOtherWayRound()
    {
        // numeric ids are an AutomationId thing; a numeric ClassName is not judged by them.
        Assert.False(DesktopVolatilityRules.IsGeneratedClassName("1048593"));
        // the WinForms hash is a ClassName thing.
        Assert.False(DesktopVolatilityRules.IsGeneratedAutomationId("WindowsForms10.EDIT.app.0.141b42a_r6_ad1"));
    }

    [Fact]
    public void EveryRuleHasAName_AndTheNamesAreUnique()
    {
        Assert.NotEmpty(DesktopVolatilityRules.RuleNames);
        Assert.Equal(DesktopVolatilityRules.RuleNames.Count, DesktopVolatilityRules.RuleNames.Distinct().Count());
    }
}

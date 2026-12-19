using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Desktop;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// Snapshot store + narrow-query tests. Pure over node dictionaries — no live driver.
/// </summary>
public class SnapshotTests
{
    private static List<Dictionary<string, object>> SampleNodes() => new()
    {
        new() { ["Tag"] = "Button", ["ControlType"] = "Button", ["Name"] = "Login", ["AutomationId"] = "loginBtn" },
        new() { ["Tag"] = "Edit", ["ControlType"] = "Edit", ["Name"] = "Username", ["AutomationId"] = "user" },
        new() { ["Tag"] = "Text", ["ControlType"] = "Text", ["Name"] = "Welcome to the Login page" },
    };

    [Fact]
    public void Store_Save_ReturnsCompactReference_AndRoundTrips()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"bellatrix-snap-{Guid.NewGuid():N}");
        try
        {
            var store = new SnapshotStore(dir);
            var reference = store.Save("session-1", SampleNodes());

            Assert.Equal(3, reference.ElementCount);
            Assert.Equal("session-1", reference.SessionId);
            Assert.True(File.Exists(reference.Path));
            Assert.True(reference.Summary.ContainsKey("interactive"));
            Assert.Equal(2, Convert.ToInt32(reference.Summary["interactive"])); // Button + Edit, not Text

            var reloaded = store.Load(reference.Path);
            Assert.Equal(3, reloaded.Count);
            Assert.Equal("Button", reloaded[0]["ControlType"].ToString());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Query_ByControlType_MatchesButton()
    {
        var results = SnapshotQuery.Run(SampleNodes(), SnapshotQueryMode.ControlType, "Button");
        Assert.Single(results);
        Assert.Equal("loginBtn", results[0]["AutomationId"].ToString());
    }

    [Fact]
    public void Query_ByText_MatchesNameSubstring_CaseInsensitive()
    {
        var results = SnapshotQuery.Run(SampleNodes(), SnapshotQueryMode.Text, "login");
        Assert.Equal(2, results.Count); // "Login" button + "Welcome to the Login page" text
    }

    [Fact]
    public void Query_InteractiveOnly_ExcludesStaticText()
    {
        var results = SnapshotQuery.Run(SampleNodes(), SnapshotQueryMode.Interactive, null);
        Assert.Equal(2, results.Count);
        Assert.DoesNotContain(results, n => n["ControlType"].ToString() == "Text");
    }

    // F2 — a ControlType-only interactive control (no Name, no AutomationId) must be RETAINED so the
    // locator specialist can still reach it; nameless non-interactive chrome stays pruned.
    [Fact]
    public void DesktopLines_RetainInteractiveControl_WithoutNameOrAutomationId()
    {
        var result = DesktopLinesFormatter.Format(DesktopPageSourceParser.Parse("<Button />"));

        var entry = Assert.Single(result.Entries);
        Assert.Equal("Button", entry.Tag);
        Assert.Equal("n1 Button", entry.Line);
        Assert.Empty(entry.Keys);
    }

    [Fact]
    public void DesktopLines_DropNamelessNonInteractiveChrome()
    {
        var result = DesktopLinesFormatter.Format(DesktopPageSourceParser.Parse("<Pane />"));

        Assert.Empty(result.Entries);
    }

    [Fact]
    public void DesktopLines_RetainNamedElement_Unchanged()
    {
        var result = DesktopLinesFormatter.Format(DesktopPageSourceParser.Parse("<Edit Name=\"Username\" />"));

        var entry = Assert.Single(result.Entries);
        Assert.Equal("Username", entry.Key("Name"));
        Assert.Equal("Edit", entry.Tag);
    }
}

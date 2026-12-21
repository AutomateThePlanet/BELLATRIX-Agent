using System.Text.Json;
using Bellatrix.Execution.SessionMounting;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The desktop verbs added in 3.4.0 (double-click, right-click, check, uncheck, select, wait-visible/-enabled/-gone, an element
/// screenshot), over real HTTP against the fake driver server. Each test reads the requests the driver received, so the wire
/// forms are pinned: WinAppDriver 1.2 gets the legacy JSON Wire mouse commands (measured in the Desktop E2E probe; its W3C actions refuse a
/// mouse and it has no <c>windows:</c> scripts), NovaWindows gets the <c>windows:</c> scripts its documentation lists. The NovaWindows bodies are
/// derived from that documentation and are NOT verified against a live driver.
/// </summary>
public class DesktopNewVerbsTests : IDisposable
{
    private const string Session = "/session/existing-session-id";
    private const string ByAgree = "//*[@AutomationId='Agree']";
    private const string W3CElementKey = "element-6066-11e4-a52e-4f735466cecf";

    private readonly TempRepo _repo = new();
    private readonly List<IDisposable> _servers = new();

    public void Dispose()
    {
        foreach (var server in _servers)
        {
            server.Dispose();
        }

        _repo.Dispose();
    }

    // ----- double-click, right-click -----

    [Fact]
    public void DoubleClick_WinAppDriver_MovesToTheElement_ThenSendsTheLegacyDoubleClick()
    {
        var server = Server("WinAppDriver");

        var run = Run("desktop", "double-click", "--session", "d1", "--locator", ByAgree);

        AssertOk(run);
        var wire = Wire(server);
        Assert.Equal(new[] { $"POST {Session}/moveto", $"POST {Session}/doubleclick" }, wire.Where(r => r.Path.EndsWith("/moveto") || r.Path.EndsWith("/doubleclick")).Select(r => $"{r.Method} {r.Path}"));
        Assert.Equal("e0", JsonDocument.Parse(wire.Single(r => r.Path.EndsWith("/moveto")).Body).RootElement.GetProperty("element").GetString());
        Assert.DoesNotContain(wire, r => r.Path.EndsWith("/actions") || r.Path.EndsWith("/execute/sync")); // both are refused by WinAppDriver 1.2
    }

    [Fact]
    public void RightClick_WinAppDriver_MovesToTheElement_ThenClicksWithMouseButton2()
    {
        var server = Server("WinAppDriver");

        var run = Run("desktop", "right-click", "--session", "d1", "--locator", ByAgree);

        AssertOk(run);
        var wire = Wire(server);
        var click = wire.Single(r => r.Method == "POST" && r.Path == $"{Session}/click"); // the session-level click, not /element/e0/click
        Assert.Equal(2, JsonDocument.Parse(click.Body).RootElement.GetProperty("button").GetInt32());
        Assert.True(wire.ToList().FindIndex(r => r.Path.EndsWith("/moveto")) < wire.ToList().IndexOf(click));
        Assert.DoesNotContain(wire, r => r.Path.EndsWith("/actions") || r.Path.EndsWith("/execute/sync"));
    }

    [Theory]
    [InlineData("double-click")]
    [InlineData("right-click")]
    [InlineData("check")]
    [InlineData("uncheck")]
    public void APointerOrToggleVerb_OnADisabledElement_IsElementNotInteractable_AndSendsNoInput(string verb)
    {
        var server = Server("WinAppDriver");
        server.EnabledAnswer = false; // WinAppDriver answers success and does nothing for a disabled element (measured): the verbs refuse it themselves

        var run = Run("desktop", verb, "--session", "d1", "--locator", ByAgree);

        AssertError(run, "element_not_interactable", "The element is disabled");
        Assert.DoesNotContain(Wire(server), r => r.Path.EndsWith("/moveto") || r.Path.EndsWith("/doubleclick") || r.Path.EndsWith("/click"));
    }

    [Fact]
    public void DoubleClick_NovaWindows_RunsTheWindowsClickScript_WithTimes2()
    {
        var server = Server("NovaWindows");

        var run = Run("desktop", "double-click", "--session", "d1", "--locator", ByAgree);

        AssertOk(run);
        var script = Script(server);
        Assert.Equal("windows: click", script.GetProperty("script").GetString());
        var args = script.GetProperty("args")[0];
        Assert.Equal("e0", args.GetProperty("elementId").GetString());
        Assert.Equal(2, args.GetProperty("times").GetInt32());
        Assert.DoesNotContain(Wire(server), r => r.Path.EndsWith("/moveto") || r.Path.EndsWith("/doubleclick"));
    }

    [Fact]
    public void RightClick_NovaWindows_RunsTheWindowsClickScript_WithButtonRight()
    {
        var server = Server("NovaWindows");

        var run = Run("desktop", "right-click", "--session", "d1", "--locator", ByAgree);

        AssertOk(run);
        var script = Script(server);
        Assert.Equal("windows: click", script.GetProperty("script").GetString());
        var args = script.GetProperty("args")[0];
        Assert.Equal("e0", args.GetProperty("elementId").GetString());
        Assert.Equal("right", args.GetProperty("button").GetString());
        Assert.False(args.TryGetProperty("times", out _));
    }

    // ----- check, uncheck -----

    [Fact]
    public void Check_WhenAlreadyChecked_ClicksNothing_AndSaysUnchanged()
    {
        var server = Server("WinAppDriver");
        server.Attributes["Toggle.ToggleState"] = "1";

        var run = Run("desktop", "check", "--session", "d1", "--locator", ByAgree);

        var ok = AssertOk(run);
        Assert.True(ok.GetProperty("checked").GetBoolean());
        Assert.False(ok.GetProperty("changed").GetBoolean());
        Assert.DoesNotContain(Wire(server), r => r.Path.EndsWith("/click"));
    }

    [Theory]
    [InlineData("check", "0", "1", true)]
    [InlineData("uncheck", "1", "0", false)]
    public void CheckAndUncheck_WinAppDriver_ReadTheToggleState_ClickOnce_AndVerify(string verb, string before, string after, bool wanted)
    {
        var server = Server("WinAppDriver");
        server.Attributes["Toggle.ToggleState"] = before;
        server.OnRequest = (method, path) => { if (method == "POST" && path.EndsWith("/click")) server.Attributes["Toggle.ToggleState"] = after; };

        var run = Run("desktop", verb, "--session", "d1", "--locator", ByAgree);

        var ok = AssertOk(run);
        Assert.Equal(wanted, ok.GetProperty("checked").GetBoolean());
        Assert.True(ok.GetProperty("changed").GetBoolean());
        Assert.Single(Wire(server), r => r.Method == "POST" && r.Path.EndsWith("/click"));
        Assert.Contains(Wire(server), r => r.Method == "GET" && r.Path.EndsWith("/attribute/Toggle.ToggleState"));
    }

    [Fact]
    public void Check_NovaWindows_ReadsTheToggleStateWithTheWindowsScript()
    {
        var server = Server("NovaWindows");
        server.ExecuteAnswer = "\"Off\"";
        server.OnRequest = (method, path) => { if (method == "POST" && path.EndsWith("/click")) server.ExecuteAnswer = "\"On\""; };

        var run = Run("desktop", "check", "--session", "d1", "--locator", ByAgree);

        Assert.True(AssertOk(run).GetProperty("changed").GetBoolean());
        var script = Script(server);
        Assert.Equal("windows: getToggleState", script.GetProperty("script").GetString());
        Assert.Equal("e0", script.GetProperty("args")[0].GetProperty(W3CElementKey).GetString()); // the element itself, as the documentation shows
        Assert.DoesNotContain(Wire(server), r => r.Path.EndsWith("/attribute/Toggle.ToggleState"));
    }

    [Fact]
    public void Check_OnAnElementWithNoToggleState_IsElementNotInteractable_WithAClearMessage()
    {
        var server = Server("WinAppDriver");
        server.Attributes["Toggle.ToggleState"] = null;

        var run = Run("desktop", "check", "--session", "d1", "--locator", ByAgree);

        AssertError(run, "element_not_interactable", "reports no toggle state");
        Assert.DoesNotContain(Wire(server), r => r.Path.EndsWith("/click"));
    }

    [Fact]
    public void Check_WhenTheStateNeverChanges_FailsAfterTwoClicks()
    {
        var server = Server("WinAppDriver");
        server.Attributes["Toggle.ToggleState"] = "0";

        var run = Run("desktop", "check", "--session", "d1", "--locator", ByAgree);

        AssertError(run, "element_not_interactable", "did not become checked");
        Assert.Equal(2, Wire(server).Count(r => r.Method == "POST" && r.Path.EndsWith("/click")));
    }

    // ----- select -----

    private const string ComboPage = "<Window><ComboBox AutomationId=\"Fruit\"><ListItem Name=\"Apple\" /><ListItem Name=\"Banana\" /><ListItem Name=\"O'Brien\" /></ComboBox></Window>";
    private const string ByFruit = "//*[@AutomationId='Fruit']";

    [Fact]
    public void Select_ComboBox_ExpandsIt_ClicksTheItemByExactName_AndChecksWhatTheBoxShows()
    {
        var server = Server("WinAppDriver", ComboPage);
        server.Attributes["ControlType"] = "ControlType.ComboBox";
        server.Attributes["ExpandCollapse.ExpandCollapseState"] = "Collapsed";
        server.TextAnswer = "Banana";

        var run = Run("desktop", "select", "--session", "d1", "--locator", ByFruit, "--text", "Banana");

        var ok = AssertOk(run);
        Assert.Equal("Banana", ok.GetProperty("selected").GetString());
        Assert.True(ok.GetProperty("verified").GetBoolean());
        var wire = Wire(server);
        Assert.Equal(2, wire.Count(r => r.Method == "POST" && r.Path.EndsWith("/click"))); // the box, then the item
        var lookup = wire.Single(r => r.Path.EndsWith("/elements") && r.Body.Contains("ListItem"));
        Assert.Contains(".//ListItem[@Name='Banana']", JsonDocument.Parse(lookup.Body).RootElement.GetProperty("value").GetString());
    }

    [Fact]
    public void Select_ComboBoxAlreadyExpanded_IsNotClickedOpenAgain()
    {
        var server = Server("WinAppDriver", ComboPage);
        server.Attributes["ControlType"] = "ControlType.ComboBox";
        server.Attributes["ExpandCollapse.ExpandCollapseState"] = "Expanded";
        server.TextAnswer = "Apple";

        var run = Run("desktop", "select", "--session", "d1", "--locator", ByFruit, "--text", "Apple");

        AssertOk(run);
        Assert.Single(Wire(server), r => r.Method == "POST" && r.Path.EndsWith("/click")); // only the item
    }

    [Fact]
    public void Select_AnItemNameWithAnApostrophe_IsQuotedInTheXPath()
    {
        var server = Server("WinAppDriver", ComboPage);
        server.Attributes["ControlType"] = "ControlType.ComboBox";
        server.Attributes["ExpandCollapse.ExpandCollapseState"] = "Expanded";
        server.TextAnswer = "O'Brien";

        var run = Run("desktop", "select", "--session", "d1", "--locator", ByFruit, "--text", "O'Brien");

        Assert.Equal("O'Brien", AssertOk(run).GetProperty("selected").GetString());
    }

    [Fact]
    public void Select_ComboBox_WhoseTextDiffersAfterTheClick_IsElementNotInteractable()
    {
        var server = Server("WinAppDriver", ComboPage);
        server.Attributes["ControlType"] = "ControlType.ComboBox";
        server.Attributes["ExpandCollapse.ExpandCollapseState"] = "Expanded";
        server.TextAnswer = "Apple";

        var run = Run("desktop", "select", "--session", "d1", "--locator", ByFruit, "--text", "Banana");

        AssertError(run, "element_not_interactable", "the combo box shows 'Apple'");
    }

    [Fact]
    public void Select_AnItemThatIsNotThere_IsElementNotFound_AndTheBoxItOpenedIsClosedAgain()
    {
        var server = Server("WinAppDriver", ComboPage);
        server.Attributes["ControlType"] = "ControlType.ComboBox";
        server.Attributes["ExpandCollapse.ExpandCollapseState"] = "Collapsed";

        var run = Run("desktop", "select", "--session", "d1", "--locator", ByFruit, "--text", "Cherry");

        AssertError(run, "element_not_found", "No item named 'Cherry'");
        Assert.Equal(2, Wire(server).Count(r => r.Method == "POST" && r.Path.EndsWith("/click"))); // opened, then closed
    }

    [Theory]
    [InlineData("True", true)]
    [InlineData(null, false)]
    public void Select_ListBox_NeedsNoExpanding_AndReadsSelectionItemIsSelected(string? isSelected, bool verified)
    {
        var server = Server("WinAppDriver", "<Window><List AutomationId=\"Colors\"><ListItem Name=\"Green\" /></List></Window>");
        server.Attributes["ControlType"] = "ControlType.List";
        server.Attributes["SelectionItem.IsSelected"] = isSelected;

        var run = Run("desktop", "select", "--session", "d1", "--locator", "//*[@AutomationId='Colors']", "--text", "Green");

        var ok = AssertOk(run);
        Assert.Equal(verified, ok.GetProperty("verified").GetBoolean());
        Assert.Single(Wire(server), r => r.Method == "POST" && r.Path.EndsWith("/click")); // the item only
    }

    [Fact]
    public void Select_ListBox_ThatDoesNotReportTheItemSelected_IsElementNotInteractable()
    {
        var server = Server("WinAppDriver", "<Window><List AutomationId=\"Colors\"><ListItem Name=\"Green\" /></List></Window>");
        server.Attributes["ControlType"] = "ControlType.List";
        server.Attributes["SelectionItem.IsSelected"] = "False";

        var run = Run("desktop", "select", "--session", "d1", "--locator", "//*[@AutomationId='Colors']", "--text", "Green");

        AssertError(run, "element_not_interactable", "does not report it as selected");
    }

    // ----- wait-visible, wait-enabled, wait-gone -----

    private const string WaitPage = "<Window><Text AutomationId=\"Later\" /></Window>";
    private const string ByLater = "//*[@AutomationId='Later']";

    [Fact]
    public void WaitVisible_ReturnsAsSoonAsTheElementIsDisplayed_AndSaysHowLongItWaited()
    {
        var server = Server("WinAppDriver", WaitPage);
        server.DisplayedAnswer = false;
        var polls = 0;
        server.OnRequest = (method, path) => { if (method == "POST" && path.EndsWith("/elements") && ++polls == 3) server.DisplayedAnswer = true; };

        var run = Run("desktop", "wait-visible", "--session", "d1", "--locator", ByLater, "--timeout-ms", "10000");

        var ok = AssertOk(run);
        Assert.Equal("visible", ok.GetProperty("condition").GetString());
        Assert.True(ok.GetProperty("waitedMs").GetInt64() >= 400, "two 250 ms pauses lie before the third poll");
        Assert.Equal(3, polls);
    }

    [Fact]
    public void WaitVisible_ForAnElementThatIsNotInTheTreeYet_KeepsPolling_AndTimesOutWithDetails()
    {
        var server = Server("WinAppDriver", "<Window />"); // a collapsed control is absent from the UI tree: not found, never an error

        var run = Run("desktop", "wait-visible", "--session", "d1", "--locator", ByLater, "--timeout-ms", "600");

        AssertError(run, "wait_timeout", "Timed out after 600 ms waiting for the element to be visible");
        var details = JsonDocument.Parse(run.Output).RootElement.GetProperty("error").GetProperty("details");
        Assert.Equal("visible", details.GetProperty("condition").GetString());
        Assert.Equal(600, details.GetProperty("timeoutMs").GetInt32());
        Assert.True(Wire(server).Count(r => r.Path.EndsWith("/elements")) >= 2, "it polled more than once");
    }

    [Fact]
    public void WaitEnabled_WaitsForEnabled_AndTimesOutWhenItNeverIs()
    {
        var server = Server("WinAppDriver", WaitPage);
        server.EnabledAnswer = false;
        var polls = 0;
        server.OnRequest = (method, path) => { if (method == "POST" && path.EndsWith("/elements") && ++polls == 2) server.EnabledAnswer = true; };
        AssertOk(Run("desktop", "wait-enabled", "--session", "d1", "--locator", ByLater, "--timeout-ms", "10000"));

        server.EnabledAnswer = false;
        server.OnRequest = null;
        var timedOut = Run("desktop", "wait-enabled", "--session", "d1", "--locator", ByLater, "--timeout-ms", "500");

        AssertError(timedOut, "wait_timeout", "to be enabled");
        Assert.Equal("enabled", JsonDocument.Parse(timedOut.Output).RootElement.GetProperty("error").GetProperty("details").GetProperty("condition").GetString());
    }

    [Fact]
    public void WaitGone_ReturnsWhenTheElementDisappearsFromTheTree_AndWhenItIsNoLongerDisplayed()
    {
        var server = Server("WinAppDriver", WaitPage);
        var polls = 0;
        server.OnRequest = (method, path) => { if (method == "POST" && path.EndsWith("/elements") && ++polls == 2) server.PageSource = "<Window />"; };
        Assert.Equal("gone", AssertOk(Run("desktop", "wait-gone", "--session", "d1", "--locator", ByLater, "--timeout-ms", "10000")).GetProperty("condition").GetString());

        server.PageSource = WaitPage;
        server.DisplayedAnswer = false; // present but hidden counts as gone
        server.OnRequest = null;
        AssertOk(Run("desktop", "wait-gone", "--session", "d1", "--locator", ByLater, "--timeout-ms", "10000"));
    }

    [Fact]
    public void WaitGone_ForAnElementThatStaysVisible_TimesOut()
    {
        Server("WinAppDriver", WaitPage);

        var run = Run("desktop", "wait-gone", "--session", "d1", "--locator", ByLater, "--timeout-ms", "500");

        AssertError(run, "wait_timeout", "to be gone");
    }

    [Theory]
    [InlineData("wait-visible")]
    [InlineData("wait-enabled")]
    [InlineData("wait-gone")]
    public void AWaitVerb_WithAMalformedXPath_IsInvalidSelector_NotATimeout(string verb)
    {
        Server("WinAppDriver", WaitPage);

        var run = Run("desktop", verb, "--session", "d1", "--locator", "//[", "--timeout-ms", "5000");

        AssertError(run, "invalid_selector", "bad xpath");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("soon")]
    public void AWaitVerb_WithABadTimeout_IsBadRequest(string timeout)
    {
        Server("WinAppDriver", WaitPage);

        var run = Run("desktop", "wait-visible", "--session", "d1", "--locator", ByLater, "--timeout-ms", timeout);

        Assert.Equal(1, run.Exit);
        Assert.NotEqual("wait_timeout", JsonDocument.Parse(run.Output).RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    // ----- element screenshot -----

    [Fact]
    public void TakeScreenshot_WithALocator_AsksTheDriverForTheElementsScreenshot()
    {
        var server = Server("WinAppDriver", WaitPage);

        var run = Run("desktop", "take-screenshot", "--session", "d1", "--locator", ByLater, "--inline", "--allow-large");

        Assert.False(string.IsNullOrEmpty(JsonDocument.Parse(run.Output).RootElement.GetProperty("screenshot").GetString()), run.Output);
        Assert.Contains(Wire(server), r => r.Method == "GET" && r.Path == $"{Session}/element/e0/screenshot");
        Assert.DoesNotContain(Wire(server), r => r.Method == "GET" && r.Path == $"{Session}/screenshot");
    }

    [Fact]
    public void TakeScreenshot_WithoutALocator_StillCapturesTheWindow()
    {
        var server = Server("WinAppDriver", WaitPage);

        var run = Run("desktop", "take-screenshot", "--session", "d1", "--inline", "--allow-large");

        Assert.False(string.IsNullOrEmpty(JsonDocument.Parse(run.Output).RootElement.GetProperty("screenshot").GetString()), run.Output);
        Assert.Contains(Wire(server), r => r.Method == "GET" && r.Path == $"{Session}/screenshot");
        Assert.DoesNotContain(Wire(server), r => r.Path.Contains("/element/"));
    }

    [Fact]
    public void TakeScreenshot_OfAnElementThatIsNotThere_IsElementNotFound()
    {
        Server("WinAppDriver", "<Window />");

        var run = Run("desktop", "take-screenshot", "--session", "d1", "--locator", ByLater, "--inline", "--allow-large");

        AssertError(run, "element_not_found", ByLater);
    }

    // ----- helpers -----

    private FakeAppiumServer Server(string driverType, string pageSource = "<Window Name=\"W\"><CheckBox AutomationId=\"Agree\" /></Window>")
    {
        var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = pageSource, LegacyElementKey = driverType == "WinAppDriver" };
        _servers.Add(server);
        new SessionStore(Path.Combine(_repo.Root, ".bellatrix", "sessions.db"), "desktop").Upsert(new SessionRecord
        {
            LogicalName = "d1",
            SessionId = "existing-session-id",
            DriverType = driverType,
            ServerUrl = server.BaseUrl,
            LastActivityUtc = DateTime.UtcNow,
        });
        return server;
    }

    private static List<RecordedRequest> Wire(FakeAppiumServer server) => server.Requests.ToList();

    // The first script the driver was asked to run (a verb may run several, e.g. read a state before and after a click).
    private static JsonElement Script(FakeAppiumServer server)
        => JsonDocument.Parse(Wire(server).First(r => r.Method == "POST" && r.Path == $"{Session}/execute/sync").Body).RootElement;

    private static JsonElement AssertOk((int Exit, string Output) run)
    {
        Assert.True(run.Exit == 0, run.Output);
        var root = JsonDocument.Parse(run.Output).RootElement;
        Assert.True(root.GetProperty("success").GetBoolean(), run.Output);
        return root;
    }

    private static void AssertError((int Exit, string Output) run, string code, string messagePart)
    {
        Assert.Equal(1, run.Exit);
        var error = JsonDocument.Parse(run.Output).RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Contains(messagePart, error.GetProperty("message").GetString());
    }

    private (int Exit, string Output) Run(params string[] args)
    {
        var originalCwd = Directory.GetCurrentDirectory();
        var originalOut = Console.Out;
        var captured = new StringWriter();
        try
        {
            Directory.SetCurrentDirectory(_repo.Root);
            Console.SetOut(captured);
            var exit = CliRunner.Run(args);
            return (exit, captured.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Directory.SetCurrentDirectory(originalCwd);
        }
    }
}

using Bellatrix.Execution;
using Bellatrix.Execution.SessionMounting;
using Microsoft.Extensions.Logging.Abstractions;
using OpenQA.Selenium;
using OpenQA.Selenium.Remote;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// WinAppDriver 1.2 answers in JSON Wire style (<c>{"sessionId", "status": 0, "value": [{"ELEMENT": id}]}</c>). Selenium 4 reads only
/// the W3C element key, so without the executor's translation every element verb fails with "The specified dictionary does not
/// contain an element reference" (seen in the Desktop E2E job's first real session).
/// </summary>
public class WinAppDriverLegacyAnswersTests
{
    private const string Source = "<Window Name=\"W\" RuntimeId=\"42.1\"><Button Name=\"B\" RuntimeId=\"42.2\"/></Window>";

    [Fact]
    public void Elements_AnsweredWithTheLegacyKey_AreUsableByTheDriver()
    {
        using var server = new FakeAppiumServer
        {
            EvaluateXPath = true,
            LegacyElementKey = true,
            PageSource = Source,
            NewSessionResponse = "{\"sessionId\":\"SID\",\"status\":0,\"value\":{\"app\":\"x\"}}",
        };
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "x" }, "WinAppDriver", "s1", server.BaseUrl, settings);
        var driver = manager.GetDriver("s1");

        Assert.Single(driver.FindElements(By.XPath("//Button")));
        var button = driver.FindElement(By.XPath("//Button"));
        Assert.Equal("B", button.GetAttribute("Name"));
        button.Click();
        Assert.True(server.ClickReceived);
    }

    [Fact]
    public void WithW3CElementKeys_AddsTheW3CKeyNextToTheLegacyOne_AndLeavesW3CAnswersAlone()
    {
        const string w3c = "element-6066-11e4-a52e-4f735466cecf";
        var legacy = new Response("s", new object?[]
        {
            new Dictionary<string, object?> { ["ELEMENT"] = "42.1" },
            new Dictionary<string, object?> { ["ELEMENT"] = "42.2" },
        }, WebDriverResult.Success);
        var already = new Response("s", new Dictionary<string, object?> { [w3c] = "e1", ["ELEMENT"] = "other" }, WebDriverResult.Success);
        var text = new Response("s", "ELEMENT", WebDriverResult.Success);

        var items = (object?[])AttachExistingSessionExecutor.WithW3CElementKeys(legacy).Value!;

        Assert.Equal("42.1", ((Dictionary<string, object?>)items[0]!)[w3c]);
        Assert.Equal("42.2", ((Dictionary<string, object?>)items[1]!)[w3c]);
        Assert.Equal("e1", ((Dictionary<string, object?>)AttachExistingSessionExecutor.WithW3CElementKeys(already).Value!)[w3c]);
        Assert.Equal("ELEMENT", AttachExistingSessionExecutor.WithW3CElementKeys(text).Value);
    }
}

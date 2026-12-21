using System.Net.Http;
using System.Text.Json;
using Bellatrix.Execution.SessionMounting;
using OpenQA.Selenium;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// A failure the driver answered keeps its own error code in all three domains; only a failure to connect is
/// <c>driver_unreachable</c>. In process over real HTTP: the fake W3C servers answer one injected error, the session is started
/// (web) or seeded (desktop, mobile) as in a real run. The unit tests below it pin the classifier itself.
/// </summary>
public class DriverErrorMappingTests : IDisposable
{
    private const string DesktopLocator = "//*[@AutomationId='Here']";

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

    // What the driver answers (W3C error code, HTTP status) and the code the CLI reports for it.
    public static TheoryData<string, int, string> Answers => new()
    {
        { "element not interactable", 400, "element_not_interactable" },
        { "element click intercepted", 400, "element_not_interactable" },
        { "invalid element state", 400, "element_not_interactable" },
        { "stale element reference", 404, "stale_element" },
        { "no such window", 404, "no_such_window" },
        { "javascript error", 500, "javascript_error" },
        { "timeout", 408, "wait_timeout" },
        { "unknown error", 500, "driver_error" },
    };

    [Theory]
    [MemberData(nameof(Answers))]
    public void Web_AnAnsweredFailure_KeepsItsOwnCode(string w3cError, int httpStatus, string expectedCode)
    {
        var server = Track(new FakeSeleniumServer());
        Assert.Equal(0, Run("web", "start-session", "--browser", "chrome", "--remote-url", server.BaseUrl, "--session", "w1").Exit);
        server.Inject = InjectedAnswer.W3c("/click", httpStatus, w3cError, "the driver said: " + w3cError);

        var run = Run("web", "click", "--session", "w1", "--locator", "#x");

        AssertError(run, expectedCode, "the driver said: " + w3cError);
    }

    [Fact]
    public void Web_AnInvalidSelector_IsInvalidSelector_NotElementNotFound()
    {
        var server = Track(new FakeSeleniumServer());
        Assert.Equal(0, Run("web", "start-session", "--browser", "chrome", "--remote-url", server.BaseUrl, "--session", "w1").Exit);
        server.Inject = InjectedAnswer.W3c("/element", 400, "invalid selector", "invalid selector: not a valid selector", "POST");

        var run = Run("web", "click", "--session", "w1", "--locator", "#x");

        AssertError(run, "invalid_selector", "not a valid selector");
    }

    [Fact]
    public void Web_WhenNothingAnswers_IsDriverUnreachable()
    {
        var server = Track(new FakeSeleniumServer());
        Assert.Equal(0, Run("web", "start-session", "--browser", "chrome", "--remote-url", server.BaseUrl, "--session", "w1").Exit);
        server.Dispose();

        var run = Run("web", "click", "--session", "w1", "--locator", "#x");

        AssertError(run, "driver_unreachable", "Could not reach the session's Selenium server");
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public void Desktop_AnAnsweredFailure_KeepsItsOwnCode(string w3cError, int httpStatus, string expectedCode)
    {
        var server = DesktopServer();
        server.Inject = InjectedAnswer.W3c("/click", httpStatus, w3cError, "the driver said: " + w3cError);

        var run = Run("desktop", "click", "--session", "d1", "--locator", DesktopLocator);

        AssertError(run, expectedCode, "the driver said: " + w3cError);
    }

    [Fact]
    public void Desktop_AnInvalidXPath_IsInvalidSelector_NotElementNotFound()
    {
        var server = DesktopServer();
        server.Inject = InjectedAnswer.W3c("/element", 400, "invalid selector", "invalid selector: bad xpath", "POST");

        var run = Run("desktop", "click", "--session", "d1", "--locator", "//[");

        AssertError(run, "invalid_selector", "bad xpath");
    }

    [Theory]
    [InlineData(10, "stale element reference", "stale_element")]
    [InlineData(12, "invalid element state", "element_not_interactable")]
    [InlineData(17, "javascript error", "javascript_error")]
    [InlineData(23, "no such window", "no_such_window")]
    [InlineData(32, "invalid selector", "invalid_selector")]
    [InlineData(19, "XPath Lookup Error", "invalid_selector")] // what WinAppDriver 1.2 answers for a malformed XPath (seen in the Desktop E2E job)
    [InlineData(13, "unknown error", "driver_error")]
    public void Desktop_AWinAppDriverJsonWireAnswer_IsMappedToo(int wireStatus, string error, string expectedCode)
    {
        var server = DesktopServer();
        server.Inject = InjectedAnswer.JsonWire("/click", 500, wireStatus, error, "winappdriver said " + wireStatus);

        var run = Run("desktop", "click", "--session", "d1", "--locator", DesktopLocator);

        AssertError(run, expectedCode, "winappdriver said " + wireStatus);
    }

    [Fact]
    public void Desktop_AJsonWireAnswerWithoutAnErrorString_IsDriverError_WithTheDriversMessage()
    {
        var server = DesktopServer();
        server.Inject = InjectedAnswer.JsonWire("/click", 500, 10, null, "the element is gone");

        var run = Run("desktop", "click", "--session", "d1", "--locator", DesktopLocator);

        AssertError(run, "driver_error", "the element is gone");
    }

    [Fact]
    public void Desktop_WhenNothingAnswers_IsDriverUnreachable()
    {
        var server = DesktopServer();
        server.Dispose();

        var run = Run("desktop", "click", "--session", "d1", "--locator", DesktopLocator);

        AssertError(run, "driver_unreachable", "Could not reach the desktop driver");
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public void Mobile_AnAnsweredFailure_KeepsItsOwnCode(string w3cError, int httpStatus, string expectedCode)
    {
        var server = MobileServer();
        server.Inject = InjectedAnswer.W3c("/click", httpStatus, w3cError, "the driver said: " + w3cError);

        var run = Run("mobile", "click", "--session", "m1", "--locator", "Here");

        AssertError(run, expectedCode, "the driver said: " + w3cError);
    }

    [Theory]
    [InlineData("click")]
    [InlineData("get-text")]
    [InlineData("is-visible")]
    public void Mobile_AnInvalidLocator_IsInvalidSelector_NotLabelledElementNotFound(string verb)
    {
        var server = MobileServer();
        server.Inject = InjectedAnswer.W3c("/element", 400, "invalid selector", "invalid selector: the locator is malformed", "POST");

        var run = Run("mobile", verb, "--session", "m1", "--strategy", "xpath", "--locator", "//[");

        AssertError(run, "invalid_selector", "the locator is malformed");
        Assert.Contains("xpath: //[", Message(run)); // the locator is kept for context
        Assert.DoesNotContain("Element not found", Message(run));
    }

    [Fact]
    public void Mobile_AStaleElementOnLookup_IsStaleElement_NotLabelledElementNotFound()
    {
        var server = MobileServer();
        server.Inject = InjectedAnswer.W3c("/element", 404, "stale element reference", "stale element reference: element is not attached", "POST");

        var run = Run("mobile", "click", "--session", "m1", "--locator", "Here");

        AssertError(run, "stale_element", "element is not attached");
        Assert.DoesNotContain("Element not found", Message(run));
    }

    [Fact]
    public void Mobile_AMissingElement_IsStillElementNotFound()
    {
        var server = MobileServer();
        server.AlwaysFailFindElement = true;

        var run = Run("mobile", "click", "--session", "m1", "--locator", "Missing");

        AssertError(run, "element_not_found", "accessibilityid: Missing");
    }

    [Fact]
    public void Mobile_WhenNothingAnswers_IsDriverUnreachable()
    {
        var server = MobileServer();
        server.Dispose();

        var run = Run("mobile", "click", "--session", "m1", "--locator", "Here");

        AssertError(run, "driver_unreachable", "Could not reach the Appium server");
    }

    // ----- the classifier -----

    [Fact]
    public void Classify_AnExceptionWithoutADriverFailure_IsNotClassified()
    {
        Assert.Null(DriverErrors.Classify(new InvalidOperationException("no session")));
        Assert.Null(DriverErrors.Classify(new InvalidOperationException("outer", new ArgumentException("inner"))));
    }

    [Fact]
    public void Classify_WalksTheChain_SoAServiceWrapperDoesNotHideTheDriversAnswer()
    {
        var wrapped = new InvalidOperationException("Failed to click element: x", new StaleElementReferenceException("gone"));

        Assert.Equal("stale_element", DriverErrors.Classify(wrapped));
        Assert.Equal("stale_element", DriverErrors.Classify(new AggregateException(wrapped)));
    }

    [Fact]
    public void Classify_InvalidSelector_IsNotElementNotFound()
    {
        Assert.Equal("invalid_selector", DriverErrors.Classify(new InvalidSelectorException("bad")));
        Assert.Equal("element_not_found", DriverErrors.Classify(new NoSuchElementException("none")));
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(System.Net.Sockets.SocketException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(TimeoutException))]
    public void Classify_AWebDriverFailureCausedByTheConnection_IsDriverUnreachable(Type cause)
    {
        var inner = (Exception)Activator.CreateInstance(cause)!;

        Assert.Equal("driver_unreachable", DriverErrors.Classify(new WebDriverException("request failed", inner)));
        Assert.Equal("driver_unreachable", DriverErrors.Classify(new InvalidOperationException("Failed to click", new WebDriverException("request failed", inner))));
    }

    [Theory]
    [InlineData("The HTTP request to the remote WebDriver server for URL http://localhost:4723/session/x/click timed out after 60 seconds.")]
    [InlineData("Cannot start the driver service on http://localhost:51234/")]
    public void Classify_TheSeleniumConnectionMessages_AreDriverUnreachable(string message)
        => Assert.Equal("driver_unreachable", DriverErrors.Classify(new WebDriverException(message)));

    [Fact]
    public void Classify_ADriverAnswerNothingElseCovers_IsDriverError()
        => Assert.Equal("driver_error", DriverErrors.Classify(new WebDriverException("unknown error: boom")));

    // ----- helpers -----

    private T Track<T>(T server) where T : IDisposable
    {
        _servers.Add(server);
        return server;
    }

    private FakeAppiumServer DesktopServer()
    {
        var server = Track(new FakeAppiumServer { EvaluateXPath = true, PageSource = "<Window Name=\"W\"><Button AutomationId=\"Here\" /></Window>" });
        new SessionStore(Path.Combine(_repo.Root, ".bellatrix", "sessions.db"), "desktop").Upsert(new SessionRecord
        {
            LogicalName = "d1",
            SessionId = "existing-session-id",
            DriverType = "WinAppDriver",
            ServerUrl = server.BaseUrl,
            LastActivityUtc = DateTime.UtcNow,
        });
        return server;
    }

    private FakeAppiumServer MobileServer()
    {
        var server = Track(new FakeAppiumServer());
        new SessionStore(Path.Combine(_repo.Root, ".bellatrix", "sessions.db"), "mobile").Upsert(new SessionRecord
        {
            LogicalName = "m1",
            SessionId = "existing-session-id",
            DriverType = "android",
            ServerUrl = server.BaseUrl,
            LastActivityUtc = DateTime.UtcNow,
        });
        return server;
    }

    private static void AssertError((int Exit, string Output) run, string code, string messagePart)
    {
        Assert.Equal(1, run.Exit);
        var error = JsonDocument.Parse(run.Output).RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Contains(messagePart, error.GetProperty("message").GetString());
    }

    private static string Message((int Exit, string Output) run)
        => JsonDocument.Parse(run.Output).RootElement.GetProperty("error").GetProperty("message").GetString()!;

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

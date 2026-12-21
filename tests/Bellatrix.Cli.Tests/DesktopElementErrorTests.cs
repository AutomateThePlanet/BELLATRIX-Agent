using System.Text.Json;
using Bellatrix.Execution;
using Bellatrix.Execution.SessionMounting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// A missing element is its own error (<c>element_not_found</c>) in every desktop element verb, and is-visible / is-enabled answer
/// false only for an element that exists and is hidden / disabled; a missing element or a protocol failure is an error, never false.
/// Run in process over real HTTP against the fake server (it evaluates the XPath on the page source), the session seeded in the
/// registry as after start-session.
/// </summary>
public class DesktopElementErrorTests : IDisposable
{
    private const string Present = "//*[@AutomationId='Here']";
    private const string Missing = "//*[@AutomationId='NoSuchControl']";

    private readonly FakeAppiumServer _server = new() { EvaluateXPath = true, PageSource = "<Window Name=\"W\"><Button AutomationId=\"Here\" /></Window>" };
    private readonly TempRepo _repo = new();

    public DesktopElementErrorTests()
    {
        new SessionStore(Path.Combine(_repo.Root, ".bellatrix", "sessions.db"), "desktop").Upsert(new SessionRecord
        {
            LogicalName = "d1",
            SessionId = "existing-session-id",
            DriverType = "WinAppDriver",
            ServerUrl = _server.BaseUrl,
            LastActivityUtc = DateTime.UtcNow,
        });
    }

    public void Dispose()
    {
        _server.Dispose();
        _repo.Dispose();
    }

    private DesktopService Service(out string sessionId)
    {
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, new DesktopMcpSettings { SessionTimeoutMinutes = 0 });
        manager.MountExisting("existing-session-id", _server.BaseUrl, "WinAppDriver");
        sessionId = "existing-session-id";
        return new DesktopService(manager, NullLogger<DesktopService>.Instance);
    }

    // ----- service level -----

    [Fact]
    public async Task IsVisible_OfAnElementThatExistsAndIsHidden_IsFalse()
    {
        _server.DisplayedAnswer = false;
        var service = Service(out var id);

        Assert.False(await service.IsElementVisibleAsync(id, Present));
    }

    [Fact]
    public async Task IsVisible_OfAVisibleElement_IsTrue()
        => Assert.True(await Service(out var id).IsElementVisibleAsync(id, Present));

    [Fact]
    public async Task IsEnabled_OfAnElementThatExistsAndIsDisabled_IsFalse()
    {
        _server.EnabledAnswer = false;
        var service = Service(out var id);

        Assert.False(await service.IsElementEnabledAsync(id, Present));
    }

    [Fact]
    public async Task IsEnabled_OfAnEnabledElement_IsTrue()
        => Assert.True(await Service(out var id).IsElementEnabledAsync(id, Present));

    [Fact]
    public async Task IsVisible_OfAMissingElement_ThrowsElementNotFound_NotFalse()
    {
        var service = Service(out var id);

        var ex = await Assert.ThrowsAsync<ElementNotFoundException>(() => service.IsElementVisibleAsync(id, Missing));

        Assert.Contains(Missing, ex.Message);
    }

    [Fact]
    public async Task IsEnabled_OfAMissingElement_ThrowsElementNotFound_NotFalse()
    {
        var service = Service(out var id);

        await Assert.ThrowsAsync<ElementNotFoundException>(() => service.IsElementEnabledAsync(id, Missing));
    }

    [Fact]
    public async Task IsVisible_AndIsEnabled_OnAProtocolError_Throw_TheyDoNotAnswerFalse()
    {
        _server.FailElementState = true;
        var service = Service(out var id);

        var visible = await Assert.ThrowsAsync<InvalidOperationException>(() => service.IsElementVisibleAsync(id, Present));
        var enabled = await Assert.ThrowsAsync<InvalidOperationException>(() => service.IsElementEnabledAsync(id, Present));

        Assert.IsNotType<ElementNotFoundException>(visible);
        Assert.IsNotType<ElementNotFoundException>(enabled);
        Assert.Contains("UI Automation call failed", visible.Message);
    }

    [Fact]
    public async Task EveryElementVerb_OnAMissingElement_ThrowsElementNotFound()
    {
        var service = Service(out var id);

        await Assert.ThrowsAsync<ElementNotFoundException>(() => service.ClickElementAsync(id, Missing));
        await Assert.ThrowsAsync<ElementNotFoundException>(() => service.TypeTextAsync(id, Missing, "x"));
        await Assert.ThrowsAsync<ElementNotFoundException>(() => service.ClearElementAsync(id, Missing));
        await Assert.ThrowsAsync<ElementNotFoundException>(() => service.GetElementTextAsync(id, Missing));
        await Assert.ThrowsAsync<ElementNotFoundException>(() => service.GetElementAttributeAsync(id, Missing, "Name"));
    }

    // ----- through the CLI: the error code -----

    [Theory]
    [InlineData("click")]
    [InlineData("type-text")]
    [InlineData("clear")]
    [InlineData("get-text")]
    [InlineData("get-attribute")]
    [InlineData("is-visible")]
    [InlineData("is-enabled")]
    public void Cli_EveryDesktopElementVerb_OnAMissingElement_ReportsElementNotFound(string verb)
    {
        var args = new List<string> { "desktop", verb, "--session", "d1", "--locator", Missing };
        if (verb == "type-text") { args.AddRange(new[] { "--text", "x" }); }
        if (verb == "get-attribute") { args.AddRange(new[] { "--attribute", "Name" }); }

        var run = Run(args.ToArray());

        Assert.Equal(1, run.Exit);
        var error = Json(run).GetProperty("error");
        Assert.Equal("element_not_found", error.GetProperty("code").GetString());
        Assert.Contains(Missing, error.GetProperty("message").GetString());
        Assert.False(Json(run).TryGetProperty("visible", out _) || Json(run).TryGetProperty("enabled", out _));
    }

    [Fact]
    public void Cli_IsVisibleAndIsEnabled_AnswerTheStateOfAnExistingElement()
    {
        _server.DisplayedAnswer = false;
        _server.EnabledAnswer = false;

        Assert.False(Json(Run("desktop", "is-visible", "--session", "d1", "--locator", Present)).GetProperty("visible").GetBoolean());
        Assert.False(Json(Run("desktop", "is-enabled", "--session", "d1", "--locator", Present)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public void Cli_IsVisible_OnAProtocolError_IsAnError_NotVisibleFalse()
    {
        _server.FailElementState = true;

        var run = Run("desktop", "is-visible", "--session", "d1", "--locator", Present);

        Assert.Equal(1, run.Exit);
        var error = Json(run).GetProperty("error");
        Assert.Equal("driver_error", error.GetProperty("code").GetString()); // the driver answered "unknown error"
        Assert.False(Json(run).TryGetProperty("visible", out _));
    }

    [Fact]
    public void Cli_AttachWindow_OnAnAmbiguousTitle_ReportsAmbiguousWindow_WithTheCandidates()
    {
        _server.PageSource = "<Root><Window Name=\"Foo One\" NativeWindowHandle=\"1\" /><Window Name=\"Foo Two\" NativeWindowHandle=\"2\" /></Root>";
        var previous = Environment.GetEnvironmentVariable("McpSettings__ServerUrl");
        Environment.SetEnvironmentVariable("McpSettings__ServerUrl", _server.BaseUrl);
        try
        {
            var run = Run("desktop", "attach-window", "--session", "d2", "--window-title", "Foo");

            Assert.Equal(1, run.Exit);
            var error = Json(run).GetProperty("error");
            Assert.Equal("ambiguous_window", error.GetProperty("code").GetString());
            Assert.Equal(new[] { "Foo One", "Foo Two" }, error.GetProperty("details").GetProperty("candidates").EnumerateArray().Select(c => c.GetString()));
        }
        finally
        {
            Environment.SetEnvironmentVariable("McpSettings__ServerUrl", previous);
        }
    }

    private static JsonElement Json((int Exit, string Output) run) => JsonDocument.Parse(run.Output).RootElement.Clone();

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

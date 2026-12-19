using System.Text.Json;
using Bellatrix.Execution.SessionMounting;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// Mobile element verbs: a missing element is <c>element_not_found</c> in every one of them (only the reply changed; locator logic is as
/// before), and is-visible / is-enabled answer false only for an element that exists and is hidden / disabled. No emulator, device or
/// Appium server: the fake server answers over real HTTP, the session is seeded in the mobile registry as after start-session.
/// </summary>
public class MobileElementErrorTests : IDisposable
{
    private readonly FakeAppiumServer _server = new();
    private readonly TempRepo _repo = new();

    public MobileElementErrorTests()
    {
        new SessionStore(Path.Combine(_repo.Root, ".bellatrix", "sessions.db"), "mobile").Upsert(new SessionRecord
        {
            LogicalName = "m1",
            SessionId = "existing-session-id",
            DriverType = "android",
            ServerUrl = _server.BaseUrl,
            LastActivityUtc = DateTime.UtcNow,
        });
    }

    public void Dispose()
    {
        _server.Dispose();
        _repo.Dispose();
    }

    [Theory]
    [InlineData("click")]
    [InlineData("type-text")]
    [InlineData("clear")]
    [InlineData("get-text")]
    [InlineData("get-attribute")]
    [InlineData("is-visible")]
    [InlineData("is-enabled")]
    [InlineData("scroll-to-element")]
    public void EveryMobileElementVerb_OnAMissingElement_ReportsElementNotFound(string verb)
    {
        _server.AlwaysFailFindElement = true;
        var args = new List<string> { "mobile", verb, "--session", "m1", "--locator", "Missing" };
        if (verb == "type-text") { args.AddRange(new[] { "--text", "x" }); }
        if (verb == "get-attribute") { args.AddRange(new[] { "--attribute", "text" }); }

        var run = Run(_repo.Root, args.ToArray());

        Assert.Equal(1, run.Exit);
        Assert.Equal("element_not_found", Code(run));
        Assert.Contains("accessibilityid: Missing", Json(run).GetProperty("error").GetProperty("message").GetString());
        Assert.False(Json(run).TryGetProperty("visible", out _) || Json(run).TryGetProperty("enabled", out _));
    }

    [Fact]
    public void IsVisibleAndIsEnabled_OfAnElementThatExists_AnswerItsState_FalseIncluded()
    {
        Assert.True(Json(Run(_repo.Root, "mobile", "is-visible", "--session", "m1", "--locator", "Here")).GetProperty("visible").GetBoolean());
        Assert.True(Json(Run(_repo.Root, "mobile", "is-enabled", "--session", "m1", "--locator", "Here")).GetProperty("enabled").GetBoolean());

        _server.DisplayedAnswer = false;
        _server.EnabledAnswer = false;

        Assert.False(Json(Run(_repo.Root, "mobile", "is-visible", "--session", "m1", "--locator", "Here")).GetProperty("visible").GetBoolean());
        Assert.False(Json(Run(_repo.Root, "mobile", "is-enabled", "--session", "m1", "--locator", "Here")).GetProperty("enabled").GetBoolean());
    }

    [Theory]
    [InlineData("is-visible", "visible")]
    [InlineData("is-enabled", "enabled")]
    public void IsVisibleAndIsEnabled_OnADriverFailure_AreAnError_NotFalse(string verb, string property)
    {
        _server.FailElementState = true;

        var run = Run(_repo.Root, "mobile", verb, "--session", "m1", "--locator", "Here");

        Assert.Equal(1, run.Exit);
        Assert.NotEqual("element_not_found", Code(run));
        Assert.False(Json(run).TryGetProperty(property, out _));
    }

    [Fact]
    public void AnUnsupportedLocatorType_IsStillNotReportedAsElementNotFound()
    {
        var run = Run(_repo.Root, "mobile", "click", "--session", "m1", "--strategy", "iospredicate", "--locator", "label == 'x'");

        Assert.Equal(1, run.Exit);
        Assert.NotEqual("element_not_found", Code(run));
    }

    private static JsonElement Json((int Exit, string Output) run) => JsonDocument.Parse(run.Output).RootElement.Clone();

    private static string Code((int Exit, string Output) run) => Json(run).GetProperty("error").GetProperty("code").GetString()!;

    private static (int Exit, string Output) Run(string cwd, params string[] args)
    {
        var originalCwd = Directory.GetCurrentDirectory();
        var originalOut = Console.Out;
        var captured = new StringWriter();
        try
        {
            Directory.SetCurrentDirectory(cwd);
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

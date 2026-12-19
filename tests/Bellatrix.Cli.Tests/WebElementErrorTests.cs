using System.Text.Json;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// Web element verbs: a missing element is <c>element_not_found</c> in every one of them, and is-visible / is-enabled answer false only for
/// an element that exists and is hidden / disabled; a missing element or a driver failure is an error, never false. In process over real
/// HTTP against the fake W3C server, the session started with --remote-url as in a real run.
/// </summary>
public class WebElementErrorTests : IDisposable
{
    private readonly FakeSeleniumServer _server = new();
    private readonly TempRepo _repo = new();

    public WebElementErrorTests()
    {
        Assert.Equal(0, Run(_repo.Root, "web", "start-session", "--browser", "chrome", "--remote-url", _server.BaseUrl, "--session", "w1").Exit);
    }

    public void Dispose()
    {
        _server.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public void IsVisibleAndIsEnabled_OfAnElementThatExists_AnswerItsState_FalseIncluded()
    {
        _server.DisplayedAnswer = false;
        _server.EnabledAnswer = false;

        Assert.False(Json(Run(_repo.Root, "web", "is-visible", "--session", "w1", "--locator", "#x")).GetProperty("visible").GetBoolean());
        Assert.False(Json(Run(_repo.Root, "web", "is-enabled", "--session", "w1", "--locator", "#x")).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public void IsVisibleAndIsEnabled_OfAVisibleEnabledElement_AreTrue()
    {
        Assert.True(Json(Run(_repo.Root, "web", "is-visible", "--session", "w1", "--locator", "#x")).GetProperty("visible").GetBoolean());
        Assert.True(Json(Run(_repo.Root, "web", "is-enabled", "--session", "w1", "--locator", "#x")).GetProperty("enabled").GetBoolean());
    }

    [Theory]
    [InlineData("click")]
    [InlineData("type-text")]
    [InlineData("clear")]
    [InlineData("select")]
    [InlineData("get-text")]
    [InlineData("get-attribute")]
    [InlineData("is-visible")]
    [InlineData("is-enabled")]
    public void EveryWebElementVerb_OnAMissingElement_ReportsElementNotFound(string verb)
    {
        _server.ElementMissing = true;
        var args = new List<string> { "web", verb, "--session", "w1", "--locator", "#missing" };
        if (verb == "type-text") { args.AddRange(new[] { "--text", "x" }); }
        if (verb == "select") { args.AddRange(new[] { "--value", "x" }); }
        if (verb == "get-attribute") { args.AddRange(new[] { "--attribute", "value" }); }

        var run = Run(_repo.Root, args.ToArray());

        Assert.Equal(1, run.Exit);
        Assert.Equal("element_not_found", Code(run));
        Assert.Contains("#missing", Json(run).GetProperty("error").GetProperty("message").GetString());
        Assert.False(Json(run).TryGetProperty("visible", out _) || Json(run).TryGetProperty("enabled", out _));
    }

    [Theory]
    [InlineData("is-visible", "visible")]
    [InlineData("is-enabled", "enabled")]
    public void IsVisibleAndIsEnabled_OnADriverFailure_AreAnError_NotFalse(string verb, string property)
    {
        _server.FailElementState = true;

        var run = Run(_repo.Root, "web", verb, "--session", "w1", "--locator", "#x");

        Assert.Equal(1, run.Exit);
        var error = Json(run).GetProperty("error");
        Assert.NotEqual("element_not_found", error.GetProperty("code").GetString());
        Assert.Contains("the page call failed", error.GetProperty("message").GetString());
        Assert.False(Json(run).TryGetProperty(property, out _));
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

using System.Text.Json;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The context guard: verbs that can return a whole page/tree/image fail with <c>context_guard</c> unless
/// <c>--allow-large</c> is passed. A blocked call never reaches the driver, so those cases need no session at all.
/// </summary>
public class ContextGuardTests : IDisposable
{
    private readonly FakeSeleniumServer _server = new();
    private readonly TempRepo _repo = new();

    public void Dispose()
    {
        _server.Dispose();
        _repo.Dispose();
    }

    public static IEnumerable<object[]> Guarded() => new[]
    {
        new object[] { "web", "snapshot", "--inline" },
        new object[] { "web", "get-page-source", "" },
        new object[] { "web", "take-screenshot", "--inline" },
        new object[] { "desktop", "snapshot", "--inline" },
        new object[] { "desktop", "get-page-source", "" },
        new object[] { "desktop", "take-screenshot", "--inline" },
        new object[] { "mobile", "snapshot", "--inline" },
        new object[] { "mobile", "get-page-source", "" },
        new object[] { "mobile", "take-screenshot", "--inline" },
    };

    [Theory]
    [MemberData(nameof(Guarded))]
    public void WithoutAllowLarge_TheCallIsBlocked_BeforeTheDriverIsTouched(string domain, string verb, string flag)
    {
        var args = new List<string> { domain, verb, "--session", "nope" };
        if (flag.Length > 0)
        {
            args.Add(flag);
        }

        var run = Run(args.ToArray());

        Assert.Equal(1, run.Exit);
        var error = JsonDocument.Parse(run.Output).RootElement.GetProperty("error");
        Assert.Equal("context_guard", error.GetProperty("code").GetString()); // not session_not_found: the guard comes first
        Assert.Contains("--allow-large", error.GetProperty("message").GetString());
    }

    [Theory]
    [MemberData(nameof(Guarded))]
    public void WithAllowLarge_TheGuardStepsAside(string domain, string verb, string flag)
    {
        var args = new List<string> { domain, verb, "--session", "nope", "--allow-large" };
        if (flag.Length > 0)
        {
            args.Add(flag);
        }

        var run = Run(args.ToArray());

        // no such session: the call proceeds past the guard and fails the way it always did
        Assert.NotEqual("context_guard", JsonDocument.Parse(run.Output).RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public void Web_WithAllowLarge_ReturnsThePayload()
    {
        StartWeb();

        var source = Json(Run("web", "get-page-source", "--session", "w1", "--allow-large"));
        var shot = Json(Run("web", "take-screenshot", "--session", "w1", "--inline", "--allow-large"));

        Assert.Contains("<body>", source.GetProperty("pageSource").GetString());
        Assert.False(string.IsNullOrEmpty(shot.GetProperty("screenshot").GetString()));
    }

    [Fact]
    public void Web_PlainSnapshotAndFileScreenshot_AreNotGuarded()
    {
        StartWeb();
        _server.ExecuteResult = File.ReadAllText(Path.Combine(WebSnapshotStoreTests.Dir(), "react-hashed.records.json"));

        Assert.Equal(0, Run("web", "snapshot", "--session", "w1").Exit);
        Assert.Equal(0, Run("web", "take-screenshot", "--session", "w1").Exit);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(999, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void ExecuteJs_LongResultsAreWithheld_ShortOnesPass(int? length, bool passes)
    {
        StartWeb();
        if (length is null)
        {
            _server.ExecuteRawJson = "null";
        }
        else
        {
            _server.ExecuteResult = new string('x', length.Value);
        }

        var run = Run("web", "execute-js", "--session", "w1", "--script", "return 1;");

        if (passes)
        {
            Assert.Equal(0, run.Exit);
            var result = Json(run).GetProperty("result");
            if (length is null)
            {
                Assert.Equal(JsonValueKind.Null, result.ValueKind);
            }
            else
            {
                Assert.Equal(length.Value, result.GetString()!.Length);
            }
        }
        else
        {
            Assert.Equal(1, run.Exit);
            var error = Json(run).GetProperty("error");
            Assert.Equal("context_guard", error.GetProperty("code").GetString());
            Assert.StartsWith("script ran; result withheld (1001 chars). Do not re-run it for its side effects;", error.GetProperty("message").GetString());
            Assert.DoesNotContain("xxxx", run.Output);
        }
    }

    [Fact]
    public void ExecuteJs_AllowLarge_ReturnsTheLongResult()
    {
        StartWeb();
        _server.ExecuteResult = new string('x', 1001);

        var run = Run("web", "execute-js", "--session", "w1", "--script", "return 1;", "--allow-large");

        Assert.Equal(0, run.Exit);
        Assert.Equal(1001, Json(run).GetProperty("result").GetString()!.Length);
    }

    [Fact]
    public void ResultLength_CountsAStringsCharacters_AndOtherValuesAsJson()
    {
        Assert.Equal(4, Commands.ContextGuard.ResultLength(null));
        Assert.Equal(3, Commands.ContextGuard.ResultLength("abc"));
        Assert.Equal(2, Commands.ContextGuard.ResultLength(42L));
        Assert.Equal(7, Commands.ContextGuard.ResultLength(new long[] { 1, 2, 3 }));
    }

    private void StartWeb()
        => Assert.Equal(0, Run("web", "start-session", "--browser", "chrome", "--remote-url", _server.BaseUrl, "--session", "w1").Exit);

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

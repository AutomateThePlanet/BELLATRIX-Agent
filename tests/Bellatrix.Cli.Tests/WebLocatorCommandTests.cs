using System.Text.Json;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>bellatrix web locator</c> and <c>--shadow-path</c> in process, against a fake W3C server: usage and state errors,
/// the stale check, and the verb's plumbing (candidates are verified by the same probe the element verbs resolve through).
/// The checks themselves are unit-tested in <see cref="LocatorResolverTests"/>; real pages are covered by the browser tests.
/// </summary>
public class WebLocatorCommandTests : IDisposable
{
    private readonly FakeSeleniumServer _server = new();
    private readonly TempRepo _repo = new();
    private readonly string _records = File.ReadAllText(Path.Combine(WebSnapshotStoreTests.Dir(), "react-hashed.records.json"));

    public WebLocatorCommandTests()
    {
        _server.ExecuteResult = _records;
        Assert.Equal(0, Run("web", "start-session", "--browser", "chrome", "--remote-url", _server.BaseUrl, "--session", "w1").Exit);
    }

    public void Dispose()
    {
        Run("web", "close-session", "--session", "w1");
        _server.Dispose();
        _repo.Dispose();
    }

    private string Snapshot() => Json(Run("web", "snapshot", "--session", "w1")).GetProperty("path").GetString()!;

    private static int RefOf(string snapshotPath, Func<RawElementRecord, bool> pick)
        => new WebSnapshotStore().LoadRecords(snapshotPath).Single(pick).Ref!.Value;

    [Fact]
    public void Locator_ReturnsVerifiedCandidates_InTheDocumentedShape()
    {
        var path = Snapshot();
        var n = RefOf(path, r => r.Attr("data-testid") == "login-submit");
        _server.ElementExecuteResult = JsonSerializer.Serialize(new { tag = "button", parent = -1, attrs = new Dictionary<string, string>
        {
            ["data-testid"] = "login-submit", ["type"] = "submit", ["class"] = "MuiButton-root css-1m3qz4e btn-primary",
        }, ownText = "Sign in", textContent = "Sign in", visible = true });

        var reply = Json(Run("web", "locator", "--session", "w1", "--ref", "n" + n));

        Assert.Equal(new[] { "ref", "domain", "candidates", "lacked", "rejected" }, reply.EnumerateObject().Select(p => p.Name)); // an empty note is omitted
        Assert.Equal("n" + n, reply.GetProperty("ref").GetString());
        Assert.Equal("web", reply.GetProperty("domain").GetString());
        Assert.False(reply.GetProperty("lacked").GetBoolean());
        var candidates = reply.GetProperty("candidates");
        Assert.InRange(candidates.GetArrayLength(), 1, 3);
        var first = candidates[0];
        Assert.Equal(new[] { "kind", "value", "stability", "signal", "checks" }, first.EnumerateObject().Select(p => p.Name)); // no shadowPath outside shadow DOM
        Assert.Equal("[data-testid='login-submit']", first.GetProperty("value").GetString());
        Assert.Equal("css", first.GetProperty("kind").GetString());
        Assert.Equal("stable", first.GetProperty("stability").GetString());
        Assert.Equal("data-testid", first.GetProperty("signal").GetString());
        var checks = first.GetProperty("checks");
        Assert.Equal(new[] { "unique", "matches", "onTarget", "nonVolatile", "nonPositional", "noState" }, checks.EnumerateObject().Select(p => p.Name));
        Assert.Equal(1, checks.GetProperty("matches").GetInt32());
        Assert.False(reply.TryGetProperty("note", out _)); // nothing to say: no key
    }

    [Fact]
    public void Locator_WhenTheMatchIsAnotherElement_IsLacked_NeverAGuess()
    {
        var path = Snapshot();
        var n = RefOf(path, r => r.Attr("data-testid") == "login-submit");
        _server.ElementExecuteResult = JsonSerializer.Serialize(new { tag = "button", parent = -1, ownText = "Something else", textContent = "Something else", visible = true });

        var reply = Json(Run("web", "locator", "--session", "w1", "--ref", "n" + n));

        Assert.True(reply.GetProperty("lacked").GetBoolean());
        Assert.Equal(0, reply.GetProperty("candidates").GetArrayLength());
        Assert.True(reply.GetProperty("rejected").GetInt32() > 0);
        var note = reply.GetProperty("note").GetString()!;
        Assert.InRange(note.Length, 1, 160);
    }

    [Fact]
    public void Locator_UsesTheNewestSnapshotOfTheSession_UnlessSnapshotIsGiven()
    {
        var older = Snapshot();
        var newer = Snapshot();
        _server.ElementExecuteResult = "{\"tag\":\"button\",\"parent\":-1,\"visible\":true}";
        var n = RefOf(newer, r => r.Attr("data-testid") == "login-submit");

        Assert.Equal(0, Run("web", "locator", "--session", "w1", "--ref", "n" + n).Exit);
        Assert.Equal(0, Run("web", "locator", "--session", "w1", "--ref", "n" + n, "--snapshot", older).Exit);
        Assert.Equal(0, Run("web", "locator", "--session", "w1", "--ref", "n" + n, "--snapshot", WebSnapshotStore.RecordsPathOf(older)).Exit);
    }

    [Theory]
    [InlineData("17")]
    [InlineData("nx")]
    [InlineData("n")]
    [InlineData("")]
    public void Locator_ABadRef_IsAUsageError(string bad)
        => Assert.Equal("usage", ErrorCode(Run("web", "locator", "--session", "w1", "--ref", bad)));

    [Fact]
    public void Locator_WithoutARef_IsAUsageError()
        => Assert.Equal("usage", ErrorCode(Run("web", "locator", "--session", "w1")));

    [Fact]
    public void Locator_WithoutAnySnapshot_IsSnapshotNotFound()
        => Assert.Equal("snapshot_not_found", ErrorCode(Run("web", "locator", "--session", "w1", "--ref", "n1")));

    [Fact]
    public void Locator_WithAMissingSnapshotFile_IsSnapshotNotFound()
        => Assert.Equal("snapshot_not_found", ErrorCode(Run("web", "locator", "--session", "w1", "--ref", "n1", "--snapshot", Path.Combine(_repo.Root, "nope.lines.txt"))));

    [Fact]
    public void Locator_ARefTheSnapshotDoesNotHave_IsRefNotFound()
    {
        Snapshot();

        Assert.Equal("ref_not_found", ErrorCode(Run("web", "locator", "--session", "w1", "--ref", "n999")));
    }

    [Fact]
    public void Locator_WhenThePageMovedOn_IsSnapshotStale_AndAFragmentAloneIsNot()
    {
        Snapshot(); // taken at https://example.test/
        _server.Url = "https://example.test/other";

        var stale = Run("web", "locator", "--session", "w1", "--ref", "n1");

        Assert.Equal("snapshot_stale", ErrorCode(stale));
        Assert.Contains("https://example.test/other", stale.Output);

        _server.Url = "https://example.test/#section";
        Assert.NotEqual("snapshot_stale", ErrorCode(Run("web", "locator", "--session", "w1", "--ref", "n1")));
    }

    [Fact]
    public void Locator_ASnapshotWithoutAStoredUrl_SkipsTheStaleCheck()
    {
        var path = new WebSnapshotStore(Path.Combine(_repo.Root, ".bellatrix", "snapshots"))
            .Save("legacy", WebSnapshotStoreTests.Records("react-hashed")).Reference.Path; // saved without a url, as an older pair would be
        _server.Url = "https://elsewhere.test/";

        Assert.NotEqual("snapshot_stale", ErrorCode(Run("web", "locator", "--session", "w1", "--ref", "n1", "--snapshot", path)));
    }

    [Fact]
    public void Locator_UnknownSession_IsSessionNotFound()
        => Assert.Equal("session_not_found", ErrorCode(Run("web", "locator", "--session", "nope", "--ref", "n1")));

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("[\"\"]")]
    [InlineData("[\"a\",\"b\",\"c\",\"d\",\"e\",\"f\",\"g\",\"h\",\"i\"]")]
    public void ShadowPath_MustBeANonEmptyJsonArrayOfSelectors(string bad)
        => Assert.Equal("usage", ErrorCode(Run("web", "click", "--session", "w1", "--locator", "button", "--shadow-path", bad)));

    [Fact]
    public void ShadowPath_NeedsACssLocator()
    {
        Assert.Equal("usage", ErrorCode(Run("web", "click", "--session", "w1", "--locator", "//button", "--shadow-path", "[\"#host\"]")));
        Assert.Equal("usage", ErrorCode(Run("web", "click", "--session", "w1", "--locator", "button", "--strategy", "xpath", "--shadow-path", "[\"#host\"]")));
    }

    [Fact]
    public void ShadowPath_IsParsedAsAnOrderedArray()
        => Assert.Equal(new[] { "#host", "inner-card" }, WebCommandContext.ParseShadowPath("[\"#host\",\"inner-card\"]"));

    [Fact]
    public void ElementVerbs_WithoutAShadowPath_StillGoThroughThePlainLookup()
    {
        Assert.Equal(0, Run("web", "click", "--session", "w1", "--locator", "button").Exit);
        Assert.Contains(_server.Requests, r => r.StartsWith("POST") && r.Contains("/element ") && !r.Contains("/shadow"));
    }

    private static string? ErrorCode((int Exit, string Output) run)
        => JsonDocument.Parse(run.Output).RootElement.TryGetProperty("error", out var e) ? e.GetProperty("code").GetString() : null;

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

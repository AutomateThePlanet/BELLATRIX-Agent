using System.Text.Json;
using Bellatrix.Execution.SessionMounting;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>bellatrix desktop locator --ref</c> end to end in process, over real HTTP: the fake W3C server evaluates the candidate
/// XPath against the recorded Calculator page source and answers attribute reads from it, so the live checks (unique, on target)
/// run for real. The session is seeded in the registry, exactly as after <c>start-session</c>.
/// </summary>
public class DesktopLocatorCommandTests : IDisposable
{
    private readonly FakeAppiumServer _server = new() { EvaluateXPath = true };
    private readonly TempRepo _repo = new();

    public DesktopLocatorCommandTests()
    {
        _server.PageSource = File.ReadAllText(Path.Combine(FixtureDir(), "desktop-calculator.page-source.xml"));
        _server.Title = "Calculator";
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

    private string TakeSnapshot() => Json(Run("desktop", "snapshot", "--session", "d1")).GetProperty("path").GetString()!;

    private static string RefOf(string snapshotLines, string needle)
        => snapshotLines.Split('\n').Single(l => l.Contains(needle))[..snapshotLines.Split('\n').Single(l => l.Contains(needle)).IndexOf(' ')];

    [Fact]
    public void Locator_ReturnsVerifiedXPathCandidates_InTheSharedShape()
    {
        var path = TakeSnapshot();
        var seven = RefOf(File.ReadAllText(path), "num7Button");

        var reply = Json(Run("desktop", "locator", "--session", "d1", "--ref", seven));

        Assert.Equal(new[] { "ref", "domain", "candidates", "lacked", "rejected", "note" }.Take(5), reply.EnumerateObject().Select(p => p.Name).Take(5));
        Assert.Equal("desktop", reply.GetProperty("domain").GetString());
        Assert.False(reply.GetProperty("lacked").GetBoolean());
        var candidates = reply.GetProperty("candidates").EnumerateArray().ToList();
        Assert.Equal(3, candidates.Count);
        Assert.Equal(new[] { "//*[@AutomationId='num7Button']", "//Button[@Name='Seven']", "//Group[@AutomationId='NumberPad']//Button[@Name='Seven']" },
            candidates.Select(c => c.GetProperty("value").GetString()));
        Assert.Equal(new[] { "automation-id", "name", "name" }, candidates.Select(c => c.GetProperty("signal").GetString()));
        Assert.All(candidates, c =>
        {
            Assert.Equal("xpath", c.GetProperty("kind").GetString());
            Assert.Equal("stable", c.GetProperty("stability").GetString());
            Assert.False(c.TryGetProperty("shadowPath", out _));
            var checks = c.GetProperty("checks");
            Assert.Equal(new[] { "unique", "matches", "onTarget", "nonVolatile", "nonPositional", "noState" }, checks.EnumerateObject().Select(p => p.Name));
            Assert.True(checks.GetProperty("unique").GetBoolean() && checks.GetProperty("onTarget").GetBoolean());
            Assert.Equal(1, checks.GetProperty("matches").GetInt32());
        });
    }

    [Fact]
    public void Locator_ForTheDynamicDisplay_ChoosesTheAutomationIdRung_AndFlagsTheName()
    {
        var path = TakeSnapshot();
        var display = RefOf(File.ReadAllText(path), "CalculatorResults");

        var reply = Json(Run("desktop", "locator", "--session", "d1", "--ref", display, "--snapshot", path));

        var first = reply.GetProperty("candidates")[0];
        Assert.Equal("//*[@AutomationId='CalculatorResults']", first.GetProperty("value").GetString());
        Assert.Equal("automation-id", first.GetProperty("signal").GetString());
        Assert.Contains("Text contains digits and may be dynamic.", reply.GetProperty("note").GetString());
    }

    [Fact]
    public void Locator_UsesTheNewestSnapshotOfTheSession_WhenNoneIsGiven()
    {
        TakeSnapshot();
        var second = TakeSnapshot();

        var reply = Json(Run("desktop", "locator", "--session", "d1", "--ref", RefOf(File.ReadAllText(second), "equalButton")));

        Assert.Equal("//*[@AutomationId='equalButton']", reply.GetProperty("candidates")[0].GetProperty("value").GetString());
    }

    [Fact]
    public void Locator_AWindowThatMovedOnSinceTheSnapshot_IsSnapshotStale()
    {
        var path = TakeSnapshot();
        _server.Title = "Settings";

        var run = Run("desktop", "locator", "--session", "d1", "--ref", "n41", "--snapshot", path);

        Assert.Equal("snapshot_stale", Code(run));
        Assert.Contains("'Settings'", Json(run).GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public void Locator_WhenTheElementWasRecreated_NothingIsOnTarget_SoItIsLacked_NotGuessed()
    {
        var path = TakeSnapshot();
        _server.PageSource = _server.PageSource.Replace("RuntimeId=\"42.", "RuntimeId=\"43.");

        var reply = Json(Run("desktop", "locator", "--session", "d1", "--ref", "n41", "--snapshot", path));

        Assert.True(reply.GetProperty("lacked").GetBoolean());
        Assert.Equal(0, reply.GetProperty("candidates").GetArrayLength());
        Assert.True(reply.GetProperty("rejected").GetInt32() > 0);
        Assert.Contains("matched another element", reply.GetProperty("note").GetString());
    }

    [Fact]
    public void Locator_Errors_AreCoded()
    {
        var path = TakeSnapshot();
        var badRef = Run("desktop", "locator", "--session", "d1", "--ref", "seven", "--snapshot", path);
        var noRef = Run("desktop", "locator", "--session", "d1", "--snapshot", path);
        var missingRef = Run("desktop", "locator", "--session", "d1", "--ref", "n999", "--snapshot", path);
        var missingSnapshot = Run("desktop", "locator", "--session", "d1", "--ref", "n1", "--snapshot", Path.Combine(_repo.Root, "nope.lines.txt"));
        var unknownSession = Run("desktop", "locator", "--session", "nope", "--ref", "n1");

        Assert.Equal("usage", Code(badRef));
        Assert.Equal("usage", Code(noRef));
        Assert.Equal("ref_not_found", Code(missingRef));
        Assert.Equal("snapshot_not_found", Code(missingSnapshot));
        Assert.Equal("session_not_found", Code(unknownSession));
    }

    [Fact]
    public void Locator_WithoutAnySnapshotOfTheSession_IsSnapshotNotFound()
        => Assert.Equal("snapshot_not_found", Code(Run("desktop", "locator", "--session", "d1", "--ref", "n1")));

    [Fact]
    public void Locator_RefusesAWebPair_AndAnOldJsonSnapshot()
    {
        var snapshotDir = Path.Combine(_repo.Root, ".bellatrix", "snapshots");
        Directory.CreateDirectory(snapshotDir);
        var (web, _) = new WebSnapshotStore(snapshotDir).Save("w", new List<RawElementRecord>
        {
            new() { Tag = "button", Visible = true, Attrs = { ["id"] = "go" } },
        }, url: "https://example.test/");
        var oldJson = Path.Combine(snapshotDir, "d1-1.json");
        File.WriteAllText(oldJson, "[]");

        Assert.Equal("snapshot_not_found", Code(Run("desktop", "locator", "--session", "d1", "--ref", "n1", "--snapshot", web.Path)));
        Assert.Equal("snapshot_not_found", Code(Run("desktop", "locator", "--session", "d1", "--ref", "n1", "--snapshot", oldJson)));
    }

    [Fact]
    public void Locator_AllowBrittle_OffersAGeneratedHandle_OnlyWhenAsked()
    {
        const string source = """
            <Window Name="Customer" ClassName="Frame" IsOffscreen="False" RuntimeId="9.1">
            <Edit AutomationId="1048593" ClassName="WindowsForms10.EDIT.app.0.141b42a_r6_ad1" IsOffscreen="False" RuntimeId="9.2" />
            </Window>
            """;
        _server.PageSource = source;
        _server.Title = "Customer";
        var path = TakeSnapshot();

        var strict = Json(Run("desktop", "locator", "--session", "d1", "--ref", "n2", "--snapshot", path));
        var brittle = Json(Run("desktop", "locator", "--session", "d1", "--ref", "n2", "--snapshot", path, "--allow-brittle"));

        Assert.True(strict.GetProperty("lacked").GetBoolean());
        Assert.Contains("Retry with --allow-brittle", strict.GetProperty("note").GetString());
        var candidate = brittle.GetProperty("candidates")[0];
        Assert.Equal("//*[@AutomationId='1048593']", candidate.GetProperty("value").GetString());
        Assert.Equal("brittle", candidate.GetProperty("stability").GetString());
        Assert.False(candidate.GetProperty("checks").GetProperty("nonVolatile").GetBoolean());
    }

    [Fact]
    public void Locator_IsListedInHelp_WithItsFlagsAndOutput()
    {
        var help = Json(Run("desktop", "help", "--json"));

        var verb = help.GetProperty("commands").EnumerateArray()
            .Single(v => v.GetProperty("domain").GetString() == "desktop" && v.GetProperty("name").GetString() == "locator");
        Assert.Contains("candidates", verb.GetProperty("output").GetString());
        Assert.Contains(new[] { "ref", "snapshot", "allow-brittle", "session" }, f => verb.GetProperty("flags").EnumerateArray().Any(x => x.GetProperty("name").GetString() == f));
    }

    private static string Code((int Exit, string Output) run) => Json(run).GetProperty("error").GetProperty("code").GetString()!;

    private static JsonElement Json((int Exit, string Output) run) => JsonDocument.Parse(run.Output).RootElement.Clone();

    private static string FixtureDir([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshots"));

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

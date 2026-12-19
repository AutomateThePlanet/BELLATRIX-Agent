using System.Text.Json;
using Bellatrix.Execution.SessionMounting;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Desktop;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>bellatrix desktop snapshot</c> and <c>desktop find</c> end to end in process, against a fake W3C server whose page source
/// is the synthetic Windows Calculator tree (tests/fixtures/snapshots). The session is seeded in the registry, so the CLI
/// mounts it by id exactly as it does after a real <c>start-session</c>.
/// </summary>
public class DesktopSnapshotCommandTests : IDisposable
{
    private readonly FakeAppiumServer _server = new();
    private readonly TempRepo _repo = new();

    public DesktopSnapshotCommandTests()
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

    private string SnapshotDir => Path.Combine(_repo.Root, ".bellatrix", "snapshots");

    [Fact]
    public void Snapshot_SavesThePair_AndReturnsOnlyTheReference()
    {
        var reply = Json(Run("desktop", "snapshot", "--session", "d1"));

        Assert.Equal(
            new[] { "path", "sessionId", "lineCount", "totalLines", "approxTokens", "truncated", "summary" },
            reply.EnumerateObject().Select(p => p.Name).ToArray());
        var path = reply.GetProperty("path").GetString()!;
        Assert.StartsWith(SnapshotDir, path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(45, reply.GetProperty("lineCount").GetInt32());
        Assert.Equal(45, reply.GetProperty("totalLines").GetInt32());
        Assert.False(reply.GetProperty("truncated").GetBoolean());
        Assert.True(reply.GetProperty("summary").GetProperty("interactive").GetInt32() > 0);
        Assert.Equal(34, reply.GetProperty("summary").GetProperty("topControlTypes").GetProperty("Button").GetInt32());
        Assert.False(reply.TryGetProperty("elementCount", out _));
        Assert.Equal(
            File.ReadAllText(Path.Combine(FixtureDir(), "desktop-calculator.lines.txt")).Replace("\r\n", "\n"),
            File.ReadAllText(path));
        var snapshot = new DesktopSnapshotStore().LoadSnapshot(path);
        Assert.Equal("Calculator", snapshot.Window);
    }

    [Fact]
    public void Snapshot_Inline_NeedsAllowLarge_AndThenReturnsTheLines_AndStillSavesThePair()
    {
        var guarded = Run("desktop", "snapshot", "--session", "d1", "--inline");
        var reply = Json(Run("desktop", "snapshot", "--session", "d1", "--inline", "--allow-large"));

        Assert.Equal("context_guard", Json(guarded).GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(45, reply.GetProperty("lines").GetArrayLength());
        Assert.StartsWith("n1 Window Name=Calculator", reply.GetProperty("lines")[0].GetString());
        Assert.True(File.Exists(DesktopSnapshotStore.RecordsPathOf(reply.GetProperty("path").GetString()!)));
    }

    [Fact]
    public void Snapshot_MaxLines_CapsTheFile_AndSetsTruncated()
    {
        var reply = Json(Run("desktop", "snapshot", "--session", "d1", "--max-lines", "4"));

        Assert.Equal(4, reply.GetProperty("lineCount").GetInt32());
        Assert.Equal(45, reply.GetProperty("totalLines").GetInt32());
        Assert.True(reply.GetProperty("truncated").GetBoolean());
        Assert.Equal(4, File.ReadAllLines(reply.GetProperty("path").GetString()!).Length);
    }

    [Fact]
    public void Snapshot_GrepAndInteractiveOnly_FilterTheReplyOnly_TheFullPairIsSaved()
    {
        var grep = Json(Run("desktop", "snapshot", "--session", "d1", "--grep", "^num[12]Button$", "--max", "5"));
        var interactive = Json(Run("desktop", "snapshot", "--session", "d1", "--interactive-only", "--max", "3"));

        var matches = grep.GetProperty("matches");
        Assert.Equal(2, matches.GetProperty("total").GetInt32());
        Assert.Equal(2, matches.GetProperty("lines").GetArrayLength());
        Assert.Equal("grep", matches.GetProperty("query").GetProperty("mode").GetString());
        Assert.Equal(34, interactive.GetProperty("matches").GetProperty("total").GetInt32());
        Assert.Equal(3, interactive.GetProperty("matches").GetProperty("count").GetInt32());
        Assert.True(interactive.GetProperty("matches").GetProperty("truncated").GetBoolean());
        Assert.Equal("interactive-only", interactive.GetProperty("matches").GetProperty("query").GetProperty("mode").GetString());
        Assert.Equal(2, Directory.GetFiles(SnapshotDir, "*.lines.txt").Length);
        Assert.All(Directory.GetFiles(SnapshotDir, "*.lines.txt"), f => Assert.Equal(45, File.ReadAllLines(f).Length));
    }

    [Fact]
    public void GetViewSnapshot_StaysAnAliasOfSnapshot()
        => Assert.Equal(45, Json(Run("desktop", "get-view-snapshot", "--session", "d1")).GetProperty("lineCount").GetInt32());

    [Fact]
    public void Find_OnASavedSnapshot_NeedsNoDriver_AndReturnsLines()
    {
        var saved = Json(Run("desktop", "snapshot", "--session", "d1")).GetProperty("path").GetString()!;
        _server.Dispose(); // from here on the window is not reachable

        var byId = Json(Run("desktop", "find", "--snapshot", saved, "--automation-id", "num7Button"));
        var byName = Json(Run("desktop", "find", "--snapshot", saved, "--name", "memory", "--max", "2"));
        var byType = Json(Run("desktop", "find", "--snapshot", saved, "--control-type", "window"));
        var byText = Json(Run("desktop", "find", "--snapshot", saved, "--text", "Display is"));
        var byRecords = Json(Run("desktop", "find", "--snapshot", saved[..^".lines.txt".Length] + ".records.json", "--automation-id", "equalButton"));

        Assert.Equal(new[] { "n41 Button AutomationId=num7Button Name=Seven" }, byId.GetProperty("lines").EnumerateArray().Select(l => l.GetString()));
        Assert.Equal("automation-id", byId.GetProperty("query").GetProperty("mode").GetString());
        Assert.Equal(6, byName.GetProperty("total").GetInt32()); // the Memory controls group and its five buttons
        Assert.Equal(2, byName.GetProperty("count").GetInt32());
        Assert.True(byName.GetProperty("truncated").GetBoolean());
        Assert.Equal(2, byType.GetProperty("total").GetInt32()); // both windows
        Assert.Equal("control-type", byType.GetProperty("query").GetProperty("mode").GetString());
        Assert.Single(byText.GetProperty("lines").EnumerateArray());
        Assert.Contains("CalculatorResults", byText.GetProperty("lines")[0].GetString());
        Assert.Equal(saved, byId.GetProperty("snapshot").GetString());
        Assert.StartsWith("n32 Button", byRecords.GetProperty("lines")[0].GetString());
    }

    [Fact]
    public void Find_Live_SavesThePair_AndNamesIt_SoItsRefsResolve()
    {
        var reply = Json(Run("desktop", "find", "--session", "d1", "--automation-id", "plusButton"));

        var saved = reply.GetProperty("snapshot").GetString()!;
        Assert.True(File.Exists(saved));
        var line = reply.GetProperty("lines")[0].GetString()!;
        var refNumber = int.Parse(line[1..line.IndexOf(' ')]);
        var record = new DesktopSnapshotStore().LoadSnapshot(saved).Records.Single(r => r.Ref == refNumber);
        Assert.Equal("Button", record.Tag);
        Assert.Equal("plusButton", record.Attr("AutomationId"));
    }

    [Fact]
    public void Find_Live_AppliesRetention_ToThisSessionOnly()
    {
        Assert.Equal(0, Run("desktop", "snapshot", "--session", "d1").Exit);
        Assert.Equal(0, Run("desktop", "find", "--session", "d1", "--interactive-only", "--keep", "1").Exit);

        Assert.Single(Directory.GetFiles(SnapshotDir, "*.lines.txt"));
    }

    [Fact]
    public void Find_WithoutAFilter_OrWithAMissingOrOldSnapshot_FailsBeforeTouchingTheWindow()
    {
        Directory.CreateDirectory(SnapshotDir);
        var oldJson = Path.Combine(SnapshotDir, "d1-1.json");
        File.WriteAllText(oldJson, "[]");
        var none = Run("desktop", "find", "--session", "d1");
        var missing = Run("desktop", "find", "--snapshot", Path.Combine(_repo.Root, "nope.lines.txt"), "--name", "x");
        var old = Run("desktop", "find", "--snapshot", oldJson, "--name", "x");
        var badMax = Run("desktop", "find", "--session", "d1", "--name", "x", "--max", "0");

        Assert.Equal("usage", Code(none));
        Assert.Equal("snapshot_not_found", Code(missing));
        Assert.Equal("snapshot_not_found", Code(old));
        Assert.Contains("older versions", Json(old).GetProperty("error").GetProperty("message").GetString());
        Assert.Equal("usage", Code(badMax));
        Assert.Empty(Directory.GetFiles(SnapshotDir, "*.lines.txt")); // a failed find saves nothing
    }

    [Fact]
    public void Find_RefusesAWebPair()
    {
        Directory.CreateDirectory(SnapshotDir);
        var (web, _) = new WebSnapshotStore(SnapshotDir).Save("w", new List<Bellatrix.Execution.Snapshots.Lines.RawElementRecord>
        {
            new() { Tag = "button", Visible = true, Attrs = { ["id"] = "go" } },
        }, url: "https://example.test/");

        var run = Run("desktop", "find", "--snapshot", web.Path, "--name", "go");

        Assert.Equal("snapshot_not_found", Code(run));
    }

    [Fact]
    public void QuerySnapshot_StaysAnAliasOfFind_AndAnUnknownSessionIsReported()
    {
        var saved = Json(Run("desktop", "snapshot", "--session", "d1")).GetProperty("path").GetString()!;

        var alias = Json(Run("desktop", "query-snapshot", "--snapshot", saved, "--automation-id", "clearButton"));
        var unknown = Run("desktop", "snapshot", "--session", "nope");

        Assert.Equal(1, alias.GetProperty("count").GetInt32());
        Assert.Equal("session_not_found", Code(unknown));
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

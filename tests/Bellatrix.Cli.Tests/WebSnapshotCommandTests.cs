using System.Text.Json;
using Bellatrix.Execution.Snapshots;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>bellatrix web snapshot</c> and <c>web find</c> end to end in process, against a fake W3C server whose script
/// result is the recorded collector output of the react-hashed fixture page (tests/fixtures/snapshot-lines).
/// </summary>
public class WebSnapshotCommandTests : IDisposable
{
    private readonly FakeSeleniumServer _server = new();
    private readonly TempRepo _repo = new();

    public WebSnapshotCommandTests()
    {
        _server.ExecuteResult = File.ReadAllText(Path.Combine(WebSnapshotStoreTests.Dir(), "react-hashed.records.json"));
        Assert.Equal(0, Run("web", "start-session", "--browser", "chrome", "--remote-url", _server.BaseUrl, "--session", "w1").Exit);
    }

    public void Dispose()
    {
        Run("web", "close-session", "--session", "w1");
        _server.Dispose();
        _repo.Dispose();
    }

    private string SnapshotDir => Path.Combine(_repo.Root, ".bellatrix", "snapshots");

    [Fact]
    public void Snapshot_SavesThePair_AndReturnsOnlyTheReference()
    {
        var reply = Json(Run("web", "snapshot", "--session", "w1"));

        Assert.Equal(
            new[] { "path", "sessionId", "lineCount", "totalLines", "approxTokens", "truncated", "summary" },
            reply.EnumerateObject().Select(p => p.Name).ToArray());
        var path = reply.GetProperty("path").GetString()!;
        Assert.StartsWith(SnapshotDir, path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(17, reply.GetProperty("lineCount").GetInt32());
        Assert.Equal(17, reply.GetProperty("totalLines").GetInt32());
        Assert.False(reply.GetProperty("truncated").GetBoolean());
        Assert.True(reply.GetProperty("approxTokens").GetInt32() > 0);
        Assert.Equal(12, reply.GetProperty("summary").GetProperty("interactive").GetInt32());
        Assert.True(reply.GetProperty("summary").GetProperty("topTags").EnumerateObject().Count() <= 6);
        Assert.Equal(
            File.ReadAllText(Path.Combine(WebSnapshotStoreTests.Dir(), "react-hashed.lines.txt")).Replace("\r\n", "\n"),
            File.ReadAllText(path));
        Assert.True(File.Exists(WebSnapshotStore.RecordsPathOf(path)));
    }

    [Fact]
    public void Snapshot_Inline_ReturnsTheLines_AndStillSavesThePair()
    {
        var reply = Json(Run("web", "snapshot", "--session", "w1", "--inline", "--allow-large"));

        Assert.Equal(17, reply.GetProperty("lines").GetArrayLength());
        Assert.StartsWith("n1 div id=root", reply.GetProperty("lines")[0].GetString());
        var path = reply.GetProperty("path").GetString()!;
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(WebSnapshotStore.RecordsPathOf(path))); // every printed ref stays resolvable
    }

    [Fact]
    public void Snapshot_MaxLines_CapsTheFile_AndSetsTruncated()
    {
        var reply = Json(Run("web", "snapshot", "--session", "w1", "--max-lines", "4"));

        Assert.Equal(4, reply.GetProperty("lineCount").GetInt32());
        Assert.Equal(17, reply.GetProperty("totalLines").GetInt32());
        Assert.True(reply.GetProperty("truncated").GetBoolean());
        Assert.Equal(4, File.ReadAllLines(reply.GetProperty("path").GetString()!).Length);
    }

    [Fact]
    public void Snapshot_GrepAndInteractiveOnly_FilterTheReplyOnly_TheFullPairIsSaved()
    {
        var grep = Json(Run("web", "snapshot", "--session", "w1", "--grep", "^login-", "--max", "2"));
        var interactive = Json(Run("web", "snapshot", "--session", "w1", "--interactive-only"));

        var matches = grep.GetProperty("matches");
        Assert.Equal(2, matches.GetProperty("count").GetInt32());
        Assert.Equal(4, matches.GetProperty("total").GetInt32());
        Assert.True(matches.GetProperty("truncated").GetBoolean());
        Assert.Equal("grep", matches.GetProperty("query").GetProperty("mode").GetString());
        Assert.Equal(17, grep.GetProperty("lineCount").GetInt32());
        Assert.Equal(17, File.ReadAllLines(grep.GetProperty("path").GetString()!).Length);

        var all = interactive.GetProperty("matches");
        Assert.Equal(12, all.GetProperty("total").GetInt32());
        Assert.Equal(10, all.GetProperty("count").GetInt32()); // --max defaults to 10
        Assert.True(all.GetProperty("truncated").GetBoolean());
        Assert.Equal("interactive-only", all.GetProperty("query").GetProperty("mode").GetString());
        Assert.Equal(17, File.ReadAllLines(interactive.GetProperty("path").GetString()!).Length);
    }

    [Fact]
    public void Snapshot_Keep_DeletesOlderPairsOfTheSession()
    {
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(0, Run("web", "snapshot", "--session", "w1", "--keep", "2").Exit);
        }

        Assert.Equal(2, Directory.GetFiles(SnapshotDir, "*.lines.txt").Length);
        Assert.Equal(2, Directory.GetFiles(SnapshotDir, "*.records.json").Length);
    }

    [Fact]
    public void Snapshot_DefaultKeep_IsTwenty()
    {
        for (var i = 0; i < 21; i++)
        {
            Assert.Equal(0, Run("web", "snapshot", "--session", "w1").Exit);
        }

        Assert.Equal(20, Directory.GetFiles(SnapshotDir, "*.lines.txt").Length);
    }

    [Theory]
    [InlineData("--max", "0")]
    [InlineData("--max", "x")]
    [InlineData("--keep", "0")]
    [InlineData("--max-lines", "-1")]
    public void Snapshot_BadNumbers_AreUsageErrors(string flag, string value)
    {
        var run = Run("web", "snapshot", "--session", "w1", flag, value);

        Assert.Equal(1, run.Exit);
        Assert.Equal("usage", Json(run).GetProperty("error").GetProperty("code").GetString());
        Assert.False(Directory.Exists(SnapshotDir)); // nothing was captured or saved
    }

    [Theory]
    [InlineData("--text", "Sign", "text")]
    [InlineData("--id", "root", "id")]
    [InlineData("--data-testid", "login", "data-testid")]
    [InlineData("--role", "button", "role")]
    [InlineData("--name", "email", "name")]
    [InlineData("--grep", "login", "grep")]
    [InlineData("--interactive-only", "", "interactive-only")]
    public void Find_QueryMode_IsLowercase_LikeTheFlag(string flag, string value, string expected)
    {
        var path = Json(Run("web", "snapshot", "--session", "w1")).GetProperty("path").GetString()!;
        var args = new List<string> { "web", "find", "--snapshot", path, flag };
        if (value.Length > 0)
        {
            args.Add(value);
        }

        var reply = Json(Run(args.ToArray()));

        Assert.Equal(expected, reply.GetProperty("query").GetProperty("mode").GetString());
    }

    [Fact]
    public void Find_OverASavedSnapshot_ReturnsLines_WithTotalAndTruncated()
    {
        var path = Json(Run("web", "snapshot", "--session", "w1")).GetProperty("path").GetString()!;

        var reply = Json(Run("web", "find", "--snapshot", path, "--data-testid", "login", "--max", "2"));

        Assert.Equal(new[] { "lines", "count", "total", "truncated", "query", "snapshot" }, reply.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(2, reply.GetProperty("count").GetInt32());
        Assert.Equal(4, reply.GetProperty("total").GetInt32());
        Assert.True(reply.GetProperty("truncated").GetBoolean());
        Assert.StartsWith("n8 input data-testid=login-email", reply.GetProperty("lines")[0].GetString());
        Assert.Equal("data-testid", reply.GetProperty("query").GetProperty("mode").GetString());
        Assert.Equal("login", reply.GetProperty("query").GetProperty("value").GetString());
        Assert.Equal(path, reply.GetProperty("snapshot").GetString());

        // the records file of the pair is accepted too
        var viaRecords = Json(Run("web", "find", "--snapshot", WebSnapshotStore.RecordsPathOf(path), "--id", "remember"));
        Assert.Equal(1, viaRecords.GetProperty("count").GetInt32());
        Assert.Equal(path, viaRecords.GetProperty("snapshot").GetString());
    }

    [Fact]
    public void Find_Live_SavesThePairToo_AndNamesIt()
    {
        var reply = Json(Run("web", "find", "--session", "w1", "--text", "Sign in", "--keep", "5"));

        Assert.Equal(2, reply.GetProperty("count").GetInt32());
        var saved = reply.GetProperty("snapshot").GetString()!;
        Assert.True(File.Exists(saved));
        Assert.True(File.Exists(WebSnapshotStore.RecordsPathOf(saved)));

        // a ref the reply printed resolves in the saved records
        var line = reply.GetProperty("lines")[1].GetString()!;
        var refNumber = int.Parse(line[1..line.IndexOf(' ')]);
        var record = new WebSnapshotStore().LoadRecords(saved).Single(r => r.Ref == refNumber);
        Assert.Equal("button", record.Tag);
        Assert.Equal("login-submit", record.Attr("data-testid"));
    }

    [Fact]
    public void Find_Live_AppliesRetention()
    {
        Assert.Equal(0, Run("web", "snapshot", "--session", "w1").Exit);
        Assert.Equal(0, Run("web", "find", "--session", "w1", "--interactive-only", "--keep", "1").Exit);

        Assert.Single(Directory.GetFiles(SnapshotDir, "*.lines.txt"));
    }

    [Fact]
    public void Find_Replies_AreReadableJson_NotUnicodeEscaped()
    {
        var run = Run("web", "find", "--session", "w1", "--text", "open menu");

        Assert.Equal(0, run.Exit);
        Assert.DoesNotContain("\\u0022", run.Output);
        Assert.Contains("aria-label=\\\"Open menu\\\"", run.Output);
    }

    [Fact]
    public void SuccessReadable_KeepsTheOutputAscii_AndRoundTrips()
    {
        var original = Console.Out;
        var captured = new StringWriter();
        try
        {
            Console.SetOut(captured);
            Cli.Output.JsonOutput.SuccessReadable(new { text = "5 \u20ac \u201cquoted\u201d \u2026 \"x\" it's <b> \ud83d\ude00" });
        }
        finally
        {
            Console.SetOut(original);
        }

        var output = captured.ToString().TrimEnd();
        Assert.All(output, c => Assert.True(c < 0x80, "non-ASCII character in " + output));
        Assert.DoesNotContain("\\u0022", output);
        Assert.Contains("\\\"x\\\"", output);
        Assert.Equal("5 \u20ac \u201cquoted\u201d \u2026 \"x\" it's <b> \ud83d\ude00", JsonDocument.Parse(output).RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public void Find_WithoutAFilter_OrWithAMissingSnapshot_FailsBeforeTouchingTheBrowser()
    {
        var none = Run("web", "find", "--session", "w1");
        var missing = Run("web", "find", "--snapshot", Path.Combine(_repo.Root, "nope.lines.txt"), "--id", "x");
        var badMax = Run("web", "find", "--session", "w1", "--id", "x", "--max", "0");

        Assert.Equal("usage", Json(none).GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("snapshot_not_found", Json(missing).GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("usage", Json(badMax).GetProperty("error").GetProperty("code").GetString());
        Assert.False(Directory.Exists(SnapshotDir)); // a failed find saves nothing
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

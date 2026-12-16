using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// The built <c>bellatrix</c> CLI (<c>BELLATRIX_E2E_EXE</c>) driving headless Chrome over the local fixture pages of
/// <c>tests/fixtures/snapshot-lines/</c>: <c>web snapshot</c> must save exactly the golden lines, and <c>web find</c> must
/// return the expected lines, capped and counted. Local files only (no network but the driver download), so CI runs
/// these in the <c>browser-tests</c> job. Skipped unless <c>BELLATRIX_E2E=1</c> and <c>BELLATRIX_E2E_WEB=1</c>.
/// </summary>
public class SnapshotLinesCliBrowserTests
{
    private static readonly string[] Fixtures =
        { "react-hashed", "angular-vue", "shadow-dom", "deep-wrappers", "no-stable-signal", "locator-targets" };

    [E2EFact(Gates = "WEB")]
    public void Snapshot_SavesExactlyTheGoldenLines_ForEveryFixturePage()
    {
        using var cli = new CliProcess("lines-snapshot");
        if (!Start(cli, "s1")) return;

        var failures = new List<string>();
        foreach (var fixture in Fixtures)
        {
            Navigate(cli, "s1", fixture);
            var reply = cli.Run("web", "snapshot", "--session", "s1", "--json").Ok;

            var path = reply.GetProperty("path").GetString()!;
            Assert.EndsWith(".lines.txt", path);
            Assert.True(File.Exists(path.Replace(".lines.txt", ".records.json")), "the records file of the pair");
            var actual = File.ReadAllText(path).Replace("\r\n", "\n").TrimEnd('\n');
            var expected = Golden(fixture + ".lines.txt");
            if (expected != actual)
            {
                failures.Add($"{fixture}:\n--- expected\n{expected}\n--- actual\n{actual}");
            }

            Assert.Equal(expected.Split('\n').Length, reply.GetProperty("lineCount").GetInt32());
            Assert.Equal(reply.GetProperty("lineCount").GetInt32(), reply.GetProperty("totalLines").GetInt32());
            Assert.False(reply.GetProperty("truncated").GetBoolean());
            Assert.True(reply.GetProperty("summary").GetProperty("interactive").GetInt32() > 0 || fixture == "no-stable-signal");
        }

        Assert.True(failures.Count == 0, string.Join("\n\n", failures));
    }

    [E2EFact(Gates = "WEB")]
    public void Find_ReturnsTheExpectedLines_ForTestidTextRoleAndInteractive()
    {
        using var cli = new CliProcess("lines-find");
        if (!Start(cli, "s1")) return;
        Navigate(cli, "s1", "react-hashed");
        var golden = Golden("react-hashed.lines.txt").Split('\n');

        var byTestid = cli.Run("web", "find", "--session", "s1", "--data-testid", "login-submit", "--json").Ok;
        Assert.Equal(golden.Where(l => l.Contains("data-testid=login-submit")), Lines(byTestid));
        Assert.Equal(1, byTestid.GetProperty("total").GetInt32());
        Assert.False(byTestid.GetProperty("truncated").GetBoolean());

        var byText = cli.Run("web", "find", "--session", "s1", "--text", "sign in", "--json").Ok;
        Assert.Equal(2, byText.GetProperty("count").GetInt32());
        Assert.All(Lines(byText), l => Assert.Contains("Sign in", l));

        var byRole = cli.Run("web", "find", "--session", "s1", "--role", "navigation", "--json").Ok;
        Assert.Equal(golden.Where(l => l.Contains(" role=navigation")), Lines(byRole));

        var snapshot = byTestid.GetProperty("snapshot").GetString()!;
        Assert.True(File.Exists(snapshot), "a live find saves the pair it queried");

        // the same query over the saved snapshot needs no browser state and gives the same lines
        var saved = cli.Run("web", "find", "--session", "s1", "--snapshot", snapshot, "--data-testid", "login-submit", "--json").Ok;
        Assert.Equal(Lines(byTestid), Lines(saved));
    }

    [E2EFact(Gates = "WEB")]
    public void Find_MaxCapsTheLines_AndTotalAndTruncatedSayHowMuchWasLeftOut()
    {
        using var cli = new CliProcess("lines-max");
        if (!Start(cli, "s1")) return;
        Navigate(cli, "s1", "react-hashed");

        var reply = cli.Run("web", "find", "--session", "s1", "--interactive-only", "--max", "2", "--json").Ok;

        Assert.Equal(2, reply.GetProperty("count").GetInt32());
        Assert.True(reply.GetProperty("total").GetInt32() > 2);
        Assert.True(reply.GetProperty("truncated").GetBoolean());
        Assert.Equal(2, reply.GetProperty("lines").GetArrayLength());
    }

    [E2EFact(Gates = "WEB")]
    public void Find_OnTheShadowPage_ReturnsLinesWithTheShadowHostPrefix()
    {
        using var cli = new CliProcess("lines-shadow");
        if (!Start(cli, "s1")) return;
        Navigate(cli, "s1", "shadow-dom");

        var reply = cli.Run("web", "find", "--session", "s1", "--interactive-only", "--json").Ok;

        var lines = Lines(reply).ToList();
        Assert.Contains(lines, l => l.Contains(" [S:app-shell>user-card] "));
        Assert.Equal(Golden("shadow-dom.lines.txt").Split('\n').Count(l => l.Contains(" [S:") && IsInteractiveLine(l)), lines.Count(l => l.Contains(" [S:")));
    }

    [E2EFact(Gates = "WEB")]
    public void Snapshot_Keep_LeavesTheNewestPairsOnly()
    {
        using var cli = new CliProcess("lines-keep");
        if (!Start(cli, "s1")) return;
        Navigate(cli, "s1", "deep-wrappers");

        for (var i = 0; i < 3; i++)
        {
            _ = cli.Run("web", "snapshot", "--session", "s1", "--keep", "2", "--json").Ok;
        }

        var dir = Path.Combine(cli.WorkDir, ".bellatrix", "snapshots");
        Assert.Equal(2, Directory.GetFiles(dir, "*.lines.txt").Length);
        Assert.Equal(2, Directory.GetFiles(dir, "*.records.json").Length);
    }

    private static bool IsInteractiveLine(string line)
    {
        var afterPrefix = line[(line.IndexOf("] ", StringComparison.Ordinal) + 2)..];
        return afterPrefix.StartsWith("button ") || afterPrefix.StartsWith("input ") || afterPrefix.StartsWith("a ")
            || afterPrefix.StartsWith("select ") || afterPrefix.StartsWith("textarea ") || afterPrefix.StartsWith("label ");
    }

    private static IEnumerable<string> Lines(JsonElement reply)
        => reply.GetProperty("lines").EnumerateArray().Select(l => l.GetString()!);

    private static bool Start(CliProcess cli, string session)
    {
        var start = cli.Run("web", "start-session", "--browser", "chrome", "--headless", "--session", session, "--json");
        CliProcess.SkipIfUnreachable(start, "chromedriver");
        _ = start.Ok;
        return true;
    }

    private static void Navigate(CliProcess cli, string session, string fixture)
        => _ = cli.Run("web", "navigate", "--session", session, "--url", new Uri(Path.Combine(Dir(), fixture + ".html")).AbsoluteUri, "--json").Ok;

    private static string Golden(string name)
        => File.ReadAllText(Path.Combine(Dir(), name)).Replace("\r\n", "\n").TrimEnd('\n');

    private static string Dir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshot-lines"));
}

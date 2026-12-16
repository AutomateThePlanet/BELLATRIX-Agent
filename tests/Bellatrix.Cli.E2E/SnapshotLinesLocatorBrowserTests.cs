using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// <c>bellatrix web locator</c> and <c>--shadow-path</c> through the built CLI in headless Chrome, on the local fixture pages
/// of <c>tests/fixtures/snapshot-lines/</c>. Every candidate is verified on the real page by the verb itself; these tests
/// check what comes back and then USE the candidates with the element verbs. Local files only, so CI runs them in the
/// <c>browser-tests</c> job. Skipped unless <c>BELLATRIX_E2E=1</c> and <c>BELLATRIX_E2E_WEB=1</c>.
/// </summary>
public class SnapshotLinesLocatorBrowserTests
{
    [E2EFact(Gates = "WEB")]
    public void ReactHashed_TestIdIsTheFirstCandidate_AndAStaleSnapshotIsRefused()
    {
        using var cli = new CliProcess("locator-react");
        Start(cli);
        Navigate(cli, "react-hashed");
        var snapshot = Snapshot(cli);
        var refText = RefOf(cli, snapshot, "--data-testid", "login-submit");

        var reply = Locator(cli, refText, snapshot);

        Assert.False(reply.GetProperty("lacked").GetBoolean());
        var first = reply.GetProperty("candidates")[0];
        Assert.Equal("[data-testid='login-submit']", first.GetProperty("value").GetString());
        Assert.Equal(("css", "stable", "data-testid"), (first.GetProperty("kind").GetString(), first.GetProperty("stability").GetString(), first.GetProperty("signal").GetString()));
        Assert.False(first.TryGetProperty("shadowPath", out _));
        AssertAllChecksTrue(first);
        Assert.True(reply.GetProperty("candidates").GetArrayLength() <= 3);

        Navigate(cli, "angular-vue"); // the page moved on: the snapshot's refs no longer apply
        var stale = cli.Run("web", "locator", "--session", "s1", "--ref", refText, "--snapshot", snapshot, "--json");
        Assert.Equal("snapshot_stale", stale.ErrorCode);
        Assert.NotEqual(0, stale.ExitCode);
    }

    [E2EFact(Gates = "WEB")]
    public void LocatorTargets_AriaLabelLabelsTextAndBrittle()
    {
        using var cli = new CliProcess("locator-targets");
        Start(cli);
        Navigate(cli, "locator-targets");
        var snapshot = Snapshot(cli);

        // only an aria-label identifies the icon button
        var close = Locator(cli, RefOf(cli, snapshot, "--text", "Close dialog"), snapshot).GetProperty("candidates")[0];
        Assert.Equal("button[aria-label='Close dialog']", close.GetProperty("value").GetString());
        Assert.Equal("aria-label", close.GetProperty("signal").GetString());
        AssertAllChecksTrue(close);

        // the input's id is generated; its label is the handle
        var email = Locator(cli, RefOf(cli, snapshot, "--grep", "^email$"), snapshot).GetProperty("candidates")[0];
        Assert.Equal("//input[@id=//label[normalize-space()='Email address']/@for]", email.GetProperty("value").GetString());
        Assert.Equal(("xpath", "label"), (email.GetProperty("kind").GetString(), email.GetProperty("signal").GetString()));

        // a control wrapped by its label
        var checkbox = Locator(cli, RefOf(cli, snapshot, "--grep", "^checkbox$"), snapshot).GetProperty("candidates")[0];
        Assert.Equal("//label[normalize-space()='Subscribe to news']//input", checkbox.GetProperty("value").GetString());

        // CSS upper-cases the text; the DOM text, and so the XPath, keeps "Sign in"
        var signIn = Locator(cli, RefOf(cli, snapshot, "--text", "Sign in"), snapshot).GetProperty("candidates")[0];
        Assert.Equal("//button[normalize-space()='Sign in']", signIn.GetProperty("value").GetString());
        Assert.Equal("text", signIn.GetProperty("signal").GetString());
        Assert.True(cli.Run("web", "is-visible", "--session", "s1", "--locator", signIn.GetProperty("value").GetString()!, "--json").Ok.GetProperty("visible").GetBoolean());

        // two identical Save buttons: nothing tells them apart without a generated class
        var saves = Find(cli, snapshot, "--text", "Save");
        Assert.Equal(2, saves.GetArrayLength());
        var secondSave = Locator(cli, RefFromLine(saves[1].GetString()!), snapshot);
        Assert.True(secondSave.GetProperty("lacked").GetBoolean());
        Assert.Equal(0, secondSave.GetProperty("candidates").GetArrayLength());
        Assert.True(secondSave.GetProperty("note").GetString()!.Length <= 160);

        // the brittle-only control: no line (and no ref) in the default snapshot
        Assert.Equal(0, cli.Run("web", "find", "--session", "s1", "--snapshot", snapshot, "--grep", "css-7lk2dd", "--json").Ok.GetProperty("count").GetInt32());
        var brittleSnapshot = Snapshot(cli, "--include-brittle");
        var brittleRef = RefOf(cli, brittleSnapshot, "--grep", "^css-7lk2dd$");

        var without = Locator(cli, brittleRef, brittleSnapshot);
        Assert.True(without.GetProperty("lacked").GetBoolean());
        Assert.Contains("--allow-brittle", without.GetProperty("note").GetString());

        var with = Locator(cli, brittleRef, brittleSnapshot, "--allow-brittle");
        var only = Assert.Single(with.GetProperty("candidates").EnumerateArray());
        Assert.Equal("button.css-7lk2dd", only.GetProperty("value").GetString());
        Assert.Equal(("brittle", "class"), (only.GetProperty("stability").GetString(), only.GetProperty("signal").GetString()));
        Assert.False(only.GetProperty("checks").GetProperty("nonVolatile").GetBoolean());
        Assert.True(only.GetProperty("checks").GetProperty("unique").GetBoolean());
    }

    [E2EFact(Gates = "WEB")]
    public void ShadowDom_NestedHosts_GiveAShadowPath_ThatTheElementVerbsAccept()
    {
        using var cli = new CliProcess("locator-shadow");
        Start(cli);
        Navigate(cli, "shadow-dom");
        var snapshot = Snapshot(cli);

        var reply = Locator(cli, RefOf(cli, snapshot, "--text", "Search users"), snapshot);

        var first = reply.GetProperty("candidates")[0];
        Assert.Equal("input[aria-label='Search users']", first.GetProperty("value").GetString());
        Assert.Equal("css", first.GetProperty("kind").GetString());
        var path = first.GetProperty("shadowPath").EnumerateArray().Select(p => p.GetString()!).ToArray();
        Assert.Equal(new[] { "app-shell", "[data-testid='card-1']" }, path);
        AssertAllChecksTrue(first);

        var json = JsonSerializer.Serialize(path);
        var value = first.GetProperty("value").GetString()!;
        Assert.Equal("Search users", cli.Run("web", "get-attribute", "--session", "s1", "--locator", value, "--shadow-path", json, "--attribute", "placeholder", "--json").Ok.GetProperty("value").GetString());
        Assert.Equal(0, cli.Run("web", "type-text", "--session", "s1", "--locator", value, "--shadow-path", json, "--text", "falcon", "--json").ExitCode);
        Assert.Equal("falcon", cli.Run("web", "get-attribute", "--session", "s1", "--locator", value, "--shadow-path", json, "--attribute", "value", "--json").Ok.GetProperty("value").GetString());

        // the slotted button lives in app-shell's root, so its path has one hop
        var slotted = Locator(cli, RefOf(cli, snapshot, "--data-testid", "slotted-edit"), snapshot).GetProperty("candidates")[0];
        Assert.Equal(new[] { "app-shell" }, slotted.GetProperty("shadowPath").EnumerateArray().Select(p => p.GetString()));

        // without the path the same selector finds nothing at document level
        Assert.NotEqual(0, cli.Run("web", "get-attribute", "--session", "s1", "--locator", value, "--attribute", "placeholder", "--json").ExitCode);
    }

    [E2EFact(Gates = "WEB")]
    public void ShadowHosts_WithAnIdAndWithAGeneratedId_AreAddressedAsExpected()
    {
        using var cli = new CliProcess("locator-hosts");
        Start(cli);
        Navigate(cli, "locator-targets");
        var snapshot = Snapshot(cli);

        var withId = Find(cli, snapshot, "--text", "Shadow action");
        Assert.StartsWith("n", withId[0].GetString());
        Assert.Contains(" [S:div#basicShadowHost] ", withId[0].GetString());
        var a = Locator(cli, RefFromLine(withId[0].GetString()!), snapshot).GetProperty("candidates")[0];
        Assert.Equal(new[] { "#basicShadowHost" }, a.GetProperty("shadowPath").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal("button[aria-label='Shadow action']", a.GetProperty("value").GetString());
        Assert.Equal("Go", cli.Run("web", "get-text", "--session", "s1", "--locator", a.GetProperty("value").GetString()!, "--shadow-path", "[\"#basicShadowHost\"]", "--json").Ok.GetProperty("text").GetString());

        var generated = Find(cli, snapshot, "--data-testid", "gen-host-button");
        Assert.Contains(" [S:gen-host] ", generated[0].GetString());
        var b = Locator(cli, RefFromLine(generated[0].GetString()!), snapshot).GetProperty("candidates")[0];
        Assert.Equal(new[] { "gen-host" }, b.GetProperty("shadowPath").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal("[data-testid='gen-host-button']", b.GetProperty("value").GetString());
        Assert.Equal("Deep", cli.Run("web", "get-text", "--session", "s1", "--locator", b.GetProperty("value").GetString()!, "--shadow-path", "[\"gen-host\"]", "--json").Ok.GetProperty("text").GetString());
    }

    // ----- helpers -----

    private static void Start(CliProcess cli)
    {
        var start = cli.Run("web", "start-session", "--browser", "chrome", "--headless", "--session", "s1", "--json");
        CliProcess.SkipIfUnreachable(start, "chromedriver");
        _ = start.Ok;
    }

    private static void Navigate(CliProcess cli, string fixture)
        => _ = cli.Run("web", "navigate", "--session", "s1", "--url", new Uri(Path.Combine(Dir(), fixture + ".html")).AbsoluteUri, "--json").Ok;

    private static string Snapshot(CliProcess cli, params string[] extra)
        => cli.Run(new[] { "web", "snapshot", "--session", "s1", "--json" }.Concat(extra).ToArray()).Ok.GetProperty("path").GetString()!;

    private static JsonElement Find(CliProcess cli, string snapshot, string filter, string value)
        => cli.Run("web", "find", "--session", "s1", "--snapshot", snapshot, filter, value, "--json").Ok.GetProperty("lines").Clone();

    private static string RefOf(CliProcess cli, string snapshot, string filter, string value)
    {
        var lines = Find(cli, snapshot, filter, value);
        Assert.Equal(1, lines.GetArrayLength());
        return RefFromLine(lines[0].GetString()!);
    }

    private static string RefFromLine(string line) => Regex.Match(line, @"^n\d+").Value;

    private static JsonElement Locator(CliProcess cli, string refText, string snapshot, params string[] extra)
        => cli.Run(new[] { "web", "locator", "--session", "s1", "--ref", refText, "--snapshot", snapshot, "--json" }.Concat(extra).ToArray()).Ok;

    private static void AssertAllChecksTrue(JsonElement candidate)
    {
        var checks = candidate.GetProperty("checks");
        Assert.Equal(1, checks.GetProperty("matches").GetInt32());
        foreach (var name in new[] { "unique", "onTarget", "nonVolatile", "nonPositional", "noState" })
        {
            Assert.True(checks.GetProperty(name).GetBoolean(), name);
        }
    }

    private static string Dir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshot-lines"));
}

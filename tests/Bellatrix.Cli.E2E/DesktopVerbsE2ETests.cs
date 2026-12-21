using System.Text.Json;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// Every desktop verb of the command registry, run as its own CLI process against WinAppDriver 1.2 (legacy protocol) and the
/// in-repo WPF window tests/fixtures/desktop-verbs-app, with one assertion on an effect the app itself shows (its Status
/// text, its title, its dialog, a PNG on disk). A verb that fails does not stop the others: each is recorded in
/// BELLATRIX_E2E_ARTIFACTS/verbs/verbs-results.json (verb, ok, observed) and the test fails at the end with all of them.
/// </summary>
public class DesktopVerbsE2ETests
{
    private const string Main = "Bellatrix Verbs";
    // Not a substring of Main: an exact title wins, but "Verbs" is contained in both Main and Dialog (the ambiguous case).
    private const string Dialog = "Verbs Popup";

    [E2EFact(Gates = "DESKTOP")]
    public void VerbsApp_EveryDesktopVerb_HasItsEffect()
    {
        var exe = Environment.GetEnvironmentVariable("BELLATRIX_E2E_VERBS_APP");
        Skip.IfNot(!string.IsNullOrEmpty(exe) && File.Exists(exe), "Verbs app not found: set BELLATRIX_E2E_VERBS_APP (scripts/desktop-e2e-ci.ps1 -Action Apps builds it).");

        using var cli = new CliProcess("desktop-verbs");
        cli.Env["McpSettings__Apps__0__Name"] = "verbs";
        cli.Env["McpSettings__Apps__0__Path"] = exe!;
        var artifacts = Path.Combine(Environment.GetEnvironmentVariable("BELLATRIX_E2E_ARTIFACTS") is { Length: > 0 } a ? a : Path.Combine(Path.GetTempPath(), "bellatrix-e2e-artifacts"), "verbs");
        Directory.CreateDirectory(artifacts);

        var start = cli.Run("desktop", "start-session", "--app", "verbs", "--session", "v", "--json");
        CliProcess.SkipIfUnreachable(start, "WinAppDriver");
        _ = start.Ok;
        Thread.Sleep(2000);

        var results = new List<object>();
        var failures = new List<string>();

        void Verb(string name, Func<string> check)
        {
            try
            {
                var observed = check();
                results.Add(new { verb = name, ok = true, observed });
            }
            catch (Exception ex)
            {
                results.Add(new { verb = name, ok = false, observed = ex.Message });
                failures.Add($"{name}: {ex.Message}");
            }
        }

        static string By(string id) => $"//*[@AutomationId='{id}']";
        JsonElement Ok(params string[] args) => cli.Run(args.Append("--json").ToArray()).Ok;
        string Text(string session, string id) => Ok("desktop", "get-text", "--session", session, "--locator", By(id)).GetProperty("text").GetString() ?? "";
        void Equal(string expected, string actual, string what) => Assert.True(expected == actual, $"{what}: expected '{expected}', got '{actual}'");

        Verb("start-session", () => start.Ok.GetProperty("sessionId").GetString()!);
        Verb("list-apps", () =>
        {
            var apps = Ok("desktop", "list-apps");
            Assert.Contains(apps.GetProperty("apps").EnumerateArray(), x => x.GetProperty("name").GetString() == "verbs");
            return apps.GetProperty("count").GetInt32().ToString();
        });
        Verb("list-sessions", () =>
        {
            var sessions = Ok("desktop", "list-sessions");
            Assert.True(sessions.GetProperty("count").GetInt32() >= 1, "the started session is not listed");
            return sessions.GetProperty("count").GetInt32().ToString();
        });
        Verb("get-title", () =>
        {
            var title = Ok("desktop", "get-title", "--session", "v").GetProperty("title").GetString()!;
            Equal(Main, title, "title");
            return title;
        });
        Verb("get-page-source", () =>
        {
            var source = Ok("desktop", "get-page-source", "--session", "v", "--allow-large").GetProperty("pageSource").GetString()!;
            Assert.Contains("AutomationId=\"ClickButton\"", source);
            return source.Length + " chars";
        });
        Verb("snapshot", () =>
        {
            var snap = Ok("desktop", "snapshot", "--session", "v");
            Assert.True(snap.GetProperty("lineCount").GetInt32() > 0);
            return snap.GetProperty("lineCount").GetInt32() + " lines";
        });
        Verb("find", () =>
        {
            var found = Ok("desktop", "find", "--session", "v", "--automation-id", "ClickButton");
            Assert.Equal(1, found.GetProperty("count").GetInt32());
            return found.GetProperty("lines")[0].GetString()!;
        });
        Verb("locator", () =>
        {
            var found = Ok("desktop", "find", "--session", "v", "--automation-id", "ClickButton");
            var reference = found.GetProperty("lines")[0].GetString()!.Split(' ')[0];
            var reply = Ok("desktop", "locator", "--session", "v", "--ref", reference, "--snapshot", found.GetProperty("snapshot").GetString()!);
            Assert.False(reply.GetProperty("lacked").GetBoolean());
            return reply.GetProperty("candidates")[0].GetProperty("value").GetString()!;
        });

        Verb("get-text", () =>
        {
            var text = Text("v", "Greeting");
            Equal("Hello Bellatrix", text, "Greeting text");
            return text;
        });
        Verb("get-attribute", () =>
        {
            var name = Ok("desktop", "get-attribute", "--session", "v", "--locator", By("Greeting"), "--attribute", "Name").GetProperty("value").GetString();
            var disabled = Ok("desktop", "get-attribute", "--session", "v", "--locator", By("DisabledButton"), "--attribute", "IsEnabled").GetProperty("value").GetString();
            Equal("Hello Bellatrix", name ?? "", "Name");
            Equal("False", disabled ?? "", "IsEnabled of the disabled button");
            return $"Name={name}; IsEnabled={disabled}";
        });
        Verb("is-visible", () =>
        {
            var shown = Ok("desktop", "is-visible", "--session", "v", "--locator", By("ClickButton")).GetProperty("visible").GetBoolean();
            // A collapsed control is not in the UI Automation tree at all: it does not exist for the driver, so this is an error, never false.
            var collapsed = cli.Run("desktop", "is-visible", "--session", "v", "--locator", By("HiddenButton"), "--json");
            Assert.True(shown, "the visible button was reported not visible");
            Assert.True(collapsed.ExitCode != 0 && collapsed.ErrorCode == "element_not_found", $"expected element_not_found for the collapsed button, got exit {collapsed.ExitCode}: {collapsed.Stdout}");
            return $"visible={shown}; collapsed={collapsed.ErrorCode}";
        });
        Verb("is-enabled", () =>
        {
            var on = Ok("desktop", "is-enabled", "--session", "v", "--locator", By("ClickButton")).GetProperty("enabled").GetBoolean();
            var off = Ok("desktop", "is-enabled", "--session", "v", "--locator", By("DisabledButton")).GetProperty("enabled").GetBoolean();
            Assert.True(on, "the enabled button was reported disabled");
            Assert.False(off, "the disabled button was reported enabled");
            return $"enabled={on}; disabled={off}";
        });
        Verb("click", () =>
        {
            Assert.True(Ok("desktop", "click", "--session", "v", "--locator", By("ClickButton")).GetProperty("success").GetBoolean());
            var status = Text("v", "Status");
            Equal("clicked", status, "Status after click");
            return status;
        });
        Verb("type-text", () =>
        {
            Assert.True(Ok("desktop", "type-text", "--session", "v", "--locator", By("Input"), "--text", "hello").GetProperty("success").GetBoolean());
            var status = Text("v", "Status");
            Equal("text=hello", status, "Status after type-text");
            return status;
        });
        Verb("get-text (edit)", () =>
        {
            var text = Text("v", "Input");
            Equal("hello", text, "text of the edit");
            return text;
        });
        Verb("type-text (spaces and punctuation)", () =>
        {
            const string typed = "Name: O'Brien & Co. #1, (50%)";
            Ok("desktop", "type-text", "--session", "v", "--locator", By("Input"), "--text", typed);
            var status = Text("v", "Status");
            Equal("text=" + typed, status, "Status after typing punctuation");
            return status;
        });
        Verb("locator flags (--xpath, --strategy xpath)", () =>
        {
            var viaXpath = Ok("desktop", "get-text", "--session", "v", "--xpath", By("Greeting")).GetProperty("text").GetString();
            var viaStrategy = Ok("desktop", "get-text", "--session", "v", "--strategy", "xpath", "--locator", By("Greeting")).GetProperty("text").GetString();
            Equal("Hello Bellatrix", viaXpath ?? "", "--xpath");
            Equal("Hello Bellatrix", viaStrategy ?? "", "--strategy xpath");
            return "both forms read the Greeting";
        });
        Verb("click (missing element is an error)", () =>
        {
            var started = DateTime.UtcNow;
            var missing = cli.Run("desktop", "click", "--session", "v", "--locator", By("NoSuchControl"), "--json");
            Assert.True(missing.ExitCode != 0 && missing.ErrorCode == "element_not_found", $"expected element_not_found, got exit {missing.ExitCode}: {missing.Stdout}");
            return $"exit {missing.ExitCode}, code {missing.ErrorCode}, {(DateTime.UtcNow - started).TotalSeconds:F1}s";
        });
        Verb("click (a malformed XPath is invalid_selector: WinAppDriver answers \"XPath Lookup Error\")", () =>
        {
            var invalid = cli.Run("desktop", "click", "--session", "v", "--locator", "//[", "--json");
            Assert.True(invalid.ExitCode != 0 && invalid.ErrorCode == "invalid_selector", $"expected invalid_selector, got exit {invalid.ExitCode}: {invalid.Stdout}");
            return $"exit {invalid.ExitCode}, code {invalid.ErrorCode}: {invalid.Stdout}";
        });
        Verb("is-visible / is-enabled (missing element is an error, not false)", () =>
        {
            var seen = new List<string>();
            foreach (var verb in new[] { "is-visible", "is-enabled" })
            {
                var missing = cli.Run("desktop", verb, "--session", "v", "--locator", By("NoSuchControl"), "--json");
                Assert.True(missing.ExitCode != 0 && missing.ErrorCode == "element_not_found", $"{verb}: expected element_not_found, got exit {missing.ExitCode}: {missing.Stdout}");
                Assert.DoesNotContain("\"visible\"", missing.Stdout);
                Assert.DoesNotContain("\"enabled\"", missing.Stdout);
                seen.Add($"{verb}: {missing.ErrorCode}");
            }

            return string.Join("; ", seen);
        });
        Verb("clear", () =>
        {
            Assert.True(Ok("desktop", "clear", "--session", "v", "--locator", By("Input")).GetProperty("success").GetBoolean());
            var status = Text("v", "Status");
            Equal("text=", status, "Status after clear");
            return status;
        });
        Verb("maximize", () =>
        {
            Assert.True(Ok("desktop", "maximize", "--session", "v").GetProperty("success").GetBoolean());
            Thread.Sleep(500);
            var status = Text("v", "Status");
            Equal("state=Maximized", status, "Status after maximize");
            return status;
        });
        Verb("take-screenshot", () =>
        {
            var shot = Ok("desktop", "take-screenshot", "--session", "v", "--out", Path.Combine(artifacts, "window.png"));
            var path = shot.GetProperty("path").GetString()!;
            var bytes = File.ReadAllBytes(Path.IsPathRooted(path) ? path : Path.Combine(cli.WorkDir, path));
            Assert.True(bytes.Length > 1000 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47, "not a PNG");
            Assert.True(shot.GetProperty("width").GetInt32() > 100 && shot.GetProperty("height").GetInt32() > 100);
            return $"{shot.GetProperty("width").GetInt32()}x{shot.GetProperty("height").GetInt32()}, {bytes.Length} bytes";
        });

        // ----- the verbs added in 3.4.0: each against the control the verbs app gives it, with the effect the app shows -----

        Verb("double-click", () =>
        {
            Ok("desktop", "click", "--session", "v", "--locator", By("ResetButton"));
            Assert.True(Ok("desktop", "double-click", "--session", "v", "--locator", By("DoubleButton")).GetProperty("success").GetBoolean());
            var status = Text("v", "Status");
            Equal("lclick=2", status, "Status after double-click (the app saw the second press of a pair)");
            // WinAppDriver would answer success and do nothing for a disabled element: the verb refuses it.
            var disabled = cli.Run("desktop", "double-click", "--session", "v", "--locator", By("DisabledButton"), "--json");
            Assert.True(disabled.ExitCode != 0 && disabled.ErrorCode == "element_not_interactable", $"expected element_not_interactable for the disabled button, got exit {disabled.ExitCode}: {disabled.Stdout}");
            return $"{status}; disabled button: {disabled.ErrorCode}";
        });
        Verb("right-click", () =>
        {
            Ok("desktop", "click", "--session", "v", "--locator", By("ResetButton"));
            Assert.True(Ok("desktop", "right-click", "--session", "v", "--locator", By("RightButton")).GetProperty("success").GetBoolean());
            var status = Text("v", "Status");
            Equal("right-clicked", status, "Status after right-click");
            return status;
        });
        Verb("check", () =>
        {
            var first = Ok("desktop", "check", "--session", "v", "--locator", By("Agree"));
            Assert.True(first.GetProperty("checked").GetBoolean() && first.GetProperty("changed").GetBoolean(), $"first check: {first}");
            Equal("agree=True", Text("v", "Status"), "Status after check");
            // Already checked: nothing is clicked (the app would report agree=False if it were toggled twice).
            var again = Ok("desktop", "check", "--session", "v", "--locator", By("Agree"));
            Assert.False(again.GetProperty("changed").GetBoolean(), $"second check: {again}");
            Equal("agree=True", Text("v", "Status"), "Status after checking a checked box");
            return "checked, then left alone";
        });
        Verb("uncheck", () =>
        {
            var first = Ok("desktop", "uncheck", "--session", "v", "--locator", By("Agree"));
            Assert.True(!first.GetProperty("checked").GetBoolean() && first.GetProperty("changed").GetBoolean(), $"first uncheck: {first}");
            Equal("agree=False", Text("v", "Status"), "Status after uncheck");
            var again = Ok("desktop", "uncheck", "--session", "v", "--locator", By("Agree"));
            Assert.False(again.GetProperty("changed").GetBoolean(), $"second uncheck: {again}");
            return "unchecked, then left alone";
        });
        Verb("select (combo box)", () =>
        {
            var reply = Ok("desktop", "select", "--session", "v", "--locator", By("Fruit"), "--text", "Banana");
            Assert.True(reply.GetProperty("verified").GetBoolean(), $"not verified: {reply}");
            Equal("fruit=Banana", Text("v", "Status"), "Status after select");
            return Text("v", "Status");
        });
        Verb("select (list box)", () =>
        {
            var reply = Ok("desktop", "select", "--session", "v", "--locator", By("Colors"), "--text", "Green");
            Assert.True(reply.GetProperty("verified").GetBoolean(), $"not verified: {reply}");
            Equal("color=Green", Text("v", "Status"), "Status after select");
            return Text("v", "Status");
        });
        Verb("select (an item that is not there is element_not_found)", () =>
        {
            var missing = cli.Run("desktop", "select", "--session", "v", "--locator", By("Fruit"), "--text", "Durian", "--json");
            Assert.True(missing.ExitCode != 0 && missing.ErrorCode == "element_not_found", $"expected element_not_found, got exit {missing.ExitCode}: {missing.Stdout}");
            // The combo box it opened is closed again, and the selection is untouched.
            Equal("Banana", Text("v", "Fruit"), "the combo box still shows the earlier choice");
            return $"{missing.ErrorCode}: {missing.Stdout}";
        });
        Verb("wait-visible", () =>
        {
            // A collapsed control is not in the UI tree: before the timers it does not exist for the driver.
            var before = cli.Run("desktop", "is-visible", "--session", "v", "--locator", By("LaterLabel"), "--json");
            Assert.True(before.ErrorCode == "element_not_found", $"LaterLabel should not exist yet, got: {before.Stdout}");
            Ok("desktop", "click", "--session", "v", "--locator", By("StartTimers"));
            var reply = Ok("desktop", "wait-visible", "--session", "v", "--locator", By("LaterLabel"), "--timeout-ms", "15000");
            Assert.True(Ok("desktop", "is-visible", "--session", "v", "--locator", By("LaterLabel")).GetProperty("visible").GetBoolean());
            return $"visible after {reply.GetProperty("waitedMs").GetInt64()} ms";
        });
        Verb("wait-enabled", () =>
        {
            var reply = Ok("desktop", "wait-enabled", "--session", "v", "--locator", By("LaterButton"), "--timeout-ms", "15000");
            Assert.True(Ok("desktop", "is-enabled", "--session", "v", "--locator", By("LaterButton")).GetProperty("enabled").GetBoolean());
            return $"enabled after {reply.GetProperty("waitedMs").GetInt64()} ms";
        });
        Verb("wait-gone", () =>
        {
            var reply = Ok("desktop", "wait-gone", "--session", "v", "--locator", By("GoneLabel"), "--timeout-ms", "20000");
            var after = cli.Run("desktop", "is-visible", "--session", "v", "--locator", By("GoneLabel"), "--json");
            Assert.True(after.ErrorCode == "element_not_found", $"GoneLabel should have left the tree, got: {after.Stdout}");
            return $"gone after {reply.GetProperty("waitedMs").GetInt64()} ms";
        });
        Verb("wait-visible (a timeout is wait_timeout with the condition and the timeout)", () =>
        {
            var started = DateTime.UtcNow;
            var timedOut = cli.Run("desktop", "wait-visible", "--session", "v", "--locator", By("HiddenButton"), "--timeout-ms", "1500", "--json");
            var seconds = (DateTime.UtcNow - started).TotalSeconds;
            Assert.True(timedOut.ExitCode == 1 && timedOut.ErrorCode == "wait_timeout", $"expected wait_timeout, got exit {timedOut.ExitCode}: {timedOut.Stdout}");
            var details = timedOut.Json!.Value.GetProperty("error").GetProperty("details");
            Equal("visible", details.GetProperty("condition").GetString()!, "condition");
            Equal("1500", details.GetProperty("timeoutMs").GetInt32().ToString(), "timeoutMs");
            Assert.True(seconds >= 1.4, $"returned after {seconds:F1}s, before the timeout");
            return $"{timedOut.ErrorCode} after {seconds:F1}s";
        });
        Verb("take-screenshot --locator (one element)", () =>
        {
            var window = Ok("desktop", "take-screenshot", "--session", "v", "--out", Path.Combine(artifacts, "window-again.png"));
            var shot = Ok("desktop", "take-screenshot", "--session", "v", "--locator", By("ClickButton"), "--out", Path.Combine(artifacts, "element.png"));
            var path = shot.GetProperty("path").GetString()!;
            var bytes = File.ReadAllBytes(Path.IsPathRooted(path) ? path : Path.Combine(cli.WorkDir, path));
            Assert.True(bytes.Length > 100 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47, "not a PNG");
            var (w, h) = (shot.GetProperty("width").GetInt32(), shot.GetProperty("height").GetInt32());
            Assert.True(w > 10 && h > 5 && w < window.GetProperty("width").GetInt32() && h < window.GetProperty("height").GetInt32(), $"the element is {w}x{h}, the window {window.GetProperty("width").GetInt32()}x{window.GetProperty("height").GetInt32()}");
            return $"element {w}x{h} in a window of {window.GetProperty("width").GetInt32()}x{window.GetProperty("height").GetInt32()}";
        });

        Verb("attach-window", () =>
        {
            Ok("desktop", "click", "--session", "v", "--locator", By("OpenDialogButton"));
            Thread.Sleep(1500);
            var attached = Ok("desktop", "attach-window", "--session", "w", "--window-title", Dialog);
            Equal(Dialog, Ok("desktop", "get-title", "--session", "w").GetProperty("title").GetString()!, "title of the attached window");
            Ok("desktop", "click", "--session", "w", "--locator", By("DialogOk"));
            var label = Text("w", "DialogLabel");
            Equal("ok pressed", label, "dialog label after OK");
            return $"{attached.GetProperty("sessionId").GetString()}: {label}";
        });
        Verb("reattach-session (to the window the session is already attached to: nothing changes, the window stays open)", () =>
        {
            // Session "w" is on the popup. Ending it and creating another would close the popup on WinAppDriver (measured); a no-op must not.
            var before = cli.Store("desktop").TryGet("w")!.SessionId;
            var same = Ok("desktop", "reattach-session", "--session", "w", "--window-title", Dialog);
            Assert.True(same.GetProperty("success").GetBoolean());
            Assert.False(same.GetProperty("reattached").GetBoolean(), $"expected reattached=false, got {same}");
            Equal(before, cli.Store("desktop").TryGet("w")!.SessionId, "server session of 'w' after the no-op reattach");
            Equal(before, same.GetProperty("sessionId").GetString()!, "sessionId in the reply");
            Equal(Dialog, Ok("desktop", "get-title", "--session", "w").GetProperty("title").GetString()!, "title of 'w' after the no-op reattach (the window is still open)");
            Equal("ok pressed", Text("w", "DialogLabel"), "dialog label after the no-op reattach");
            return $"{before}: reattached=false, '{Dialog}' still open";
        });
        Verb("attach-window (an exact title wins over a longer one that contains it)", () =>
        {
            // "Foo" is contained in "Foo Settings", which is on top of "Foo": taking the first "contains" hit would attach the wrong window.
            Ok("desktop", "click", "--session", "v", "--locator", By("OpenFooButton"));
            Thread.Sleep(1500);
            Ok("desktop", "attach-window", "--session", "foo", "--window-title", "Foo");
            Equal("Foo", Ok("desktop", "get-title", "--session", "foo").GetProperty("title").GetString()!, "title of the window attached as 'Foo'");
            Equal("foo window", Text("foo", "WindowLabel"), "label of the window attached as 'Foo'");
            Ok("desktop", "attach-window", "--session", "settings", "--window-title", "Foo Settings");
            Equal("foo settings window", Text("settings", "WindowLabel"), "label of the window attached as 'Foo Settings'");
            // The sessions stay open: closing one closes its window, and the next verbs still need both windows.
            return "Foo -> 'foo window', Foo Settings -> 'foo settings window'";
        });
        Verb("attach-window (several windows contain the title, none equals it: ambiguous_window)", () =>
        {
            // "Verbs" is part of both the main window ("Bellatrix Verbs") and the popup ("Verbs Popup").
            var started = DateTime.UtcNow;
            var ambiguous = cli.Run("desktop", "attach-window", "--session", "amb", "--window-title", "Verbs", "--json");
            Assert.True(ambiguous.ExitCode != 0 && ambiguous.ErrorCode == "ambiguous_window", $"expected ambiguous_window, got exit {ambiguous.ExitCode}: {ambiguous.Stdout}");
            Assert.Contains(Main, ambiguous.Stdout);
            Assert.Contains(Dialog, ambiguous.Stdout);
            Assert.Null(cli.Store("desktop").TryGet("amb"));
            return $"code {ambiguous.ErrorCode}, {(DateTime.UtcNow - started).TotalSeconds:F1}s";
        });
        Verb("attach-window / reattach-session (two windows with exactly the same title: ambiguous_window)", () =>
        {
            Ok("desktop", "click", "--session", "v", "--locator", By("OpenTwinsButton"));
            Thread.Sleep(1500);
            var seen = new List<string>();
            // A failed reattach must leave session "w" as it was: same server session, same window, still answering.
            var wTitle = Ok("desktop", "get-title", "--session", "w").GetProperty("title").GetString()!;
            var wSession = cli.Store("desktop").TryGet("w")!.SessionId;
            foreach (var args in new[] { new[] { "attach-window", "--session", "twin" }, new[] { "reattach-session", "--session", "w" } })
            {
                var twins = cli.Run(new[] { "desktop" }.Concat(args).Concat(new[] { "--window-title", "Twin", "--json" }).ToArray());
                Assert.True(twins.ExitCode != 0 && twins.ErrorCode == "ambiguous_window", $"{args[0]}: expected ambiguous_window, got exit {twins.ExitCode}: {twins.Stdout}");
                var candidates = JsonDocument.Parse(twins.Stdout).RootElement.GetProperty("error").GetProperty("details").GetProperty("candidates").EnumerateArray().Select(c => c.GetString()).ToList();
                Assert.True(candidates.Count == 2 && candidates.All(c => c == "Twin"), $"{args[0]}: expected both 'Twin' windows as candidates, got [{string.Join(", ", candidates)}]");
                seen.Add($"{args[0]}: {twins.ErrorCode} x{candidates.Count}");
            }

            Assert.Null(cli.Store("desktop").TryGet("twin"));
            Equal(wSession, cli.Store("desktop").TryGet("w")!.SessionId, "server session of 'w' after the failed reattach");
            Equal(wTitle, Ok("desktop", "get-title", "--session", "w").GetProperty("title").GetString()!, "title of 'w' after the failed reattach");
            seen.Add($"w still answers get-title '{wTitle}'");
            return string.Join("; ", seen);
        });
        Verb("reattach-session (an exact title wins)", () =>
        {
            Ok("desktop", "reattach-session", "--session", "w", "--window-title", "Foo");
            var title = Ok("desktop", "get-title", "--session", "w").GetProperty("title").GetString()!;
            Equal("Foo", title, "title after reattaching to 'Foo'");
            Equal("foo window", Text("w", "WindowLabel"), "label after reattaching to 'Foo'");
            // Closing a session closes its window: both Foo windows go, and "w" is reattached to the main window next.
            Ok("desktop", "close-session", "--session", "settings");
            Ok("desktop", "close-session", "--session", "foo");
            return title;
        });
        Verb("reattach-session", () =>
        {
            var reattached = Ok("desktop", "reattach-session", "--session", "w", "--window-title", Main);
            Assert.True(reattached.GetProperty("success").GetBoolean());
            var title = Ok("desktop", "get-title", "--session", "w").GetProperty("title").GetString()!;
            Equal(Main, title, "title after reattach");
            // Reset the Status text through the reattached session and read it back: it is the main window's own control.
            Ok("desktop", "click", "--session", "w", "--locator", By("ResetButton"));
            Equal("ready", Text("w", "Status"), "the main window's Status read through the reattached session after Reset");
            return title;
        });
        Verb("close-session (a session attached to a window closes that window; there is no separate close-window verb)", () =>
        {
            // The first popup closed when its session "w" was ended by the reattach above, but a few seconds later: let that event arrive first,
            // then use a fresh popup, so that only this close can produce "popup-closed" (the app sets it from the popup's Closed event).
            var earlier = "";
            for (var i = 0; i < 16 && !earlier.StartsWith("popup-closed"); i++)
            {
                earlier = Text("w", "Status");
                if (!earlier.StartsWith("popup-closed")) Thread.Sleep(500);
            }
            Assert.True(earlier.StartsWith("popup-closed"), $"the first popup did not close when its session ended: Status reads '{earlier}'");
            Ok("desktop", "click", "--session", "w", "--locator", By("ResetButton"));
            Equal("ready", Text("w", "Status"), "Status after Reset");
            Ok("desktop", "click", "--session", "w", "--locator", By("OpenDialogButton"));
            Thread.Sleep(1500);
            Ok("desktop", "attach-window", "--session", "pop", "--window-title", Dialog);
            Equal(Dialog, Ok("desktop", "get-title", "--session", "pop").GetProperty("title").GetString()!, "title of the session about to be closed");
            Equal("ready", Text("w", "Status"), "Status before the close (nothing closed yet)");
            Assert.True(Ok("desktop", "close-session", "--session", "pop").GetProperty("success").GetBoolean());
            var status = "";
            for (var i = 0; i < 16 && !status.StartsWith("popup-closed"); i++)
            {
                Thread.Sleep(500);
                status = Text("w", "Status");
            }
            Assert.True(status.StartsWith("popup-closed"), $"the popup did not close with its session: the main window's Status reads '{status}'");
            Assert.Null(cli.Store("desktop").TryGet("pop"));
            return $"the popup closed with its session ({status})";
        });
        Verb("close-session", () =>
        {
            Assert.True(Ok("desktop", "close-session", "--session", "w").GetProperty("success").GetBoolean());
            Assert.True(Ok("desktop", "close-session", "--session", "v").GetProperty("success").GetBoolean());
            Assert.Null(cli.Store("desktop").TryGet("v"));
            Assert.Null(cli.Store("desktop").TryGet("w"));
            return "both closed";
        });

        File.WriteAllText(Path.Combine(artifacts, "verbs-results.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        Assert.True(failures.Count == 0, "Desktop verbs that failed:\n" + string.Join("\n", failures));
    }
}

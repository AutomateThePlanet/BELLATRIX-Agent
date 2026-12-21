using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// A measurement, not a test: which raw wire forms does WinAppDriver 1.2 (legacy JSON Wire) accept for the verbs that
/// are being added to the desktop domain (double-click, right-click, check/uncheck, select by text, wait, element
/// screenshot, close-window)? Every form is sent as a plain HTTP request to the session the CLI created, and the HTTP status,
/// the body, the time and the effect the verbs app shows are written to BELLATRIX_E2E_ARTIFACTS/probe/probe-results.json.
/// An answer from the driver never fails the test (a refusal is a result); only a session that cannot start does.
/// The implementation of the verbs follows this artifact. Desktop E2E job only; never run on a developer machine.
/// </summary>
public class DesktopWireProbeE2ETests
{
    private const string W3CKey = "element-6066-11e4-a52e-4f735466cecf";
    private const string Dialog = "Verbs Popup";

    private sealed record Reply(int Http, string Raw, JsonNode? Json)
    {
        public string? Element => ElementOf(Json?["value"]);

        public IReadOnlyList<string> Elements
            => Json?["value"] is JsonArray list ? list.Select(ElementOf).Where(e => e is not null).Select(e => e!).ToList() : new List<string>();

        private static string? ElementOf(JsonNode? node)
            => node is JsonObject o ? (o["ELEMENT"] ?? o[W3CKey])?.GetValue<string>() : null;
    }

    [E2EFact(Gates = "DESKTOP")]
    public void Probe_WinAppDriver_WireForms()
    {
        var exe = Environment.GetEnvironmentVariable("BELLATRIX_E2E_VERBS_APP");
        Skip.IfNot(!string.IsNullOrEmpty(exe) && File.Exists(exe), "Verbs app not found: set BELLATRIX_E2E_VERBS_APP (scripts/desktop-e2e-ci.ps1 -Action Apps builds it).");

        using var cli = new CliProcess("desktop-probe");
        cli.Env["McpSettings__Apps__0__Name"] = "verbs";
        cli.Env["McpSettings__Apps__0__Path"] = exe!;
        var artifacts = Path.Combine(Environment.GetEnvironmentVariable("BELLATRIX_E2E_ARTIFACTS") is { Length: > 0 } a ? a : Path.Combine(Path.GetTempPath(), "bellatrix-e2e-artifacts"), "probe");
        Directory.CreateDirectory(artifacts);

        var start = cli.Run("desktop", "start-session", "--app", "verbs", "--session", "p", "--json");
        CliProcess.SkipIfUnreachable(start, "WinAppDriver");
        _ = start.Ok;
        Thread.Sleep(2000);

        var record = cli.Store("desktop").TryGet("p")!;
        var server = record.ServerUrl.TrimEnd('/');
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        var steps = new List<object>();

        Reply Send(string session, string method, string path, JsonNode? body)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), $"{server}/session/{session}{path}");
            if (method is "POST" or "PUT")
            {
                request.Content = new StringContent((body ?? new JsonObject()).ToJsonString(), Encoding.UTF8, "application/json");
            }

            using var response = http.Send(request);
            var raw = new StreamReader(response.Content.ReadAsStream()).ReadToEnd();
            JsonNode? json = null;
            try { json = JsonNode.Parse(raw); } catch (JsonException) { }
            return new Reply((int)response.StatusCode, raw, json);
        }

        Reply OnMain(string method, string path, JsonNode? body = null) => Send(record.SessionId, method, path, body);
        Reply Find(string session, string xpath) => Send(session, "POST", "/element", new JsonObject { ["using"] = "xpath", ["value"] = xpath });
        string By(string id) => $"//*[@AutomationId='{id}']";
        string El(string id) => Find(record.SessionId, By(id)).Element ?? throw new InvalidOperationException($"no element {id}");
        string StatusText() { try { return OnMain("GET", $"/element/{El("Status")}/text").Json?["value"]?.GetValue<string>() ?? "?"; } catch (Exception ex) { return "error: " + ex.Message; } }
        void Reset() { try { OnMain("POST", $"/element/{El("ResetButton")}/click"); Thread.Sleep(150); } catch { /* the probe below records what it sees */ } }
        static string Cut(string s) => s.Length <= 1500 ? s : s[..1500] + "...(cut)";

        // One request: records the request, the answer, the time, and (effect) what the app's Status text shows afterwards.
        Reply? Step(string name, string method, string path, JsonNode? body = null, bool effect = false, string? session = null, int settleMs = 400)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                var reply = Send(session ?? record.SessionId, method, path, body);
                var ms = clock.ElapsedMilliseconds;
                string? after = null;
                if (effect)
                {
                    Thread.Sleep(settleMs);
                    after = StatusText();
                }

                steps.Add(new { name, request = $"{method} {path}", body = body?.ToJsonString(), http = reply.Http, response = Cut(reply.Raw), ms, statusAfter = after });
                return reply;
            }
            catch (Exception ex)
            {
                steps.Add(new { name, request = $"{method} {path}", body = body?.ToJsonString(), exception = ex.GetType().Name + ": " + ex.Message });
                return null;
            }
        }

        void Group(string name, Action run)
        {
            try { run(); }
            catch (Exception ex) { steps.Add(new { name, groupException = ex.GetType().Name + ": " + ex.Message }); }
        }

        static JsonObject ElementRef(string key, string id) => new() { [key] = id };

        static JsonObject PointerActions(string originKey, string id, int button, int presses)
        {
            var pointer = new JsonArray { new JsonObject { ["type"] = "pointerMove", ["duration"] = 0, ["origin"] = ElementRef(originKey, id), ["x"] = 0, ["y"] = 0 } };
            for (var i = 0; i < presses; i++)
            {
                pointer.Add(new JsonObject { ["type"] = "pointerDown", ["button"] = button });
                pointer.Add(new JsonObject { ["type"] = "pointerUp", ["button"] = button });
            }

            return new JsonObject { ["actions"] = new JsonArray { new JsonObject { ["type"] = "pointer", ["id"] = "mouse", ["parameters"] = new JsonObject { ["pointerType"] = "mouse" }, ["actions"] = pointer } } };
        }

        Group("session", () =>
        {
            Step("session capabilities", "GET", "");
            Step("window handle", "GET", "/window_handle");
            Step("window handles", "GET", "/window_handles");
            Step("unknown endpoint (error shape)", "POST", "/no_such_command");
        });

        Group("find", () =>
        {
            Step("find one: missing element (time = the implicit wait)", "POST", "/element", new JsonObject { ["using"] = "xpath", ["value"] = By("NoSuchControl") });
            Step("find many: missing element (empty list or error?)", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = By("NoSuchControl") });
            Step("find many: present element", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = By("ClickButton") });
            Step("find many: collapsed control (not in the UIA tree?)", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = By("HiddenButton") });
            var disabled = El("DisabledButton");
            Step("click a disabled button (error name)", "POST", $"/element/{disabled}/click", effect: true);
            Step("type into a disabled button (error name)", "POST", $"/element/{disabled}/value", new JsonObject { ["value"] = new JsonArray("x"), ["text"] = "x" }, effect: true);
        });

        Group("double-click", () =>
        {
            foreach (var (label, run) in new (string, Func<string, Reply?>)[]
            {
                ("JSON Wire: moveto element + POST /doubleclick", id => { Step("moveto element", "POST", "/moveto", new JsonObject { ["element"] = id }); return Step("doubleclick", "POST", "/doubleclick", effect: true); }),
                ("JSON Wire: touch/doubleclick", id => Step("touch/doubleclick", "POST", "/touch/doubleclick", new JsonObject { ["element"] = id }, effect: true)),
                ("W3C actions, element key", id => Step("actions double press (W3C key)", "POST", "/actions", PointerActions(W3CKey, id, 0, 2), effect: true)),
                ("W3C actions, legacy ELEMENT key", id => Step("actions double press (ELEMENT key)", "POST", "/actions", PointerActions("ELEMENT", id, 0, 2), effect: true)),
                ("script: windows: click times=2", id => Step("execute windows: click times 2", "POST", "/execute", new JsonObject { ["script"] = "windows: click", ["args"] = new JsonArray(new JsonObject { ["elementId"] = id, ["times"] = 2 }) }, effect: true)),
                ("script: windows: click, execute/sync", id => Step("execute/sync windows: click times 2", "POST", "/execute/sync", new JsonObject { ["script"] = "windows: click", ["args"] = new JsonArray(new JsonObject { ["elementId"] = id, ["times"] = 2 }) }, effect: true)),
            })
            {
                Reset();
                var id = El("DoubleButton");
                steps.Add(new { name = "-- double-click form: " + label, statusBefore = StatusText() });
                run(id);
            }

            // Two plain clicks in a row, for comparison: the second press is a double-click only if fast enough.
            Reset();
            var button = El("DoubleButton");
            Step("single click (baseline, ClickCount 1)", "POST", $"/element/{button}/click", effect: true);
            Step("two element clicks back to back", "POST", $"/element/{button}/click", effect: true, settleMs: 0);
        });

        Group("right-click", () =>
        {
            foreach (var (label, run) in new (string, Func<string, Reply?>)[]
            {
                ("JSON Wire: moveto element + POST /click button 2", id => { Step("moveto element", "POST", "/moveto", new JsonObject { ["element"] = id }); return Step("click button 2", "POST", "/click", new JsonObject { ["button"] = 2 }, effect: true); }),
                ("JSON Wire: moveto + buttondown/buttonup button 2", id => { Step("moveto element", "POST", "/moveto", new JsonObject { ["element"] = id }); Step("buttondown 2", "POST", "/buttondown", new JsonObject { ["button"] = 2 }); return Step("buttonup 2", "POST", "/buttonup", new JsonObject { ["button"] = 2 }, effect: true); }),
                ("W3C actions button 2, element key", id => Step("actions right press (W3C key)", "POST", "/actions", PointerActions(W3CKey, id, 2, 1), effect: true)),
                ("W3C actions button 2, legacy ELEMENT key", id => Step("actions right press (ELEMENT key)", "POST", "/actions", PointerActions("ELEMENT", id, 2, 1), effect: true)),
                ("script: windows: click button right", id => Step("execute windows: click right", "POST", "/execute", new JsonObject { ["script"] = "windows: click", ["args"] = new JsonArray(new JsonObject { ["elementId"] = id, ["button"] = "right" }) }, effect: true)),
            })
            {
                Reset();
                var id = El("RightButton");
                steps.Add(new { name = "-- right-click form: " + label, statusBefore = StatusText() });
                run(id);
            }
        });

        Group("check / uncheck", () =>
        {
            Reset();
            var agree = El("Agree");
            foreach (var attribute in new[] { "Toggle.ToggleState", "ToggleState", "IsEnabled", "ControlType", "ClassName", "SelectionItem.IsSelected" })
            {
                Step("attribute " + attribute + " (unchecked)", "GET", $"/element/{agree}/attribute/{attribute}");
            }

            Step("selected (unchecked)", "GET", $"/element/{agree}/selected");
            Step("click -> check", "POST", $"/element/{agree}/click", effect: true);
            Step("attribute Toggle.ToggleState (checked)", "GET", $"/element/{agree}/attribute/Toggle.ToggleState");
            Step("selected (checked)", "GET", $"/element/{agree}/selected");
            Step("click -> uncheck", "POST", $"/element/{agree}/click", effect: true);
            Step("attribute Toggle.ToggleState (unchecked again)", "GET", $"/element/{agree}/attribute/Toggle.ToggleState");
        });

        Group("select by text (combo box)", () =>
        {
            Reset();
            var fruit = El("Fruit");
            foreach (var attribute in new[] { "ExpandCollapse.ExpandCollapseState", "Value.Value", "Selection.CanSelectMultiple", "ControlType" })
            {
                Step("combo attribute " + attribute + " (collapsed)", "GET", $"/element/{fruit}/attribute/{attribute}");
            }

            Step("items visible while collapsed? ListItem Banana", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = "//ListItem[@Name='Banana']" });
            Step("items visible while collapsed? any Name=Banana", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = "//*[@Name='Banana']" });
            Step("expand: click the combo box", "POST", $"/element/{fruit}/click", effect: true);
            Step("combo attribute ExpandCollapse.ExpandCollapseState (expanded)", "GET", $"/element/{fruit}/attribute/ExpandCollapse.ExpandCollapseState");
            Step("items after expand: ListItem Banana", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = "//ListItem[@Name='Banana']" });
            Step("items after expand: any Name=Banana", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = "//*[@Name='Banana']" });
            Step("items after expand: children of the combo box", "POST", $"/element/{fruit}/elements", new JsonObject { ["using"] = "xpath", ["value"] = ".//*[@Name='Banana']" });
            Step("items after expand: all ListItems under the combo box", "POST", $"/element/{fruit}/elements", new JsonObject { ["using"] = "xpath", ["value"] = ".//ListItem" });
            var banana = Find(record.SessionId, "//ListItem[@Name='Banana']").Element ?? Find(record.SessionId, "//*[@Name='Banana']").Element;
            if (banana is not null)
            {
                foreach (var attribute in new[] { "SelectionItem.IsSelected", "Name", "ControlType" })
                {
                    Step("item attribute " + attribute + " (before)", "GET", $"/element/{banana}/attribute/{attribute}");
                }

                Step("click the item", "POST", $"/element/{banana}/click", effect: true);
                Step("item attribute SelectionItem.IsSelected (after)", "GET", $"/element/{banana}/attribute/SelectionItem.IsSelected");
            }

            Step("combo attribute ExpandCollapse.ExpandCollapseState (after selecting)", "GET", $"/element/{fruit}/attribute/ExpandCollapse.ExpandCollapseState");
            Step("combo attribute Value.Value (after selecting)", "GET", $"/element/{fruit}/attribute/Value.Value");
            Step("combo text (after selecting)", "GET", $"/element/{fruit}/text");

            Reset();
            Step("send keys 'Cherry' to the combo box (select by typing?)", "POST", $"/element/{fruit}/value", new JsonObject { ["value"] = new JsonArray("C", "h", "e", "r", "r", "y"), ["text"] = "Cherry" }, effect: true);
            Step("combo text (after typing)", "GET", $"/element/{fruit}/text");
        });

        Group("select by text (list box)", () =>
        {
            Reset();
            var colors = El("Colors");
            Step("list items without expanding: ListItem Green", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = "//ListItem[@Name='Green']" });
            Step("list items under the list", "POST", $"/element/{colors}/elements", new JsonObject { ["using"] = "xpath", ["value"] = ".//ListItem" });
            var green = Find(record.SessionId, "//ListItem[@Name='Green']").Element;
            if (green is not null)
            {
                Step("item attribute SelectionItem.IsSelected (before)", "GET", $"/element/{green}/attribute/SelectionItem.IsSelected");
                Step("click the list item", "POST", $"/element/{green}/click", effect: true);
                Step("item attribute SelectionItem.IsSelected (after)", "GET", $"/element/{green}/attribute/SelectionItem.IsSelected");
            }
        });

        Group("wait (conditions that change on their own)", () =>
        {
            Reset();
            var startedAt = Stopwatch.StartNew();
            OnMain("POST", $"/element/{El("StartTimers")}/click");
            var goneLabel = El("GoneLabel");
            var laterButton = El("LaterButton");
            Step("displayed of a not-yet-visible label (absent from the tree)", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = By("LaterLabel") });

            // Poll like the verbs will: every 250 ms; record when each condition first holds.
            var seen = new Dictionary<string, long>();
            string? lateId = null;
            while (startedAt.ElapsedMilliseconds < 9000)
            {
                var t = startedAt.ElapsedMilliseconds;
                if (!seen.ContainsKey("LaterLabel present") && Find(record.SessionId, By("LaterLabel")) is { Element: { } found }) { seen["LaterLabel present"] = t; lateId = found; }
                if (!seen.ContainsKey("LaterButton enabled") && OnMain("GET", $"/element/{laterButton}/enabled").Json?["value"]?.GetValue<bool>() == true) { seen["LaterButton enabled"] = t; }
                if (!seen.ContainsKey("GoneLabel absent (find many = [])") && OnMain("POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = By("GoneLabel") }).Elements.Count == 0) { seen["GoneLabel absent (find many = [])"] = t; }
                if (seen.Count == 3) break;
                Thread.Sleep(250);
            }

            steps.Add(new { name = "poll results (ms after the click on Start timers)", seen });
            Step("old element id of the label that is gone: displayed (stale error name)", "GET", $"/element/{goneLabel}/displayed");
            Step("old element id of the label that is gone: text", "GET", $"/element/{goneLabel}/text");
            Step("old element id of the label that is gone: click", "POST", $"/element/{goneLabel}/click");
            if (lateId is not null)
            {
                Step("LaterLabel displayed once present", "GET", $"/element/{lateId}/displayed");
            }
        });

        Group("element screenshot", () =>
        {
            var click = El("ClickButton");
            var window = Step("window screenshot (reference)", "GET", "/screenshot");
            steps.Add(new { name = "window screenshot size", png = PngSize(window?.Json?["value"]?.GetValue<string>()) });
            Step("element location", "GET", $"/element/{click}/location");
            Step("element size", "GET", $"/element/{click}/size");
            Step("element rect (W3C)", "GET", $"/element/{click}/rect");
            Step("element location_in_view", "GET", $"/element/{click}/location_in_view");
            Step("window rect (W3C)", "GET", "/window/rect");
            Step("window size", "GET", "/window/size");
            Step("window position", "GET", "/window/position");
            var shot = Step("element screenshot (W3C GET /element/{id}/screenshot)", "GET", $"/element/{click}/screenshot");
            steps.Add(new { name = "element screenshot size", png = PngSize(shot?.Json?["value"]?.GetValue<string>()) });
            var shotTwo = Step("element screenshot (legacy GET /screenshot/{id})", "GET", $"/screenshot/{click}");
            steps.Add(new { name = "element screenshot size (legacy)", png = PngSize(shotTwo?.Json?["value"]?.GetValue<string>()) });
        });

        Group("close window", () =>
        {
            // The popup: one session on it, then DELETE /window and DELETE /session are compared by what is left afterwards.
            // Whether a window titled "Verbs Popup" still exists: attaching to it works only if it does (each check needs its own session name).
            var checks = 0;
            string PopupWindow() => cli.Run("desktop", "attach-window", "--session", "check" + ++checks, "--window-title", Dialog, "--json").ErrorCode is null ? "present" : "absent";

            OnMain("POST", $"/element/{El("OpenDialogButton")}/click");
            Thread.Sleep(1500);
            Reset();
            var popup = cli.Run("desktop", "attach-window", "--session", "q", "--window-title", Dialog, "--json").Ok.GetProperty("sessionId").GetString()!;
            steps.Add(new { name = "popup attached", sessionId = popup, mainSession = record.SessionId, sameSession = popup == record.SessionId });
            Step("popup: window handle", "GET", "/window_handle", session: popup);
            Step("popup: window handles", "GET", "/window_handles", session: popup);
            Step("popup: DELETE /window", "DELETE", "/window", session: popup);
            Thread.Sleep(800);
            Step("popup: title after DELETE /window (is the session alive?)", "GET", "/title", session: popup);
            Step("main: title after the popup's DELETE /window", "GET", "/title");
            steps.Add(new { name = "popup window after DELETE /window", popupWindow = PopupWindow() });
            Step("popup: DELETE /session after DELETE /window", "DELETE", "", session: popup);
            Step("main: title after that", "GET", "/title");

            // A second popup, ended with DELETE /session only (what close-session does).
            OnMain("POST", $"/element/{El("OpenDialogButton")}/click");
            Thread.Sleep(1500);
            var popupTwo = cli.Run("desktop", "attach-window", "--session", "r", "--window-title", Dialog, "--json");
            if (popupTwo.ErrorCode is null)
            {
                var id = popupTwo.Ok.GetProperty("sessionId").GetString()!;
                Step("second popup: DELETE /session (close-session)", "DELETE", "", session: id);
                Thread.Sleep(800);
                steps.Add(new { name = "popup window after DELETE /session", popupWindow = PopupWindow() });
                Step("main: title after the second popup's DELETE /session", "GET", "/title");
            }
            else
            {
                steps.Add(new { name = "second popup did not open", error = popupTwo.Stdout });
            }

            // The main window of a second app instance: DELETE /window, then is the process still there and does the session answer?
            var second = cli.Run("desktop", "start-session", "--app", "verbs", "--session", "m", "--json");
            if (second.ErrorCode is null)
            {
                Thread.Sleep(2000);
                var secondId = second.Ok.GetProperty("sessionId").GetString()!;
                var before = Process.GetProcessesByName("BellatrixVerbsApp").Length;
                Step("second instance: DELETE /window on its main window", "DELETE", "/window", session: secondId);
                Thread.Sleep(1500);
                steps.Add(new { name = "BellatrixVerbsApp processes (before/after DELETE /window on the main window)", before, after = Process.GetProcessesByName("BellatrixVerbsApp").Length });
                Step("second instance: title after DELETE /window", "GET", "/title", session: secondId);
                Step("second instance: DELETE /session", "DELETE", "", session: secondId);
                Thread.Sleep(1000);
                steps.Add(new { name = "BellatrixVerbsApp processes after DELETE /session", count = Process.GetProcessesByName("BellatrixVerbsApp").Length });
            }
            else
            {
                steps.Add(new { name = "second instance did not start", error = second.Stdout });
            }
        });

        // Round 2: what does each way of ending a session do to the windows? The window list of the MAIN session is read before and
        // after (GET /window_handles), so no other attach perturbs the measurement.
        Group("close semantics (window handles of the main session)", () =>
        {
            int Handles() => OnMain("GET", "/window_handles").Json?["value"] is JsonArray list ? list.Count : -1;
            string OpenPopup(string name)
            {
                OnMain("POST", $"/element/{El("OpenDialogButton")}/click");
                Thread.Sleep(1500);
                return cli.Run("desktop", "attach-window", "--session", name, "--window-title", Dialog, "--json").Ok.GetProperty("sessionId").GetString()!;
            }

            // Windows still open after the earlier rounds (so the numbers below are relative).
            steps.Add(new { name = "handles of the main session at the start", count = Handles() });

            var a = OpenPopup("c1");
            steps.Add(new { name = "popup open (handles)", count = Handles() });
            Step("c1: DELETE /session only (what the CLI's close-session sends)", "DELETE", "", session: a);
            Thread.Sleep(1500);
            steps.Add(new { name = "handles after DELETE /session on the attached popup session", count = Handles() });

            var b = OpenPopup("c2");
            var viaCli = cli.Run("desktop", "close-session", "--session", "c2", "--json");
            Thread.Sleep(1500);
            steps.Add(new { name = "handles after the CLI's close-session on an attached popup session", exit = viaCli.ExitCode, count = Handles() });

            var c = OpenPopup("c3");
            steps.Add(new { name = "popup open again (handles)", count = Handles() });
            Step("c3: DELETE /window only", "DELETE", "/window", session: c);
            Thread.Sleep(1500);
            steps.Add(new { name = "handles after DELETE /window on the attached popup session", count = Handles() });
            Step("c3: window_handles of the popup session after DELETE /window", "GET", "/window_handles", session: c);
            Step("c3: DELETE /session after DELETE /window", "DELETE", "", session: c);

            // A session on a window can still be pointed at the main window: is the main session itself usable after all that?
            Step("main: title", "GET", "/title");

            // Launched sessions: does ending the session end the app?
            var third = cli.Run("desktop", "start-session", "--app", "verbs", "--session", "n", "--json");
            if (third.ErrorCode is null)
            {
                Thread.Sleep(2000);
                var before = Process.GetProcessesByName("BellatrixVerbsApp").Length;
                var closed = cli.Run("desktop", "close-session", "--session", "n", "--json");
                Thread.Sleep(2000);
                steps.Add(new { name = "BellatrixVerbsApp processes before/after the CLI's close-session on a launched session", before, after = Process.GetProcessesByName("BellatrixVerbsApp").Length, exit = closed.ExitCode });
            }
        });

        // Round 2: the items of a combo box, scoped to the combo box; and what the disabled-button double-click does.
        Group("combo items scoped to the combo box", () =>
        {
            Reset();
            var fruit = El("Fruit");
            OnMain("POST", $"/element/{fruit}/click");
            Thread.Sleep(300);
            var scoped = Step("scoped: .//ListItem[@Name='Cherry'] under the combo box", "POST", $"/element/{fruit}/elements", new JsonObject { ["using"] = "xpath", ["value"] = ".//ListItem[@Name='Cherry']" });
            var global = Step("global: //ListItem[@Name='Cherry']", "POST", "/elements", new JsonObject { ["using"] = "xpath", ["value"] = "//ListItem[@Name='Cherry']" });
            var ids = scoped?.Elements ?? new List<string>();
            steps.Add(new { name = "scoped ids / global ids", scoped = ids, global = global?.Elements });
            if (ids.Count > 0)
            {
                Step("scoped: displayed of the first item", "GET", $"/element/{ids[0]}/displayed");
                Step("scoped: location of the first item", "GET", $"/element/{ids[0]}/location");
                Step("scoped: click the first scoped item", "POST", $"/element/{ids[0]}/click", effect: true);
            }

            Step("combo text after", "GET", $"/element/{fruit}/text");
            Step("combo ExpandCollapseState after", "GET", $"/element/{fruit}/attribute/ExpandCollapse.ExpandCollapseState");

            // The same with the second scoped hit, from a collapsed combo box.
            Reset();
            OnMain("POST", $"/element/{fruit}/click");
            Thread.Sleep(300);
            var again = Find(record.SessionId, "//ListItem[@Name='Apple']").Element;
            Step("global: click the first //ListItem[@Name='Apple']", "POST", $"/element/{again}/click", effect: true);
            Step("combo text after", "GET", $"/element/{fruit}/text");
        });

        Group("disabled and hidden targets of the new verbs", () =>
        {
            Reset();
            var off = El("DisabledButton");
            Step("moveto the disabled button", "POST", "/moveto", new JsonObject { ["element"] = off });
            Step("doubleclick on the disabled button", "POST", "/doubleclick", effect: true);
            Step("moveto, click button 2 on the disabled button", "POST", "/moveto", new JsonObject { ["element"] = off });
            Step("right click on the disabled button", "POST", "/click", new JsonObject { ["button"] = 2 }, effect: true);
            Step("moveto an unknown element id", "POST", "/moveto", new JsonObject { ["element"] = "1.2.3" });
            Step("element screenshot of an unknown element id", "GET", "/element/1.2.3/screenshot");
            Step("element screenshot of the disabled button", "GET", $"/element/{off}/screenshot");
        });

        File.WriteAllText(Path.Combine(artifacts, "probe-results.json"), JsonSerializer.Serialize(steps, new JsonSerializerOptions { WriteIndented = true }));
    }

    // Width and height from the IHDR chunk of a base64 PNG (null when the value is not a PNG).
    private static object? PngSize(string? base64)
    {
        try
        {
            if (string.IsNullOrEmpty(base64)) return null;
            var bytes = Convert.FromBase64String(base64);
            if (bytes.Length < 24 || bytes[0] != 0x89 || bytes[1] != 0x50) return new { notPng = true, bytes = bytes.Length };
            int Read(int at) => (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
            return new { width = Read(16), height = Read(20), bytes = bytes.Length };
        }
        catch (FormatException)
        {
            return new { notBase64 = true };
        }
    }
}

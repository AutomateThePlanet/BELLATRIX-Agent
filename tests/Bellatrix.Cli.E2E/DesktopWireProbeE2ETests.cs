using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// A measurement, not a test (see DesktopWireProbeE2ETests history: round 1 measured the wire forms of the new desktop verbs). Round 3: what
/// does ending a session do to the window it is attached to? The window list of the MAIN session (GET /window_handles) is read before and after
/// each way of ending a popup's session: the CLI's close-session (Selenium Quit), a raw DELETE /session, a raw DELETE /window, and the CLI's
/// close-session on a launched app (does the process end?). Results: BELLATRIX_E2E_ARTIFACTS/probe/probe-results.json. Nothing here fails the test;
/// every popup it opens is closed again, and the processes it started are the only ones it ends. Desktop E2E job only.
/// </summary>
public class DesktopWireProbeE2ETests
{
    private const string Dialog = "Verbs Popup";

    [E2EFact(Gates = "DESKTOP")]
    public void Probe_WhatEndingASessionDoesToItsWindow()
    {
        var exe = Environment.GetEnvironmentVariable("BELLATRIX_E2E_VERBS_APP");
        Skip.IfNot(!string.IsNullOrEmpty(exe) && File.Exists(exe), "Verbs app not found: set BELLATRIX_E2E_VERBS_APP (scripts/desktop-e2e-ci.ps1 -Action Apps builds it).");

        using var cli = new CliProcess("desktop-probe");
        cli.Env["McpSettings__Apps__0__Name"] = "verbs";
        cli.Env["McpSettings__Apps__0__Path"] = exe!;
        var artifacts = Path.Combine(Environment.GetEnvironmentVariable("BELLATRIX_E2E_ARTIFACTS") is { Length: > 0 } a ? a : Path.Combine(Path.GetTempPath(), "bellatrix-e2e-artifacts"), "probe");
        Directory.CreateDirectory(artifacts);

        var startedAt = Process.GetProcessesByName("BellatrixVerbsApp").Select(p => p.Id).ToHashSet();
        var start = cli.Run("desktop", "start-session", "--app", "verbs", "--session", "p", "--json");
        CliProcess.SkipIfUnreachable(start, "WinAppDriver");
        _ = start.Ok;
        Thread.Sleep(2000);

        var record = cli.Store("desktop").TryGet("p")!;
        var server = record.ServerUrl.TrimEnd('/');
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var steps = new List<object>();

        (int Http, string Raw, JsonNode? Json) Send(string session, string method, string path)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), $"{server}/session/{session}{path}");
            using var response = http.Send(request);
            var raw = new StreamReader(response.Content.ReadAsStream()).ReadToEnd();
            JsonNode? json = null;
            try { json = JsonNode.Parse(raw); } catch (JsonException) { }
            return ((int)response.StatusCode, raw, json);
        }

        int Handles() => Send(record.SessionId, "GET", "/window_handles").Json?["value"] is JsonArray list ? list.Count : -1;
        string StatusText()
        {
            var find = new HttpRequestMessage(HttpMethod.Post, $"{server}/session/{record.SessionId}/element") { Content = new StringContent("{\"using\":\"xpath\",\"value\":\"//*[@AutomationId='Status']\"}", Encoding.UTF8, "application/json") };
            var id = JsonNode.Parse(new StreamReader(http.Send(find).Content.ReadAsStream()).ReadToEnd())?["value"]?["ELEMENT"]?.GetValue<string>();
            return id is null ? "?" : Send(record.SessionId, "GET", $"/element/{id}/text").Json?["value"]?.GetValue<string>() ?? "?";
        }

        string OpenPopupSession(string name)
        {
            var find = new HttpRequestMessage(HttpMethod.Post, $"{server}/session/{record.SessionId}/element") { Content = new StringContent("{\"using\":\"xpath\",\"value\":\"//*[@AutomationId='OpenDialogButton']\"}", Encoding.UTF8, "application/json") };
            var id = JsonNode.Parse(new StreamReader(http.Send(find).Content.ReadAsStream()).ReadToEnd())!["value"]!["ELEMENT"]!.GetValue<string>();
            Send(record.SessionId, "POST", $"/element/{id}/click");
            Thread.Sleep(1500);
            return cli.Run("desktop", "attach-window", "--session", name, "--window-title", Dialog, "--json").Ok.GetProperty("sessionId").GetString()!;
        }

        // Leaves the main window alone: closes whatever popup is still open, through a fresh session on it and DELETE /window.
        void ClosePopupsLeft(string label)
        {
            for (var i = 0; i < 3 && Handles() > 1; i++)
            {
                var again = cli.Run("desktop", "attach-window", "--session", $"{label}-clean{i}", "--window-title", Dialog, "--json");
                if (again.ErrorCode is not null) break;
                Send(again.Ok.GetProperty("sessionId").GetString()!, "DELETE", "/window");
                Thread.Sleep(800);
            }
        }

        void Group(string name, Action run)
        {
            try { run(); }
            catch (Exception ex) { steps.Add(new { name, groupException = ex.GetType().Name + ": " + ex.Message }); }
        }

        steps.Add(new { name = "window handles at the start", count = Handles() });

        Group("A: the CLI's close-session on a session attached to a popup", () =>
        {
            OpenPopupSession("a");
            var before = Handles();
            var closed = cli.Run("desktop", "close-session", "--session", "a", "--json");
            Thread.Sleep(2500);
            steps.Add(new { name = "A: CLI close-session on an attached popup", handlesBefore = before, handlesAfter = Handles(), exit = closed.ExitCode, status = StatusText() });
            ClosePopupsLeft("a");
        });

        Group("B: a raw DELETE /session on a session attached to a popup", () =>
        {
            var session = OpenPopupSession("b");
            var before = Handles();
            var reply = Send(session, "DELETE", "");
            Thread.Sleep(2500);
            steps.Add(new { name = "B: raw DELETE /session on an attached popup", handlesBefore = before, handlesAfter = Handles(), http = reply.Http, status = StatusText() });
            ClosePopupsLeft("b");
        });

        Group("C: DELETE /window on a session attached to a popup, then the CLI's close-session", () =>
        {
            var session = OpenPopupSession("c");
            var before = Handles();
            var reply = Send(session, "DELETE", "/window");
            Thread.Sleep(2500);
            var after = Handles();
            var statusAfter = StatusText();
            var closed = cli.Run("desktop", "close-session", "--session", "c", "--json");
            steps.Add(new { name = "C: raw DELETE /window on an attached popup, then CLI close-session", handlesBefore = before, handlesAfter = after, http = reply.Http, status = statusAfter, closeSessionExit = closed.ExitCode, closeSessionStdout = closed.Stdout });
            ClosePopupsLeft("c");
        });

        Group("D: the CLI's close-session on a launched app", () =>
        {
            var second = cli.Run("desktop", "start-session", "--app", "verbs", "--session", "m", "--json");
            Thread.Sleep(2000);
            var before = Process.GetProcessesByName("BellatrixVerbsApp").Length;
            var closed = cli.Run("desktop", "close-session", "--session", "m", "--json");
            Thread.Sleep(3000);
            steps.Add(new { name = "D: CLI close-session on a launched app", processesBefore = before, processesAfter = Process.GetProcessesByName("BellatrixVerbsApp").Length, startExit = second.ExitCode, exit = closed.ExitCode });
        });

        File.WriteAllText(Path.Combine(artifacts, "probe-results.json"), JsonSerializer.Serialize(steps, new JsonSerializerOptions { WriteIndented = true }));

        // Only what this probe started: the verbs apps that were not running when it began.
        cli.Run("desktop", "close-session", "--session", "p", "--json");
        Thread.Sleep(1500);
        foreach (var leftover in Process.GetProcessesByName("BellatrixVerbsApp").Where(p => !startedAt.Contains(p.Id)))
        {
            try { leftover.Kill(); } catch (Exception) { /* already gone */ }
        }
    }
}

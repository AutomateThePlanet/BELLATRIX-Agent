using Bellatrix.Cli.Output;
using Bellatrix.Execution.SessionMounting;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using Bellatrix.Execution.Web;
using OpenQA.Selenium.Remote;

namespace Bellatrix.Cli.Commands;

/// <summary>
/// Thin <c>bellatrix web &lt;verb&gt;</c> handlers: shape arguments → call the web engine → print the
/// JSON contract. No model, no credentials. Session-bearing verbs mount the selected
/// session by id (attach-by-id) before acting; <c>start-session</c> persists the real Selenium session id
/// and server URL. Mirrors <see cref="DesktopCommands"/> — duplicate-per-domain by design.
/// </summary>
internal static class WebCommands
{
    /// <summary>The web verb surface (Selenium): routing, help and drift tests read this.</summary>
    public static readonly IReadOnlyList<CommandSpec<WebCommandContext>> Specs = BuildSpecs();

    /// <summary>Every routable web verb (canonical names + aliases), derived from <see cref="Specs"/>.</summary>
    public static IReadOnlySet<string> KnownVerbs => CommandRegistry.RoutedNames("web");

    private static CommandSpec<WebCommandContext>[] BuildSpecs()
    {
        var session = Flags.Session;
        var locator = Flags.WebLocator;
        CommandSpec<WebCommandContext> Verb(string name, string summary, Func<WebCommandContext, Task<int>> handler, string output, params object[] flags)
            => new("web", name, summary, handler) { Flags = Flags.Of(flags), Output = output };

        return new[]
        {
            Verb("start-session", "Start a browser session (the CLI starts a local driver, or uses --remote-url) and persist it.", StartSession,
                "{sessionId, browser, serverUrl, driverServer: local|remote}", session,
                Flags.Value("browser", "<browser>", "Browser to start.", @default: "chrome", allowed: new[] { "chrome", "firefox", "edge" }),
                Flags.Switch("headless", "Run the browser headless."),
                Flags.Value("width", "<px>", "Window width.", @default: "1920"),
                Flags.Value("height", "<px>", "Window height.", @default: "1080"),
                Flags.Value("remote-url", "<url>", "A Selenium server you run (e.g. http://localhost:4444); default: a local driver the CLI starts.")),
            Verb("close-session", "Close the browser; a local driver started by start-session is stopped too.", CloseSession,
                "{success, sessionId, driverStopped}", session),
            Verb("list-sessions", "List the live web sessions (stale rows of this domain are pruned).", ListSessions, "{sessions[], count}"),
            Verb("navigate", "Open a URL.", Navigate, "{success, url, title}", session,
                Flags.Value("url", "<url>", "Absolute URL (http:// or https://).", required: true)),
            Verb("back", "Browser back.", Back, "{success, url}", session),
            Verb("forward", "Browser forward.", Forward, "{success, url}", session),
            Verb("refresh", "Reload the page.", Refresh, "{success, url}", session),
            Verb("get-title", "Get the page title.", GetTitle, "{title}", session),
            Verb("get-url", "Get the current URL.", GetUrl, "{url}", session),
            Verb("get-page-source", "Return the raw HTML (guarded: needs --allow-large; prefer snapshot + find/locator).", GetPageSource, "{pageSource}", session, Flags.AllowLarge),
            Verb("snapshot", "Capture the page as lines (one per element) to a file pair and return only a compact reference.", Snapshot, Flags.WebSnapshotOutput,
                session, Flags.WebSnapshotCapture) with { Aliases = new[] { "get-view-snapshot" } },
            Verb("find", "Query a saved snapshot (--snapshot) or the live page (which is saved too) for a handful of matching lines.", Find, Flags.WebFindOutput,
                session, Flags.WebSnapshotFile,
                Flags.Value("data-testid", "<value>", "Lines whose data-testid, data-test or data-qa contains the value."),
                Flags.Value("id", "<id>", "Lines whose (non-generated) id contains the value."),
                Flags.Value("role", "<role>", "Lines whose ARIA role equals the value."),
                Flags.Value("name", "<name>", "Lines whose name attribute contains the value."),
                Flags.WebFindText, Flags.WebFindGrep, Flags.WebFindInteractive, Flags.WebMax, Flags.WebKeep, Flags.WebIncludeBrittle) with { Aliases = new[] { "query-snapshot" } },
            Verb("locator", "Build up to 3 ranked locator candidates for one snapshot ref and validate each live in the browser.", Locator, Flags.WebLocatorOutput,
                session, Flags.WebLocatorRef, Flags.WebLocatorSnapshot, Flags.WebAllowBrittle),
            Verb("click", "Click an element.", Click, "{success}", session, locator),
            Verb("type-text", "Type text into an element.", TypeText, "{success}", session, locator,
                Flags.Value("text", "<text>", "Text to type.", required: true)),
            Verb("clear", "Clear an input.", Clear, "{success}", session, locator),
            Verb("select", "Choose an option of a <select> by value.", Select, "{success}", session, locator,
                Flags.Value("value", "<value>", "Option value.", required: true)),
            Verb("get-text", "Get an element's text.", GetText, "{text}", session, locator),
            Verb("get-attribute", "Get an element attribute.", GetAttribute, "{attribute, value}", session, locator,
                Flags.Value("attribute", "<name>", "Attribute name.", required: true)),
            Verb("is-visible", "Whether an element is displayed.", IsVisible, "{visible}", session, locator),
            Verb("is-enabled", "Whether an element is enabled.", IsEnabled, "{enabled}", session, locator),
            Verb("wait-for-element", "Wait until an element exists.", WaitForElement, "{success, found[, error]}", session, locator,
                Flags.Value("timeout-ms", "<ms>", "Maximum wait.", @default: "30000")),
            Verb("wait-for-page-ready", "Wait until document.readyState is complete.", WaitForPageReady, "{success}", session),
            Verb("execute-js", "Run JavaScript in the page and return its result (a result over 1000 characters is withheld unless --allow-large).", ExecuteJs, "{result}", session,
                Flags.Value("script", "<js>", "Script body (use return to produce a value).", required: true), Flags.AllowLarge),
            Verb("take-screenshot", "Screenshot the viewport.", TakeScreenshot, Flags.ScreenshotOutput, session, Flags.Out, Flags.ScreenshotInline, Flags.AllowLarge),
        };
    }

    public static Task<int> Dispatch(string verb, WebCommandContext ctx)
        => CommandRegistry.Find("web", verb) is CommandSpec<WebCommandContext> spec
            ? spec.Handler(ctx)
            : Task.FromResult(JsonOutput.Error("unknown_verb", $"Unknown verb 'web {verb}'."));

    // ===== Session lifecycle =====

    public static async Task<int> StartSession(WebCommandContext ctx)
    {
        await Task.CompletedTask;
        var browser = ctx.Opt("browser") ?? "chrome";
        var headless = ctx.Options.ContainsKey("headless");
        var width = ctx.Opt("width") is { } w ? int.Parse(w) : 1920;
        var height = ctx.Opt("height") is { } h ? int.Parse(h) : 1080;
        var remoteUrl = ctx.Opt("remote-url");

        var (manager, _) = ctx.BuildEngine();
        var localId = manager.StartSession(browser, headless, width, height, remoteUrl);
        var realId = ((RemoteWebDriver)manager.GetDriver(localId)).SessionId.ToString();
        var serverUrl = manager.GetServerUrl(localId);
        var driverPid = manager.GetDriverServerPid(localId);

        try
        {
            ctx.Registry.Upsert(new SessionRecord
            {
                LogicalName = ctx.SessionName,
                SessionId = realId,
                DriverType = "Selenium",
                ServerUrl = serverUrl,
                LastActivityUtc = DateTime.UtcNow,
                Caps = WebDriverSessionManager.BuildCapsJson(browser, driverPid),
            }, rejectDuplicate: true);
        }
        catch
        {
            // Duplicate name (or store failure): don't leave an unreachable browser + driver behind.
            manager.CloseSession(localId);
            WebDriverSessionManager.StopDriverServer(driverPid);
            throw;
        }

        // driverServer: "local" = a detached driver process this CLI started (stopped by close-session);
        // "remote" = the --remote-url server, which is yours to run.
        return JsonOutput.Success(new { sessionId = realId, browser, serverUrl, driverServer = driverPid is null ? "remote" : "local" });
    }

    public static async Task<int> CloseSession(WebCommandContext ctx)
    {
        await Task.CompletedTask;
        var (manager, _) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var driverPid = WebDriverSessionManager.ReadDriverPid(ctx.Registry.TryGet(ctx.SessionName)?.Caps);
        manager.CloseSession(realId);
        var driverStopped = WebDriverSessionManager.StopDriverServer(driverPid);
        ctx.Registry.Remove(ctx.SessionName);
        return JsonOutput.Success(new { success = true, sessionId = realId, driverStopped });
    }

    public static async Task<int> ListSessions(WebCommandContext ctx)
    {
        await Task.CompletedTask;
        var keepAlive = TimeSpan.FromMinutes(10);
        var now = DateTime.UtcNow;
        var live = new List<string>();

        foreach (var kv in ctx.Registry.ReadAll())
        {
            if (now - kv.Value.LastActivityUtc > keepAlive)
            {
                // A forgotten record can never be re-attached by name: stop its detached driver so it can't leak.
                WebDriverSessionManager.StopDriverServer(WebDriverSessionManager.ReadDriverPid(kv.Value.Caps));
                ctx.Registry.Remove(kv.Key);
            }
            else
            {
                live.Add(kv.Value.SessionId);
            }
        }

        return JsonOutput.Success(new { sessions = live, count = live.Count });
    }

    // ===== Navigation =====

    public static async Task<int> Navigate(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var result = await service.NavigateAsync(realId, ctx.RequireOpt("url"));
        return JsonOutput.Success(result);
    }

    public static async Task<int> Back(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return JsonOutput.Success(await service.GoBackAsync(realId));
    }

    public static async Task<int> Forward(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return JsonOutput.Success(await service.GoForwardAsync(realId));
    }

    public static async Task<int> Refresh(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return JsonOutput.Success(await service.RefreshAsync(realId));
    }

    // ===== Page information =====

    public static async Task<int> GetTitle(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var title = await service.GetTitleAsync(realId);
        return JsonOutput.Success(new { title });
    }

    public static async Task<int> GetUrl(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var url = await service.GetUrlAsync(realId);
        return JsonOutput.Success(new { url });
    }

    public static async Task<int> GetPageSource(WebCommandContext ctx)
    {
        ContextGuard.Require(ctx.Options.ContainsKey("allow-large"), "get-page-source",
            "Use snapshot + find, or locator --ref, instead");
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var pageSource = await service.GetPageSourceAsync(realId);
        return JsonOutput.Success(new { pageSource });
    }

    /// <summary>
    /// `bellatrix web snapshot` (alias `get-view-snapshot`). Captures the page as "lines v1", saves the
    /// `.lines.txt` + `.records.json` pair (always the whole page) and returns the compact reference.
    /// `--inline` adds the lines to the reply; `--grep`/`--interactive-only` add the matching lines (`--max`).
    /// </summary>
    public static async Task<int> Snapshot(WebCommandContext ctx)
    {
        var max = PositiveInt("max", ctx.Opt("max"), 10);
        var keep = PositiveInt("keep", ctx.Opt("keep"), WebSnapshotStore.DefaultKeep);
        int? maxLines = ctx.Opt("max-lines") is { } cap ? PositiveInt("max-lines", cap, 0) : null;
        var inline = ctx.Options.ContainsKey("inline");
        if (inline)
        {
            ContextGuard.Require(ctx.Options.ContainsKey("allow-large"), "snapshot --inline",
                "Run snapshot without --inline and query it with find or locator --ref");
        }

        var grep = ctx.Opt("grep");
        var interactiveOnly = ctx.Options.ContainsKey("interactive-only");

        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var records = await service.CaptureSnapshotRecordsAsync(realId);
        var (reference, result) = new WebSnapshotStore().Save(
            realId, records, maxLines, keep, await service.GetUrlAsync(realId), ctx.Options.ContainsKey("include-brittle"));

        if (inline)
        {
            return JsonOutput.SuccessReadable(new
            {
                path = reference.Path,
                lines = result.Lines,
                lineCount = reference.LineCount,
                totalLines = reference.TotalLines,
                approxTokens = reference.ApproxTokens,
                truncated = reference.Truncated,
            });
        }

        if (grep is null && !interactiveOnly)
        {
            return JsonOutput.SuccessReadable(reference);
        }

        var mode = grep is not null ? SnapshotLinesQueryMode.Grep : SnapshotLinesQueryMode.Interactive;
        var matches = SnapshotLinesQuery.Run(result.Entries, mode, grep, max);
        return JsonOutput.SuccessReadable(new
        {
            path = reference.Path,
            sessionId = reference.SessionId,
            lineCount = reference.LineCount,
            totalLines = reference.TotalLines,
            approxTokens = reference.ApproxTokens,
            truncated = reference.Truncated,
            summary = reference.Summary,
            matches = new
            {
                lines = matches.Lines,
                count = matches.Count,
                total = matches.Total,
                truncated = matches.Truncated,
                query = new { mode = QueryModeName(mode), value = grep },
            },
        });
    }

    /// <summary>
    /// `bellatrix web find` (alias `query-snapshot`). Filters by `--data-testid`/`--id`/`--role`/`--name`/
    /// `--text` (also `--grep`/`--interactive-only`) and returns matching lines, at most `--max`. Queries a saved
    /// snapshot when `--snapshot <path>` is given (driver-free); otherwise captures the live page and SAVES it like
    /// `snapshot` does, so every ref the reply prints can be resolved later; the reply names the saved file.
    /// </summary>
    public static async Task<int> Find(WebCommandContext ctx)
    {
        var max = PositiveInt("max", ctx.Opt("max"), 10);
        var keep = PositiveInt("keep", ctx.Opt("keep"), WebSnapshotStore.DefaultKeep);

        SnapshotLinesQueryMode mode;
        string? value = null;
        if (ctx.Options.ContainsKey("interactive-only")) { mode = SnapshotLinesQueryMode.Interactive; }
        else if (ctx.Opt("grep") is { } g) { mode = SnapshotLinesQueryMode.Grep; value = g; }
        else if (ctx.Opt("text") is { } t) { mode = SnapshotLinesQueryMode.Text; value = t; }
        else if (ctx.Opt("data-testid") is { } d) { mode = SnapshotLinesQueryMode.DataTestid; value = d; }
        else if (ctx.Opt("id") is { } i) { mode = SnapshotLinesQueryMode.Id; value = i; }
        else if (ctx.Opt("role") is { } r) { mode = SnapshotLinesQueryMode.Role; value = r; }
        else if (ctx.Opt("name") is { } n) { mode = SnapshotLinesQueryMode.Name; value = n; }
        else
        {
            throw new CliException("usage",
                "Provide one of --data-testid, --id, --role, --name, --text, --grep, or --interactive-only.");
        }

        IReadOnlyList<SnapshotLinesEntry> entries;
        string snapshotPath;
        if (ctx.Opt("snapshot") is { } path)
        {
            var store = new WebSnapshotStore();
            if (!File.Exists(WebSnapshotStore.RecordsPathOf(path)))
            {
                throw new CliException("snapshot_not_found", $"No web snapshot at '{path}'. Take one with: bellatrix web snapshot --session <name>");
            }

            var saved = store.LoadSnapshot(path); // refs depend on the option the pair was formatted with
            entries = WebSnapshotStore.Format(saved.Records, includeBrittle: saved.IncludeBrittle).Entries;
            snapshotPath = WebSnapshotStore.LinesPathOf(path);
        }
        else
        {
            var (manager, service) = ctx.BuildEngine();
            var realId = ctx.MountSession(manager);
            var records = await service.CaptureSnapshotRecordsAsync(realId);
            var (reference, result) = new WebSnapshotStore().Save(
                realId, records, keep: keep, url: await service.GetUrlAsync(realId), includeBrittle: ctx.Options.ContainsKey("include-brittle"));
            entries = result.Entries;
            snapshotPath = reference.Path;
        }

        var matches = SnapshotLinesQuery.Run(entries, mode, value, max);
        return JsonOutput.SuccessReadable(new
        {
            lines = matches.Lines,
            count = matches.Count,
            total = matches.Total,
            truncated = matches.Truncated,
            query = new { mode = QueryModeName(mode), value },
            snapshot = snapshotPath,
        });
    }

    /// <summary>
    /// <c>bellatrix web locator --ref nK</c>: builds up to three locator candidates for one line of a saved snapshot and
    /// keeps those that pass every check on the live page (unique, on target, non-volatile, non-positional, no state).
    /// Needs the session's browser; a page that moved on since the snapshot is <c>snapshot_stale</c>.
    /// </summary>
    public static async Task<int> Locator(WebCommandContext ctx)
    {
        var refText = ctx.RequireOpt("ref");
        var match = System.Text.RegularExpressions.Regex.Match(refText, @"^[nN](\d+)$");
        if (!match.Success)
        {
            throw new CliException("usage", $"--ref must be a ref printed by snapshot or find, like n17 (got '{refText}').");
        }

        var number = int.Parse(match.Groups[1].Value);
        var allowBrittle = ctx.Options.ContainsKey("allow-brittle");

        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var store = new WebSnapshotStore();
        var path = ctx.Opt("snapshot") ?? store.Newest(realId)
            ?? throw new CliException("snapshot_not_found", $"No snapshot of session '{ctx.SessionName}' yet. Take one with: bellatrix web snapshot --session {ctx.SessionName}");
        if (!File.Exists(WebSnapshotStore.RecordsPathOf(path)))
        {
            throw new CliException("snapshot_not_found", $"No web snapshot at '{path}'. Take one with: bellatrix web snapshot --session {ctx.SessionName}");
        }

        var snapshot = store.LoadSnapshot(path);
        var target = snapshot.Records.FirstOrDefault(r => r.Ref == number)
            ?? throw new CliException("ref_not_found", $"The snapshot has no line n{number}. Refs belong to one snapshot; list lines with: bellatrix web find --snapshot <path> ...");

        var currentUrl = await service.GetUrlAsync(realId);
        if (snapshot.Url is not null && !SameUrl(snapshot.Url, currentUrl))
        {
            throw new CliException("snapshot_stale", $"The page is now {currentUrl} but the snapshot was taken at {snapshot.Url}. Take a new snapshot and use its refs.");
        }

        var result = LocatorResolver.Resolve(target, snapshot.Records, allowBrittle, service.CreateLocatorProbe(realId));
        var reply = new Dictionary<string, object>
        {
            ["ref"] = "n" + number,
            ["domain"] = "web",
            ["candidates"] = result.Candidates.Select(c =>
            {
                var item = new Dictionary<string, object> { ["kind"] = c.Candidate.Kind, ["value"] = c.Candidate.Value };
                if (c.ShadowPath.Count > 0)
                {
                    item["shadowPath"] = c.ShadowPath;
                }

                item["stability"] = c.Candidate.Stability;
                item["signal"] = c.Candidate.Signal;
                item["checks"] = new
                {
                    unique = true,
                    matches = c.Matches,
                    onTarget = true,
                    nonVolatile = c.Static.NonVolatile,
                    nonPositional = c.Static.NonPositional,
                    noState = c.Static.NoState,
                };
                return item;
            }).ToArray(),
            ["lacked"] = result.Lacked,
            ["rejected"] = result.Rejected,
        };
        if (!string.IsNullOrEmpty(result.Note))
        {
            reply["note"] = result.Note;
        }

        return JsonOutput.SuccessReadable(reply);
    }

    // The printed name of a query mode (lowercase, as the flag is spelled).
    private static string QueryModeName(SnapshotLinesQueryMode mode) => mode switch
    {
        SnapshotLinesQueryMode.Interactive => "interactive-only",
        SnapshotLinesQueryMode.DataTestid => "data-testid",
        _ => mode.ToString().ToLowerInvariant(),
    };

    // The page URL without its fragment (a #anchor does not make a snapshot stale).
    private static bool SameUrl(string a, string b)
        => Uri.TryCreate(a, UriKind.Absolute, out var ua) && Uri.TryCreate(b, UriKind.Absolute, out var ub)
            ? ua.GetLeftPart(UriPartial.Query) == ub.GetLeftPart(UriPartial.Query)
            : a.Split('#')[0] == b.Split('#')[0];

    internal static int PositiveInt(string flag, string? raw, int @default)
        => raw is null
            ? @default
            : int.TryParse(raw, out var n) && n > 0
                ? n
                : throw new CliException("usage", $"--{flag} must be a positive whole number, got '{raw}'.");

    // ===== Element interaction & inspection =====

    public static async Task<int> Click(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.ClickElementAsync(realId, ctx.Locator(), ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> TypeText(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.TypeTextAsync(realId, ctx.Locator(), ctx.RequireOpt("text"), ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> Clear(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.ClearElementAsync(realId, ctx.Locator(), ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> Select(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.SelectOptionAsync(realId, ctx.Locator(), ctx.RequireOpt("value"), ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> GetText(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var text = await service.GetElementTextAsync(realId, ctx.Locator(), ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { text });
    }

    public static async Task<int> GetAttribute(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var attribute = ctx.RequireOpt("attribute");
        var value = await service.GetElementAttributeAsync(realId, ctx.Locator(), attribute, ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { attribute, value });
    }

    public static async Task<int> IsVisible(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var visible = await service.IsElementVisibleAsync(realId, ctx.Locator(), ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { visible });
    }

    public static async Task<int> IsEnabled(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var enabled = await service.IsElementEnabledAsync(realId, ctx.Locator(), ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(new { enabled });
    }

    // ===== Waits, JS, screenshot =====

    public static async Task<int> WaitForElement(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var timeoutMs = ctx.Opt("timeout-ms") is { } t ? int.Parse(t) : 30000;
        var result = await service.WaitForElementAsync(realId, ctx.Locator(), timeoutMs, ctx.Strategy, ctx.ShadowPath);
        return JsonOutput.Success(result);
    }

    public static async Task<int> WaitForPageReady(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return JsonOutput.Success(await service.WaitForPageReadyAsync(realId));
    }

    public static async Task<int> ExecuteJs(WebCommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var result = await service.ExecuteJavaScriptAsync(realId, ctx.RequireOpt("script"));
        ContextGuard.RequireSmallResult(ctx.Options.ContainsKey("allow-large"), result);
        return JsonOutput.Success(new { result });
    }

    public static async Task<int> TakeScreenshot(WebCommandContext ctx)
    {
        if (ctx.Options.ContainsKey("inline"))
        {
            ContextGuard.Require(ctx.Options.ContainsKey("allow-large"), "take-screenshot --inline", "Save the PNG with take-screenshot --out <file>");
        }

        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var screenshot = await service.TakeScreenshotAsync(realId);

        if (ctx.Options.ContainsKey("inline"))
        {
            return JsonOutput.Success(new { screenshot });
        }

        var shot = new ScreenshotStore().Save(realId, screenshot, ctx.Opt("out"));
        return JsonOutput.Success(new { path = shot.Path, width = shot.Width, height = shot.Height });
    }
}

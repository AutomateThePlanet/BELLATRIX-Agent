using Bellatrix.Cli.Output;
using Bellatrix.Execution;
using Bellatrix.Execution.SessionMounting;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using OpenQA.Selenium.Appium;

namespace Bellatrix.Cli.Commands;

/// <summary>
/// Thin verb handlers: shape arguments → call the shared engine → print the JSON contract. No model,
/// no credentials. Session-bearing verbs mount the selected session by id
/// before acting; session creation persists the real W3C session id to the registry.
/// </summary>
internal static class DesktopCommands
{
    /// <summary>The desktop verb surface (WinAppDriver/NovaWindows): routing, help and drift tests read this.</summary>
    public static readonly IReadOnlyList<CommandSpec<CommandContext>> Specs = BuildSpecs();

    private static CommandSpec<CommandContext>[] BuildSpecs()
    {
        var session = Flags.Session;
        var locator = Flags.DesktopLocator;
        CommandSpec<CommandContext> Verb(string name, string summary, Func<CommandContext, Task<int>> handler, string output, params object[] flags)
            => new("desktop", name, summary, handler) { Flags = Flags.Of(flags), Output = output };

        return new[]
        {
            Verb("start-session", "Launch a configured app (or --app-path) on the driver and persist the session.", StartSession,
                "{sessionId, appName, appPath, driverType}", session,
                Flags.Value("app", "<name>", "A configured app name (see list-apps). Default: the default configured app."),
                Flags.Value("app-path", "<path|AUMID>", "Ad-hoc app path or AppUserModelId instead of a configured app.")),
            Verb("list-apps", "List the configured apps (McpSettings__Apps__N__Name/Path).", ListApps,
                "{apps[{name, path, workingDirectory, arguments, isDefault}], count}"),
            Verb("attach-window", "Attach a new session to an already-running top-level window by title.", AttachWindow,
                "{sessionId, windowTitle, driverType}", session,
                Flags.Value("window-title", "<title>", "Exact window title to attach to.", required: true)),
            Verb("reattach-session", "Re-point an existing session at another window (e.g. the main window after a splash screen). A session already on that window is left as it is.", ReattachSession,
                "{success, sessionId, windowTitle, driverType, reattached}", session,
                Flags.Value("window-title", "<title>", "Exact window title to attach to.", required: true)),
            Verb("close-session", "Close the app session and forget it. WinAppDriver also closes the window the session is on: a dialog attached with attach-window, or the main window of the launched app (which ends the app).", CloseSession, "{success, sessionId}", session),
            Verb("list-sessions", "List the live desktop sessions (stale rows of this domain are pruned).", ListSessions, "{sessions[], count}"),
            Verb("get-title", "Get the current window title.", GetTitle, "{title}", session),
            Verb("maximize", "Maximize the current window.", Maximize, "{success}", session),
            Verb("get-page-source", "Return the raw UIA page source XML (guarded: needs --allow-large; prefer snapshot + find).", GetPageSource, "{pageSource}", session, Flags.AllowLarge),
            Verb("snapshot", "Capture the UI tree as lines (one per element) to a file pair and return only a compact reference.", Snapshot, Flags.DesktopSnapshotOutput,
                session, Flags.DesktopSnapshotCapture) with { Aliases = new[] { "get-view-snapshot" } },
            Verb("find", "Query a saved snapshot (--snapshot) or the live window (which is saved too) for a handful of matching lines.", Find, Flags.DesktopFindOutput,
                session, Flags.DesktopSnapshotFileFlag,
                Flags.Value("name", "<name>", "Lines whose Name contains the value."),
                Flags.Value("automation-id", "<id>", "Lines whose (non-generated) AutomationId contains the value."),
                Flags.Value("control-type", "<type>", "Lines whose ControlType equals the value, ignoring case (e.g. Button)."),
                Flags.DesktopFindText, Flags.DesktopFindGrep, Flags.DesktopFindInteractive, Flags.WebMax, Flags.WebKeep, Flags.DesktopIncludeBrittle) with { Aliases = new[] { "query-snapshot" } },
            Verb("locator", "Build up to 3 ranked XPath candidates for one snapshot ref and validate each live in the window.", Locator, Flags.DesktopLocatorOutput,
                session, Flags.WebLocatorRef, Flags.WebLocatorSnapshot, Flags.DesktopAllowBrittle),
            Verb("take-screenshot", "Screenshot the current window, or one element with --locator.", TakeScreenshot, Flags.ScreenshotOutput, session, Flags.Out, Flags.ScreenshotInline, Flags.AllowLarge, Flags.DesktopScreenshotLocator),
            Verb("click", "Click an element.", Click, "{success}", session, locator),
            Verb("type-text", "Type text into an element.", TypeText, "{success}", session, locator,
                Flags.Value("text", "<text>", "Text to type.", required: true)),
            Verb("clear", "Clear an element's text.", Clear, "{success}", session, locator),
            Verb("get-text", "Get an element's text.", GetText, "{text}", session, locator),
            Verb("get-attribute", "Get an element attribute.", GetAttribute, "{attribute, value}", session, locator,
                Flags.Value("attribute", "<name>", "Attribute name (e.g. Name, AutomationId, IsOffscreen).", required: true)),
            Verb("is-visible", "Whether an element is displayed.", IsVisible, "{visible}", session, locator),
            Verb("is-enabled", "Whether an element is enabled.", IsEnabled, "{enabled}", session, locator),
            Verb("double-click", "Double-click an element (live execution only: BELLATRIX desktop components have no DoubleClick).", DoubleClick, "{success}", session, locator),
            Verb("right-click", "Right-click an element (live execution only: BELLATRIX desktop components have no RightClick).", RightClick, "{success}", session, locator),
            Verb("check", "Check a check box or toggle button; nothing is clicked when it is already checked.", Check, "{success, checked, changed}", session, locator),
            Verb("uncheck", "Uncheck a check box or toggle button; nothing is clicked when it is already unchecked.", Uncheck, "{success, checked, changed}", session, locator),
            Verb("select", "Select the item with the exact Name in a combo box or list box (a combo box is expanded first).", Select, "{success, selected, verified}", session, locator, Flags.DesktopSelectText),
            Verb("wait-visible", "Wait until the element exists and is displayed. Exit 1 with wait_timeout {condition, timeoutMs} when it does not.", WaitVisible, "{success, condition, waitedMs}", session, locator, Flags.DesktopTimeoutMs),
            Verb("wait-enabled", "Wait until the element exists and is enabled. Exit 1 with wait_timeout {condition, timeoutMs} when it does not.", WaitEnabled, "{success, condition, waitedMs}", session, locator, Flags.DesktopTimeoutMs),
            Verb("wait-gone", "Wait until the element does not exist or is not displayed. Exit 1 with wait_timeout {condition, timeoutMs} when it does not.", WaitGone, "{success, condition, waitedMs}", session, locator, Flags.DesktopTimeoutMs),
            new("desktop", "scaffold", "Former name of bellatrix init (desktop only).", ScaffoldCommand.Run)
            {
                Flags = CommandRegistry.InitFlags, Output = "same as init", DeprecatedUse = "bellatrix init",
            },
        };
    }

    // ===== Session lifecycle =====

    public static async Task<int> StartSession(CommandContext ctx)
    {
        await Task.CompletedTask;
        var appName = ctx.Opt("app");
        var appPath = ctx.Opt("app-path");

        DesktopAppDefinition app;
        if (!string.IsNullOrWhiteSpace(appPath))
        {
            if (!string.IsNullOrWhiteSpace(appName))
            {
                throw new CliException("usage", "Provide either --app or --app-path, not both.");
            }

            app = new DesktopAppDefinition { Name = "ad-hoc", Path = appPath };
        }
        else
        {
            app = ctx.Settings.ResolveApp(appName)
                ?? throw new CliException("usage",
                    "No app specified and none configured. Provide --app-path, or configure McpSettings__Apps__0__Path.");
        }

        var (manager, _) = ctx.BuildEngine();
        var localId = manager.StartSession(app, ctx.Settings.DriverType, null, ctx.Settings.ServerUrl, ctx.Settings);
        var driver = manager.GetDriver(localId);
        var realId = driver.SessionId.ToString();

        ctx.Registry.Upsert(new SessionRecord
        {
            LogicalName = ctx.SessionName,
            SessionId = realId,
            DriverType = ctx.Settings.DriverType,
            ServerUrl = ctx.Settings.ServerUrl,
            LastActivityUtc = DateTime.UtcNow,
            LastWindowTitle = SafeTitle(driver),
            // Cache the capabilities a later invocation replays when mounting by id. The
            // platform/automation pair is what desktop attach needs; server-negotiated caps capture is
            // a live-validation refinement.
            Caps = CapsJson(ctx.Settings.DriverType),
        }, rejectDuplicate: true);

        return JsonOutput.Success(new
        {
            sessionId = realId,
            appName = app.Name,
            appPath = app.Path,
            driverType = ctx.Settings.DriverType,
        });
    }

    public static async Task<int> ListApps(CommandContext ctx)
    {
        await Task.CompletedTask;
        var apps = ctx.Settings.Apps.Select(a => new
        {
            name = a.Name,
            path = a.Path,
            workingDirectory = a.WorkingDirectory,
            arguments = a.Arguments,
            isDefault = a.IsDefault,
        }).ToList();

        return JsonOutput.Success(new { apps, count = apps.Count });
    }

    public static async Task<int> AttachWindow(CommandContext ctx)
    {
        await Task.CompletedTask;
        var windowTitle = ctx.RequireOpt("window-title");
        var (manager, _) = ctx.BuildEngine();
        var localId = manager.AttachToWindow(windowTitle, ctx.Settings.DriverType, null, ctx.Settings.ServerUrl, ctx.Settings);
        var realId = manager.GetDriver(localId).SessionId.ToString();

        ctx.Registry.Upsert(new SessionRecord
        {
            LogicalName = ctx.SessionName,
            SessionId = realId,
            DriverType = ctx.Settings.DriverType,
            ServerUrl = ctx.Settings.ServerUrl,
            LastActivityUtc = DateTime.UtcNow,
            LastWindowTitle = windowTitle,
        }, rejectDuplicate: true);

        return JsonOutput.Success(new { sessionId = realId, windowTitle, driverType = ctx.Settings.DriverType });
    }

    public static async Task<int> ReattachSession(CommandContext ctx)
    {
        await Task.CompletedTask;
        var windowTitle = ctx.RequireOpt("window-title");
        var (manager, _) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);

        // Splash recovery within a live session: re-derive the window (creates a fresh server session). When the session is already
        // on that window nothing is created or ended (ending it would close the window on WinAppDriver): same session id, reattached=false.
        var reattached = manager.ReattachSession(realId, windowTitle, ctx.Settings.DriverType, ctx.Settings.ServerUrl, ctx.Settings);
        var newId = manager.GetDriver(realId).SessionId.ToString();

        var record = ctx.Registry.TryGet(ctx.SessionName)!;
        record.SessionId = newId;
        if (reattached)
        {
            record.LastWindowTitle = windowTitle;
        }

        record.LastActivityUtc = DateTime.UtcNow;
        ctx.Registry.Upsert(record);

        return JsonOutput.Success(new { success = true, sessionId = newId, windowTitle, driverType = ctx.Settings.DriverType, reattached });
    }

    public static async Task<int> CloseSession(CommandContext ctx)
    {
        await Task.CompletedTask;
        var (manager, _) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        manager.CloseSession(realId); // DELETE /session/{id}
        ctx.Registry.Remove(ctx.SessionName);
        return JsonOutput.Success(new { success = true, sessionId = realId });
    }

    public static async Task<int> ListSessions(CommandContext ctx)
    {
        await Task.CompletedTask;
        var keepAlive = TimeSpan.FromMinutes(ctx.Settings.NewCommandTimeoutMinutes ?? 10);
        var now = DateTime.UtcNow;
        var live = new List<string>();

        foreach (var kv in ctx.Registry.ReadAll())
        {
            if (now - kv.Value.LastActivityUtc > keepAlive)
            {
                ctx.Registry.Remove(kv.Key); // idle prune without a daemon, time-based
            }
            else
            {
                live.Add(kv.Value.SessionId);
            }
        }

        return JsonOutput.Success(new { sessions = live, count = live.Count });
    }

    // ===== Window info =====

    public static async Task<int> GetTitle(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var title = await service.GetWindowTitleAsync(realId);
        return JsonOutput.Success(new { title });
    }

    public static async Task<int> Maximize(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.MaximizeWindowAsync(realId);
        return JsonOutput.Success(new { success = true });
    }

    // ===== View information =====

    public static async Task<int> GetPageSource(CommandContext ctx)
    {
        ContextGuard.Require(ctx.Options.ContainsKey("allow-large"), "get-page-source", "Use snapshot + find instead");
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var pageSource = await service.GetPageSourceAsync(realId);
        return JsonOutput.Success(new { pageSource });
    }

    /// <summary>
    /// `bellatrix desktop snapshot` (alias `get-view-snapshot`). Captures the window as "lines v1", saves the
    /// `.lines.txt` + `.records.json` pair (always the whole window) and returns the compact reference.
    /// `--inline` adds the lines to the reply; `--grep`/`--interactive-only` add the matching lines (`--max`).
    /// </summary>
    public static async Task<int> Snapshot(CommandContext ctx)
    {
        var max = WebCommands.PositiveInt("max", ctx.Opt("max"), 10);
        var keep = WebCommands.PositiveInt("keep", ctx.Opt("keep"), DesktopSnapshotStore.DefaultKeep);
        int? maxLines = ctx.Opt("max-lines") is { } cap ? WebCommands.PositiveInt("max-lines", cap, 0) : null;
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
        var (reference, result) = new DesktopSnapshotStore().Save(
            realId, records, maxLines, keep, SafeTitle(manager.GetDriver(realId)), ctx.Options.ContainsKey("include-brittle"));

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
    /// `bellatrix desktop find` (alias `query-snapshot`). Filters by `--name`/`--automation-id`/`--control-type`/
    /// `--text` (also `--grep`/`--interactive-only`) and returns matching lines, at most `--max`. Queries a saved
    /// snapshot when `--snapshot <path>` is given (driver-free); otherwise captures the live window and SAVES it like
    /// `snapshot` does, so every ref the reply prints can be resolved later; the reply names the saved file.
    /// </summary>
    public static async Task<int> Find(CommandContext ctx)
    {
        var max = WebCommands.PositiveInt("max", ctx.Opt("max"), 10);
        var keep = WebCommands.PositiveInt("keep", ctx.Opt("keep"), DesktopSnapshotStore.DefaultKeep);

        SnapshotLinesQueryMode mode;
        string? value = null;
        if (ctx.Options.ContainsKey("interactive-only")) { mode = SnapshotLinesQueryMode.Interactive; }
        else if (ctx.Opt("grep") is { } g) { mode = SnapshotLinesQueryMode.Grep; value = g; }
        else if (ctx.Opt("text") is { } t) { mode = SnapshotLinesQueryMode.Text; value = t; }
        else if (ctx.Opt("name") is { } n) { mode = SnapshotLinesQueryMode.Name; value = n; }
        else if (ctx.Opt("automation-id") is { } a) { mode = SnapshotLinesQueryMode.AutomationId; value = a; }
        else if (ctx.Opt("control-type") is { } c) { mode = SnapshotLinesQueryMode.ControlType; value = c; }
        else
        {
            throw new CliException("usage",
                "Provide one of --name, --automation-id, --control-type, --text, --grep, or --interactive-only.");
        }

        IReadOnlyList<SnapshotLinesEntry> entries;
        string snapshotPath;
        if (ctx.Opt("snapshot") is { } path)
        {
            var saved = LoadSaved(new DesktopSnapshotStore(), path, ctx.SessionName); // refs depend on the option the pair was formatted with
            entries = DesktopSnapshotStore.Format(saved.Records, includeBrittle: saved.IncludeBrittle).Entries;
            snapshotPath = DesktopSnapshotStore.LinesPathOf(path);
        }
        else
        {
            var (manager, service) = ctx.BuildEngine();
            var realId = ctx.MountSession(manager);
            var records = await service.CaptureSnapshotRecordsAsync(realId);
            var (reference, result) = new DesktopSnapshotStore().Save(
                realId, records, keep: keep, window: SafeTitle(manager.GetDriver(realId)), includeBrittle: ctx.Options.ContainsKey("include-brittle"));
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
    /// <c>bellatrix desktop locator --ref nK</c>: builds up to three XPath candidates for one line of a saved snapshot and
    /// keeps those that pass every check on the live window (unique, on target, non-volatile, non-positional, no state).
    /// Needs the session's window; a window whose title changed since the snapshot is <c>snapshot_stale</c>.
    /// </summary>
    public static async Task<int> Locator(CommandContext ctx)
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
        var store = new DesktopSnapshotStore();
        var path = ctx.Opt("snapshot") ?? store.Newest(realId)
            ?? throw new CliException("snapshot_not_found", $"No snapshot of session '{ctx.SessionName}' yet. Take one with: bellatrix desktop snapshot --session {ctx.SessionName}");

        var snapshot = LoadSaved(store, path, ctx.SessionName);
        var target = snapshot.Records.FirstOrDefault(r => r.Ref == number)
            ?? throw new CliException("ref_not_found", $"The snapshot has no line n{number}. Refs belong to one snapshot; list lines with: bellatrix desktop find --snapshot <path> ...");

        var currentTitle = SafeTitle(manager.GetDriver(realId));
        if (snapshot.Window is not null && currentTitle is not null && !string.Equals(snapshot.Window, currentTitle, StringComparison.Ordinal))
        {
            throw new CliException("snapshot_stale", $"The window is now '{currentTitle}' but the snapshot was taken at '{snapshot.Window}'. Take a new snapshot and use its refs.");
        }

        var result = DesktopLocatorResolver.Resolve(target, snapshot.Records, allowBrittle, service.CreateLocatorProbe(realId));
        return JsonOutput.SuccessReadable(LocatorReply.Build("desktop", number, result));
    }

    // Loads a saved pair or fails with snapshot_not_found (a missing file, an old JSON snapshot, a web pair).
    internal static DesktopSnapshot LoadSaved(DesktopSnapshotStore store, string path, string sessionName)
    {
        try
        {
            if (!File.Exists(DesktopSnapshotStore.RecordsPathOf(path)))
            {
                throw new CliException("snapshot_not_found", $"No desktop snapshot at '{path}'. Take one with: bellatrix desktop snapshot --session {sessionName}");
            }

            return store.LoadSnapshot(path);
        }
        catch (InvalidDataException)
        {
            throw new CliException("snapshot_not_found",
                $"'{path}' is not a desktop lines snapshot (snapshots saved as .json by older versions cannot be queried). Take a new one with: bellatrix desktop snapshot --session {sessionName}");
        }
    }

    // The printed name of a query mode (lowercase, as the flag is spelled).
    private static string QueryModeName(SnapshotLinesQueryMode mode) => mode switch
    {
        SnapshotLinesQueryMode.Interactive => "interactive-only",
        SnapshotLinesQueryMode.AutomationId => "automation-id",
        SnapshotLinesQueryMode.ControlType => "control-type",
        _ => mode.ToString().ToLowerInvariant(),
    };

    public static async Task<int> TakeScreenshot(CommandContext ctx)
    {
        if (ctx.Options.ContainsKey("inline"))
        {
            ContextGuard.Require(ctx.Options.ContainsKey("allow-large"), "take-screenshot --inline", "Save the PNG with take-screenshot --out <file>");
        }

        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var element = ctx.Opt("locator") ?? ctx.Opt("xpath");
        var screenshot = element is null
            ? await service.TakeScreenshotAsync(realId)
            : await service.TakeElementScreenshotAsync(realId, element);

        if (ctx.Options.ContainsKey("inline"))
        {
            return JsonOutput.Success(new { screenshot });
        }

        var shot = new ScreenshotStore().Save(realId, screenshot, ctx.Opt("out"));
        return JsonOutput.Success(new { path = shot.Path, width = shot.Width, height = shot.Height });
    }

    // ===== Element interaction & inspection =====

    public static async Task<int> Click(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.ClickElementAsync(realId, ctx.Locator());
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> DoubleClick(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.DoubleClickElementAsync(realId, ctx.Locator(), SessionDriverType(ctx));
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> RightClick(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.RightClickElementAsync(realId, ctx.Locator(), SessionDriverType(ctx));
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> Check(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return JsonOutput.Success(await service.SetCheckedAsync(realId, ctx.Locator(), true, SessionDriverType(ctx)));
    }

    public static async Task<int> Uncheck(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return JsonOutput.Success(await service.SetCheckedAsync(realId, ctx.Locator(), false, SessionDriverType(ctx)));
    }

    public static async Task<int> Select(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return JsonOutput.Success(await service.SelectItemAsync(realId, ctx.Locator(), ctx.RequireOpt("text")));
    }

    private const int DefaultWaitMs = 10_000;

    public static async Task<int> WaitVisible(CommandContext ctx)
    {
        var timeoutMs = WebCommands.PositiveInt("timeout-ms", ctx.Opt("timeout-ms"), DefaultWaitMs);
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return await Waited(service, realId, ctx.Locator(), "visible", timeoutMs);
    }

    public static async Task<int> WaitEnabled(CommandContext ctx)
    {
        var timeoutMs = WebCommands.PositiveInt("timeout-ms", ctx.Opt("timeout-ms"), DefaultWaitMs);
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return await Waited(service, realId, ctx.Locator(), "enabled", timeoutMs);
    }

    public static async Task<int> WaitGone(CommandContext ctx)
    {
        var timeoutMs = WebCommands.PositiveInt("timeout-ms", ctx.Opt("timeout-ms"), DefaultWaitMs);
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        return await Waited(service, realId, ctx.Locator(), "gone", timeoutMs);
    }

    private static async Task<int> Waited(DesktopService service, string sessionId, string xpath, string condition, int timeoutMs)
    {
        var waitedMs = await service.WaitForAsync(sessionId, xpath, condition, timeoutMs);
        return JsonOutput.Success(new { success = true, condition, waitedMs });
    }

    // The driver the session was created with (the registry row), else the configured one.
    private static string SessionDriverType(CommandContext ctx)
        => ctx.Registry.TryGet(ctx.SessionName)?.DriverType ?? ctx.Settings.DriverType;

    public static async Task<int> TypeText(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.TypeTextAsync(realId, ctx.Locator(), ctx.RequireOpt("text"));
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> Clear(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        await service.ClearElementAsync(realId, ctx.Locator());
        return JsonOutput.Success(new { success = true });
    }

    public static async Task<int> GetText(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var text = await service.GetElementTextAsync(realId, ctx.Locator());
        return JsonOutput.Success(new { text });
    }

    public static async Task<int> GetAttribute(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var attribute = ctx.RequireOpt("attribute");
        var value = await service.GetElementAttributeAsync(realId, ctx.Locator(), attribute);
        return JsonOutput.Success(new { attribute, value });
    }

    public static async Task<int> IsVisible(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var visible = await service.IsElementVisibleAsync(realId, ctx.Locator());
        return JsonOutput.Success(new { visible });
    }

    public static async Task<int> IsEnabled(CommandContext ctx)
    {
        var (manager, service) = ctx.BuildEngine();
        var realId = ctx.MountSession(manager);
        var enabled = await service.IsElementEnabledAsync(realId, ctx.Locator());
        return JsonOutput.Success(new { enabled });
    }

    private static string? SafeTitle(AppiumDriver driver)
    {
        try { return driver.Title; }
        catch { return null; }
    }

    /// <summary>
    /// The capabilities cached at session creation for replay on a later attach-by-id mount.
    /// Holds the deterministic platform/automation pair the desktop driver needs.
    /// </summary>
    private static string CapsJson(string driverType)
    {
        var automationName = driverType.Equals("NovaWindows", StringComparison.OrdinalIgnoreCase) ? "NovaWindows" : "Windows";
        return System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["platformName"] = "Windows",
            ["appium:automationName"] = automationName,
        });
    }
}

using System.Text;
using Bellatrix.Cli.Output;
using Bellatrix.Cli.Scaffolding;

namespace Bellatrix.Cli.Commands;

/// <summary>One option a command reads. <see cref="IsSwitch"/> flags take no value (presence = on).</summary>
internal sealed record FlagSpec(string Name, string Description)
{
    public string? Value { get; init; }

    public bool IsSwitch { get; init; }

    public bool Required { get; init; }

    /// <summary>A flag that may also be given as the bare word after the command (<c>bellatrix add-domain web</c>).</summary>
    public bool Positional { get; init; }

    public string? Default { get; init; }

    public IReadOnlyList<string>? Allowed { get; init; }

    /// <summary>Set on a legacy spelling that is still read (e.g. <c>--xpath</c> for <c>--locator</c>).</summary>
    public string? DeprecatedAliasOf { get; init; }
}

/// <summary>
/// One routed command: its domain (<c>null</c> = top-level), canonical name, aliases, the flags it reads and the
/// success JSON it prints. The router, <c>bellatrix help</c> and the drift tests all read these specs, so the verb
/// surface is declared exactly once.
/// </summary>
internal abstract record CommandSpec(string? Domain, string Name, string Summary)
{
    public IReadOnlyList<FlagSpec> Flags { get; init; } = Array.Empty<FlagSpec>();

    public IReadOnlyList<string> Aliases { get; init; } = Array.Empty<string>();

    public string Output { get; init; } = "";

    /// <summary>Set on a command kept only for compatibility: what to use instead.</summary>
    public string? DeprecatedUse { get; init; }

    /// <summary>The handler method's name (drift tests map it back to the source that reads the flags).</summary>
    public abstract string HandlerName { get; }

    public IEnumerable<string> RoutedNames => new[] { Name }.Concat(Aliases);
}

/// <summary>A <see cref="CommandSpec"/> bound to a handler over its domain's context type.</summary>
internal sealed record CommandSpec<TContext>(string? Domain, string Name, string Summary, Func<TContext, Task<int>> Handler)
    : CommandSpec(Domain, Name, Summary)
{
    public override string HandlerName => Handler.Method.Name;
}

/// <summary>Flag factories and the flag groups shared by several commands.</summary>
internal static class Flags
{
    public static FlagSpec Value(string name, string value, string description, bool required = false, string? @default = null, params string[] allowed)
        => new(name, description) { Value = value, Required = required, Default = @default, Allowed = allowed.Length > 0 ? allowed : null };

    public static FlagSpec Switch(string name, string description) => new(name, description) { IsSwitch = true };

    public static FlagSpec AliasOf(FlagSpec canonical, string name)
        => canonical with { Name = name, Required = false, Default = null, DeprecatedAliasOf = canonical.Name, Description = $"Legacy spelling of --{canonical.Name}." };

    /// <summary>Accepted by every command: output is always JSON; only <c>init</c> may prompt, and only in a terminal.</summary>
    public static readonly IReadOnlyList<FlagSpec> Global = new[]
    {
        Switch("json", "Accepted for compatibility; output is always JSON."),
        Switch("no-interaction", "Never prompt. Only init prompts (to confirm the detected test project), and only in a terminal."),
    };

    public static readonly FlagSpec Session = Value("session", "<name>",
        "Logical session name, persisted per domain in .bellatrix/sessions.db so later invocations reattach by id.", @default: "default");

    public static readonly FlagSpec Out = Value("out", "<file.png>",
        "Write the PNG to this file instead of .bellatrix/screenshots/.");

    public static readonly FlagSpec AllowLarge = Switch("allow-large",
        "Bypass the context guard: allow output that can fill an agent's context (whole page/tree, inline image, long script result). Humans only; an agent never passes it.");

    public static readonly FlagSpec ScreenshotInline = Switch("inline",
        "Return the base64 PNG inline instead of saving a file (guarded: needs --allow-large).");

    public const string ScreenshotOutput = "{path, width, height} (saved PNG, default .bellatrix/screenshots/) | --inline: {screenshot (base64 PNG)}";

    public const string SnapshotOutput = "{path, elementCount, summary} (saved file reference) | --inline: [nodes] | --grep/--interactive-only: {nodes[], count, query}";

    public const string FindOutput = "{nodes[], count, query{mode, value}}";

    public static readonly IReadOnlyList<FlagSpec> SnapshotCapture = new[]
    {
        Switch("inline", "Return the full node array instead of the saved-file reference (guarded: needs --allow-large)."),
        AllowLarge,
        Value("grep", "<regex>", "Return only nodes whose attributes match the regex (filtered in-process)."),
        Switch("interactive-only", "Return only interactive nodes (filtered in-process)."),
    };

    public static FlagSpec SnapshotFile(string domain) => Value("snapshot", "<path>",
        $"Query a saved snapshot file instead of the live session (no driver needed). From `bellatrix {domain} snapshot`.");

    // ----- web: "lines v1" (docs/snapshot-lines-v1.md); desktop and mobile keep the flags above -----

    public const string WebSnapshotOutput =
        "{path, sessionId, lineCount, totalLines, approxTokens, truncated, summary{interactive, topTags}} (.lines.txt + .records.json saved) "
        + "| --inline: {path, lines[], lineCount, totalLines, approxTokens, truncated} "
        + "| --grep/--interactive-only: the reference plus matches{lines[], count, total, truncated, query}";

    public const string WebFindOutput = "{lines[], count, total, truncated, query{mode, value}, snapshot (the saved .lines.txt; a live find saves one)}";

    public static readonly FlagSpec WebMax = Value("max", "<n>", "Most lines to return.", @default: "10");
    public static readonly FlagSpec WebIncludeBrittle = Switch("include-brittle",
        "Also print interactive elements whose only handle is a generated class, as ~class=<token> lines with refs (for `locator --allow-brittle`). Default: off.");

    public static readonly FlagSpec WebKeep = Value("keep", "<n>", "Snapshots kept per session; older .lines.txt/.records.json pairs are deleted on save.", @default: "20");

    public static readonly IReadOnlyList<FlagSpec> WebSnapshotCapture = new[]
    {
        Switch("inline", "Return the lines in the reply as well (guarded: needs --allow-large). The pair is saved too, so every printed ref stays resolvable."),
        AllowLarge,
        Value("grep", "<regex>", "Reply with only the lines whose printed fields match the regex (the full pair is still saved)."),
        Switch("interactive-only", "Reply with only the interactive lines (the full pair is still saved)."),
        WebMax,
        Value("max-lines", "<n>", "Cap the saved .lines.txt (and --inline) at n lines and set truncated; queries still see the whole page. Default: no cap."),
        WebKeep,
        WebIncludeBrittle,
    };

    public static readonly FlagSpec WebSnapshotFile = Value("snapshot", "<path>",
        "Query a saved snapshot (its .lines.txt or .records.json) instead of the live page (no driver needed). From `bellatrix web snapshot`.");

    public const string WebLocatorOutput =
        "{ref, domain, candidates[{kind: css|xpath, value, shadowPath[], stability: stable|brittle, signal, checks{unique, matches, onTarget, nonVolatile, nonPositional, noState}}] (at most 3, best first), lacked, rejected, note}";

    public static readonly FlagSpec WebLocatorRef = Value("ref", "<nK>", "The ref (n17) of a line printed by `snapshot` or `find`.", required: true);

    public static readonly FlagSpec WebLocatorSnapshot = Value("snapshot", "<path>",
        "The saved snapshot the ref belongs to (its .lines.txt or .records.json). Default: the newest snapshot of the session.");

    public static readonly FlagSpec WebAllowBrittle = Switch("allow-brittle",
        "Also offer a locator built on a generated id or class (marked stability \"brittle\") when no stable one passes.");

    public static readonly FlagSpec WebFindGrep = Value("grep", "<regex>", "Lines whose printed fields (tag, id, data-*, aria-label, role, name, placeholder, type, href, for, class tokens, text) match the regex.");
    public static readonly FlagSpec WebFindInteractive = Switch("interactive-only", "Only interactive lines.");
    public static readonly FlagSpec WebFindText = Value("text", "<text>", "Lines whose text, aria-label or placeholder contains the value.");

    // ----- desktop: "lines v1" (docs/snapshot-lines-v1.md, "Desktop (UIA)") -----

    public const string DesktopSnapshotOutput =
        "{path, sessionId, lineCount, totalLines, approxTokens, truncated, summary{interactive, topControlTypes}} (.lines.txt + .records.json saved) "
        + "| --inline: {path, lines[], lineCount, totalLines, approxTokens, truncated} "
        + "| --grep/--interactive-only: the reference plus matches{lines[], count, total, truncated, query}";

    public const string DesktopFindOutput = "{lines[], count, total, truncated, query{mode, value}, snapshot (the saved .lines.txt; a live find saves one)}";

    public static readonly FlagSpec DesktopIncludeBrittle = Switch("include-brittle",
        "Also print interactive controls whose only handle is a generated AutomationId or ClassName, as ~AutomationId=<token> / ~ClassName=<token> lines (for `locator --allow-brittle`). Default: off.");

    public static readonly IReadOnlyList<FlagSpec> DesktopSnapshotCapture = new[]
    {
        Switch("inline", "Return the lines in the reply as well (guarded: needs --allow-large). The pair is saved too, so every printed ref stays resolvable."),
        AllowLarge,
        Value("grep", "<regex>", "Reply with only the lines whose printed fields match the regex (the full pair is still saved)."),
        Switch("interactive-only", "Reply with only the interactive lines (the full pair is still saved)."),
        WebMax,
        Value("max-lines", "<n>", "Cap the saved .lines.txt (and --inline) at n lines and set truncated; queries still see the whole window. Default: no cap."),
        WebKeep,
        DesktopIncludeBrittle,
    };

    public static readonly FlagSpec DesktopSnapshotFileFlag = Value("snapshot", "<path>",
        "Query a saved snapshot (its .lines.txt or .records.json) instead of the live window (no driver needed). From `bellatrix desktop snapshot`.");

    public const string DesktopLocatorOutput =
        "{ref, domain, candidates[{kind: xpath, value, stability: stable|brittle, signal: automation-id|name|class|control-type, checks{unique, matches, onTarget, nonVolatile, nonPositional, noState}}] (at most 3, best first), lacked, rejected, note}";

    public static readonly FlagSpec DesktopAllowBrittle = Switch("allow-brittle",
        "Also offer a locator built on a generated AutomationId or ClassName (marked stability \"brittle\") when no stable one passes.");

    public static readonly FlagSpec DesktopFindGrep = Value("grep", "<regex>", "Lines whose printed fields (control type, AutomationId, Name, ClassName) match the regex.");
    public static readonly FlagSpec DesktopFindInteractive = Switch("interactive-only", "Only interactive lines.");
    public static readonly FlagSpec DesktopFindText = Value("text", "<text>", "Lines whose Name contains the value.");

    public static readonly FlagSpec FindGrep = Value("grep", "<regex>", "Nodes whose attributes match the regex.");
    public static readonly FlagSpec FindInteractive = Switch("interactive-only", "Only interactive nodes.");
    public static readonly FlagSpec FindText = Value("text", "<text>", "Nodes whose text contains the value.");

    private static readonly FlagSpec DesktopLocatorFlag = Value("locator", "<xpath>", "Element XPath (desktop locators are XPath only).", required: true);
    private static readonly FlagSpec WebLocatorFlag = Value("locator", "<selector>", "Element locator: a CSS selector or an XPath.", required: true);
    private static readonly FlagSpec MobileLocatorFlag = Value("locator", "<value>", "Element locator value for --strategy.", required: true);
    private static readonly FlagSpec WebStrategyFlag = Value("strategy", "<strategy>",
        "Locator strategy; default xpath when the locator starts with / or (/, else css.",
        allowed: new[] { "css", "xpath", "id", "class", "name", "tag", "linktext", "partiallinktext" });
    private static readonly FlagSpec MobileStrategyFlag = Value("strategy", "<strategy>",
        "Locator strategy; default xpath when the value starts with / or (/, else accessibilityid.",
        allowed: new[] { "accessibilityid", "id", "xpath", "classname", "androiduiautomator", "iospredicate", "iosclasschain" });

    public static readonly IReadOnlyList<FlagSpec> DesktopLocator = new[]
    {
        DesktopLocatorFlag,
        AliasOf(DesktopLocatorFlag, "xpath"),
        Value("strategy", "xpath", "Accepted for uniformity; only xpath is valid on desktop.", allowed: new[] { "xpath" }),
    };

    /// <summary>The optional element of `desktop take-screenshot`: without it the whole window is captured.</summary>
    private static readonly FlagSpec DesktopScreenshotLocatorFlag = Value("locator", "<xpath>", "Capture only this element (XPath) instead of the whole window.");

    public static readonly IReadOnlyList<FlagSpec> DesktopScreenshotLocator = new[]
    {
        DesktopScreenshotLocatorFlag,
        AliasOf(DesktopScreenshotLocatorFlag, "xpath"),
    };

    public static readonly FlagSpec DesktopTimeoutMs = Value("timeout-ms", "<ms>",
        "How long to wait before failing with wait_timeout. The condition is checked every 250 ms.", @default: "10000");

    public static readonly FlagSpec DesktopSelectText = Value("text", "<text>",
        "The exact Name of the item to select in the combo box or list box.", required: true);

    private static readonly FlagSpec WebShadowPathFlag = Value("shadow-path", "<json>",
        "Reach an element inside open shadow DOM: a JSON array of host CSS selectors, outermost first, e.g. '[\"#host\",\"inner-card\"]'. The locator is then CSS relative to the innermost shadow root (take it from `web locator`).");

    public static readonly IReadOnlyList<FlagSpec> WebLocator = new[] { WebLocatorFlag, AliasOf(WebLocatorFlag, "selector"), WebStrategyFlag, WebShadowPathFlag };

    public static readonly IReadOnlyList<FlagSpec> MobileLocator = new[]
    {
        MobileLocatorFlag,
        AliasOf(MobileLocatorFlag, "locator-value"),
        MobileStrategyFlag,
        AliasOf(MobileStrategyFlag, "locator-type"),
    };

    public static IReadOnlyList<FlagSpec> Of(params object[] parts)
        => parts.SelectMany(p => p switch
        {
            FlagSpec f => new[] { f },
            IEnumerable<FlagSpec> many => many,
            _ => throw new ArgumentException("FlagSpec or FlagSpec list expected."),
        }).ToArray();
}

/// <summary>
/// The full command surface: top-level commands plus the desktop, web and mobile verbs. The router
/// (<see cref="CliRunner"/>) resolves every invocation here, and <c>bellatrix help [--json]</c> renders it.
/// </summary>
internal static class CommandRegistry
{
    public static readonly IReadOnlyList<string> Domains = new[] { "desktop", "web", "mobile" };

    /// <summary>Verb groups routed as <c>bellatrix &lt;group&gt; &lt;verb&gt;</c>: the domains plus <c>config</c>.</summary>
    public static readonly IReadOnlyList<string> Groups = Domains.Append("config").ToArray();

    public static readonly IReadOnlyDictionary<int, string> ExitCodes = new SortedDictionary<int, string>
    {
        [0] = "Success; the success JSON on stdout is the contract.",
        [1] = "Error; stdout is {\"error\":{\"code\",\"message\"}} (e.g. usage, unknown_verb, session_not_found, element_not_found, element_not_interactable, stale_element, invalid_selector, no_such_window, javascript_error, wait_timeout, driver_error, driver_unreachable).",
        [2] = "Usage error in agent, language or project selection (init: unknown/ambiguous --agent, --language or test project; a bad --project / --test-cases-dir).",
        [3] = "Conflict: files that BELLATRIX did not write already exist at scaffold paths (init skipped them and wrote the rest, stdout is the normal result with conflicts[]; --regenerate overwrites them).",
    };

    internal static readonly IReadOnlyList<FlagSpec> InitFlags = Flags.Of(
        Flags.Value("agent", "<a[,b,...]>", "AI agent(s) to scaffold for, comma-separated (windsurf = devin, agy = antigravity)." +
                                         "Default: the agents already scaffolded, else the one detected from repo markers.",
            allowed: AgentSelection.Names.ToArray()),
        Flags.AliasOf(Flags.Value("agent", "<a[,b,...]>", ""), "target"),
        Flags.Value("language", "<language>", "BELLATRIX flavor. Default: the recorded language, else detected from build files, else csharp.",
            allowed: LanguageSelection.Known.ToArray()),
        Flags.Value("domains", "<d[,d,...]>", "Domains to scaffold (api: C# and Java only).", @default: "desktop,web,mobile,api", allowed: new[] { "desktop", "web", "mobile", "api" }),
        Flags.Value("out", "<dir>", "Repository root to scaffold into.", @default: "current directory"),
        Flags.Switch("regenerate", "Overwrite files you edited and files BELLATRIX did not write (otherwise they are skipped and reported; the latter exit 3). Every overwritten path is listed in overwritten[]."),
        Flags.AliasOf(Flags.Switch("regenerate", ""), "force"),
        Flags.Switch("dry-run", "Report every file init would create, update, record, skip or remove, with the reason (plan[]); change nothing."),
        Flags.Switch("adopt", "Initialize a repository that already has a BELLATRIX test project, without touching its code: the language, the domains (those with a test project unless --domains names them) and the test framework are detected; refuses (exit 2, nothing written) when a project or a supported test framework cannot be found."),
        Flags.Value("template-source", "<dir>", "Render your own template folder (same layout as the built-in templates) instead of the BELLATRIX templates."),
        Flags.Value("prefix", "<prefix>", "Namespace for --template-source output (skills, agents, fragment, manifests). Default: inferred from the folder."),
        Flags.Value("project", "<path | d=path,...>", "Your BELLATRIX test project file (.csproj, pom.xml, build.gradle, package.json) for every domain, or per domain " +
                                                    "(desktop=<path>,web=<path>). Default: detected (projects referencing BELLATRIX); recorded in .bellatrix/config.json."),
        Flags.Value("test-cases-dir", "<dir | d=dir,...>", "Folder of your test-case files ({dir}/{suite}/TC-{id}.md), or per domain. " +
                                                          "Default: spectra.config.json tests.dir, else test-cases; recorded in .bellatrix/config.json."));

    private const string InitOutput = "{agents[], language, domains[], emitted[], skipped[], removed[], registered, mcpRemoved[], perAgent{}, decisions[], unsupported[], warnings[], dryRun, config{path, status, values, commit, warnings[]}, adopt{language, projects[{domain, path, testFramework}], framework[]} (with --adopt), plan[{path, action, reason, agents[]}], conflicts[], overwritten[], ...}";

    public static readonly IReadOnlyList<CommandSpec<CommandContext>> TopLevel = new CommandSpec<CommandContext>[]
    {
        new(null, "init", "Scaffold the BELLATRIX skills, subagents and instruction fragment for your AI agent(s) into this repo.", ScaffoldCommand.Run)
        {
            Aliases = new[] { "update-skills" }, Flags = InitFlags, Output = InitOutput,
        },
        new(null, "add-domain", "Add one domain (desktop, web, mobile or api) to a project that bellatrix init already scaffolded, for every agent in its manifests.", AddDomainCommand.Run)
        {
            Flags = AddDomainCommand.AddDomainFlags, Output = AddDomainCommand.Output,
        },
        new(null, "verify", "Check that an initialized project is consistent: manifests, config, files, installed domains and the BELLATRIX framework version (read-only, offline).", VerifyCommand.Run)
        {
            Flags = VerifyCommand.VerifyFlags, Output = VerifyCommand.Output,
        },
        new(null, "sessions", "List the persisted sessions of every domain, or prune stale ones.", SessionsCommand.Run)
        {
            Flags = Flags.Of(
                Flags.Switch("list", "Report the sessions (the default)."),
                Flags.Switch("prune", "Delete sessions idle longer than the keep-alive TTL and stop their local web drivers.")),
            Output = "{sessions[{domain, logicalName, sessionId, driverType, serverUrl, lastActivityUtc}], count} | --prune: {pruned[], count}",
        },
        new(null, "version", "Print the CLI version (also: bellatrix --version).", MetaCommands.Version)
        {
            Output = "{version}",
        },
        new(null, "help", "Describe the commands (bellatrix help [<command> | <domain> [<verb>]], or <command> --help). --json for machine-readable output.", MetaCommands.Help)
        {
            Output = "{version, usage, exitCodes, globalFlags[], domains[], commands[]}",
        },
    };

    /// <summary>Every command, top-level first, then config, desktop, web, mobile.</summary>
    public static IEnumerable<CommandSpec> All
        => TopLevel.Cast<CommandSpec>().Concat(ConfigCommand.Specs).Concat(DesktopCommands.Specs).Concat(WebCommands.Specs).Concat(MobileCommands.Specs);

    public static IEnumerable<CommandSpec> For(string? domain)
        => All.Where(s => string.Equals(s.Domain, domain, StringComparison.OrdinalIgnoreCase));

    /// <summary>The command a (domain, verb) pair routes to — canonical name or alias — or null.</summary>
    public static CommandSpec? Find(string? domain, string verb)
        => For(domain).FirstOrDefault(s => s.RoutedNames.Contains(verb, StringComparer.OrdinalIgnoreCase));

    /// <summary>Every routable name (canonical + aliases) of a domain, or of the top level for <c>null</c>.</summary>
    public static IReadOnlySet<string> RoutedNames(string? domain)
        => new HashSet<string>(For(domain).SelectMany(s => s.RoutedNames), StringComparer.OrdinalIgnoreCase);

    public const string Usage = "bellatrix <init|add-domain|verify|sessions|version|help> [--flag value] | bellatrix config <show|validate> | bellatrix <desktop|web|mobile> <verb> [--flag value] | bellatrix <domain> help";

    /// <summary>The usage line of one command: <c>bellatrix [&lt;domain&gt;] &lt;name&gt; [--flag value]</c>.</summary>
    public static string UsageOf(CommandSpec spec)
        => "bellatrix " + (spec.Domain is null ? "" : spec.Domain + " ") + spec.Name + (spec.Flags.Count > 0 ? " [--flag value]" : "");

    /// <summary>The help document: everything, or one domain's verbs.</summary>
    public static object HelpDocument(string? domain) => HelpDocument(domain is null ? All : For(domain), Usage);

    /// <summary>The help document of one command (<c>bellatrix [&lt;domain&gt;] &lt;command&gt; --help --json</c>).</summary>
    public static object HelpDocument(CommandSpec spec) => HelpDocument(new[] { spec }, UsageOf(spec));

    private static object HelpDocument(IEnumerable<CommandSpec> specs, string usage) => new
    {
        version = CliRunner.Version,
        usage,
        exitCodes = ExitCodes.ToDictionary(e => e.Key.ToString(), e => e.Value),
        globalFlags = Flags.Global.Select(FlagJson),
        domains = Domains,
        commands = specs.Select(CommandJson),
    };

    public static string HelpText(string? domain) => HelpText(domain is null ? All : For(domain), Usage);

    public static string HelpText(CommandSpec spec) => HelpText(new[] { spec }, UsageOf(spec));

    private static string HelpText(IEnumerable<CommandSpec> specs, string usage)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"bellatrix {CliRunner.Version} - model-free UI automation CLI (output is always JSON).");
        sb.AppendLine();
        sb.AppendLine("Usage: " + usage);
        foreach (var group in specs.GroupBy(s => s.Domain))
        {
            sb.AppendLine();
            sb.AppendLine(group.Key is null ? "Commands:" : $"{group.Key} verbs (bellatrix {group.Key} <verb>):");
            foreach (var spec in group)
            {
                var name = (spec.Domain is null ? "" : spec.Domain + " ") + spec.Name;
                var aliases = spec.Aliases.Count > 0 ? $" (alias: {string.Join(", ", spec.Aliases)})" : "";
                var deprecated = spec.DeprecatedUse is null ? "" : $" [deprecated: use {spec.DeprecatedUse}]";
                sb.AppendLine($"  {name}{aliases}{deprecated}");
                sb.AppendLine($"      {spec.Summary}");
                foreach (var flag in spec.Flags)
                {
                    sb.AppendLine("      " + FlagText(flag));
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("Every command also accepts --json (no effect) and --no-interaction (never prompt; only init prompts, in a terminal).");
        sb.AppendLine("Exit codes: " + string.Join("; ", ExitCodes.Select(e => $"{e.Key} = {e.Value}")));
        sb.AppendLine("Machine-readable: bellatrix help --json (or bellatrix <domain> help --json).");
        return sb.ToString();
    }

    private static string FlagText(FlagSpec f)
    {
        var head = "--" + f.Name + (f.IsSwitch ? "" : " " + f.Value);
        var notes = new List<string>();
        if (f.Required) notes.Add("required");
        if (f.Default is not null) notes.Add("default: " + f.Default);
        if (f.Allowed is not null) notes.Add("one of: " + string.Join("|", f.Allowed));
        var suffix = notes.Count > 0 ? $" ({string.Join("; ", notes)})" : "";
        return $"{head,-30} {f.Description}{suffix}";
    }

    private static object FlagJson(FlagSpec f) => new
    {
        name = f.Name,
        value = f.Value,
        isSwitch = f.IsSwitch,
        required = f.Required,
        @default = f.Default,
        allowed = f.Allowed,
        deprecatedAliasOf = f.DeprecatedAliasOf,
        positional = f.Positional,
        description = f.Description,
    };

    private static object CommandJson(CommandSpec s) => new
    {
        domain = s.Domain,
        name = s.Name,
        aliases = s.Aliases,
        deprecatedUse = s.DeprecatedUse,
        summary = s.Summary,
        flags = s.Flags.Select(FlagJson),
        output = s.Output,
    };
}

/// <summary>Top-level commands that only describe the CLI itself.</summary>
internal static class MetaCommands
{
    public static Task<int> Version(CommandContext ctx) => Task.FromResult(JsonOutput.Success(new { version = CliRunner.Version }));

    /// <summary>Top-level help (<c>bellatrix help</c>); the router passes the domain for <c>bellatrix &lt;domain&gt; help</c>.</summary>
    public static Task<int> Help(CommandContext ctx) => Task.FromResult(Render(null, ctx.Json));

    public static int Render(string? domain, bool json)
    {
        if (json)
        {
            return JsonOutput.Success(CommandRegistry.HelpDocument(domain));
        }

        Console.Out.Write(CommandRegistry.HelpText(domain));
        return 0;
    }

    /// <summary>One command's help (<c>--help</c>, <c>-h</c> or <c>help</c> on that command): printed, never run.</summary>
    public static int RenderCommand(CommandSpec spec, bool json)
    {
        if (json)
        {
            return JsonOutput.Success(CommandRegistry.HelpDocument(spec));
        }

        Console.Out.Write(CommandRegistry.HelpText(spec));
        return 0;
    }
}

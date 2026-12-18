using Bellatrix.Cli.Config;
using Bellatrix.Cli.Output;
using Bellatrix.Cli.Scaffolding;

namespace Bellatrix.Cli.Commands;

/// <summary>
/// <c>bellatrix add-domain &lt;domain&gt;</c>: adds one domain's skills and subagents to a project that <c>init</c> already
/// scaffolded, for every agent that has a manifest (or the ones named by <c>--agent</c>). It is <c>init</c> narrowed to one
/// domain, with the same ownership rules, and stricter in one way: when one of the new domain's files already exists and is
/// not BELLATRIX's to overwrite (no manifest records it, or you edited it), it refuses before writing anything (exit 3).
/// Other domains' files are never touched; the shared instruction fragment is re-rendered for the installed domains plus
/// the new one (hash-gated: a fragment you edited is kept, with a warning). <c>.bellatrix/config.json</c> only gains the
/// new domain's project and test-case folder (the same merge init does on a re-run); nothing already in it changes.
/// </summary>
internal static class AddDomainCommand
{
    public static readonly IReadOnlyList<FlagSpec> AddDomainFlags = Flags.Of(
        Flags.Value("domain", "<domain>", "The domain to add: desktop, web, mobile or api (also the bare word after the command).",
            required: true, allowed: new[] { "desktop", "web", "mobile", "api" }) with { Positional = true },
        Flags.Value("agent", "<a[,b,...]>", "Limit to these agents. Default: every agent that has a manifest in .bellatrix/.",
            allowed: AgentSelection.Names.ToArray()),
        Flags.Value("language", "<language>", "Must be the language the project was scaffolded with (recorded in the manifests).",
            allowed: LanguageSelection.Known.ToArray()),
        Flags.Value("out", "<dir>", "Repository root.", @default: "current directory"),
        Flags.Switch("dry-run", "Report every file add-domain would create, update or skip, with the reason (plan[]); change nothing."),
        Flags.Value("project", "<path>", "The new domain's BELLATRIX test project file. Default: detected; recorded in .bellatrix/config.json."),
        Flags.Value("test-cases-dir", "<dir>", "Test-case folder for the new domain. Default: the one in .bellatrix/config.json."));

    public const string Output =
        "{addedDomain, alreadyInstalled, agents[], language, domains[] (installed after the run), emitted[], skipped[], plan[{path, action, reason, agents[]}], perAgent{}, config{...}, warnings[], dryRun, ...} "
        + "| exit 3: error conflict with details{conflicts[], plan[]} (nothing was written) | exit 1: not_initialized, config_invalid";

    public static async Task<int> Run(CommandContext ctx)
    {
        await Task.CompletedTask;
        var root = ctx.Opt("out") ?? Directory.GetCurrentDirectory();
        var dryRun = ctx.Options.ContainsKey("dry-run");

        var requested = ctx.Opt("domain")
            ?? throw new CliException("usage", "add-domain needs a domain: bellatrix add-domain <desktop|web|mobile|api>.", exitCode: 2);
        var domain = requested.Trim().ToLowerInvariant();
        if (!ScaffoldCommand.KnownDomains.Contains(domain))
        {
            throw new CliException("usage",
                $"'{requested}' is not a domain add-domain can add: one of {string.Join(", ", ScaffoldCommand.KnownDomains)}, one at a time.", exitCode: 2);
        }

        var domains = new HashSet<string>(new[] { domain }, StringComparer.OrdinalIgnoreCase);

        var store = ManifestStore.Load(root, CustomTemplateSource.BuiltInProfile, AgentSelection.Names);
        var recorded = AgentSelection.Names.Where(store.Has).ToArray();
        if (recorded.Length == 0)
        {
            throw new CliException("not_initialized",
                $"No BELLATRIX manifest in {root}: this project was not scaffolded by bellatrix init. Run bellatrix init first.");
        }

        var agents = ctx.Opt("agent") is { } rawAgents ? AgentSelection.Parse(rawAgents) : recorded;
        if (agents.FirstOrDefault(a => !recorded.Contains(a)) is { } missing)
        {
            throw new CliException("usage",
                $"Agent '{missing}' has no manifest here (scaffolded: {string.Join(", ", recorded)}). Run bellatrix init --agent {missing} first.", exitCode: 2);
        }

        var languages = agents.Select(a => store.RecordedLanguage(new[] { a })).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (languages.Length != 1)
        {
            throw new CliException("usage",
                $"The agents were scaffolded with different languages ({string.Join(", ", languages)}). Use --agent with the agents of one language, or re-run bellatrix init.", exitCode: 2);
        }

        var language = languages[0];
        if (ctx.Opt("language") is { } rawLanguage && LanguageSelection.Parse(rawLanguage) != language)
        {
            throw new CliException("usage",
                $"--language {rawLanguage}: this project was scaffolded for {language}. Use --out <folder> for a second language in the same repository.", exitCode: 2);
        }

        if (LanguageSelection.NoModule.TryGetValue((language, domain), out var noModule))
        {
            throw new CliException("usage", $"add-domain {domain}: {noModule}, so there is nothing to add for a {language} project.", exitCode: 2);
        }

        var installed = agents.SelectMany(a => store.Get(a)?.Files ?? new List<ManifestEntry>())
            .Select(f => ScaffoldCommand.DomainOf(f.Path)).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var fragmentDomains = new HashSet<string>(installed.Append(domain), StringComparer.OrdinalIgnoreCase);
        var after = new[] { "desktop", "web", "mobile", "api" }.Where(fragmentDomains.Contains).ToArray();

        // Settle config first (an ambiguous project fails here, before anything is written).
        var interactive = InitConfig.IsInteractive(ctx.Options.ContainsKey("no-interaction"), dryRun);
        var config = InitConfig.Prepare(root, language, domains, ctx.Opt("project"), ctx.Opt("test-cases-dir"), regenerate: false, interactive);
        if (config.Outcome.status == "kept-invalid")
        {
            throw new CliException("config_invalid", string.Join(" ", config.Outcome.warnings) + " Nothing was added.");
        }

        var agentList = string.Join(",", agents);
        var framework = FrameworkDetector.Describe(root, language, config.Document);

        // Plan first, without writing: a collision with a file that is not BELLATRIX's to overwrite refuses the whole run.
        var preview = ScaffoldCommand.Scaffold(root, agentList, regenerate: false, domains: domains, dryRun: true, language: language,
            fragmentDomains: fragmentDomains, framework: framework);
        var collisions = preview.plan!
            .Where(r => r.action == "skip-unrecorded" || (r.action == "skip-edited" && ScaffoldCommand.DomainOf(r.path) == domain))
            .Select(r => r.path)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (collisions.Length > 0 && !dryRun)
        {
            return JsonOutput.Error("conflict",
                $"add-domain {domain} wrote nothing: {collisions.Length} of its files already exist and are not BELLATRIX's to overwrite ({string.Join(", ", collisions)}). Move or rename them (or delete the ones you do not need), then run it again.",
                details: new { conflicts = collisions, plan = preview.plan }, exitCode: ScaffoldCommand.ExitConflict);
        }

        var result = dryRun
            ? preview
            : ScaffoldCommand.Scaffold(root, agentList, regenerate: false, domains: domains, dryRun: false, language: language,
                fragmentDomains: fragmentDomains, framework: framework);
        result = ScaffoldCommand.WithConfig(result, config, root, dryRun);

        // A shared file you edited (the instruction fragment) is kept as it is, so it does not mention the new domain yet.
        var keptShared = result.plan!.Where(r => r.action == "skip-edited" && ScaffoldCommand.DomainOf(r.path) is null).Select(r => r.path).ToArray();
        var warnings = keptShared.Length == 0
            ? result.warnings
            : result.warnings.Append($"Kept as you edited it, so it does not describe {domain} yet: {string.Join(", ", keptShared)}. Add the {domain} section yourself, or run bellatrix init --regenerate to take the new text.").ToArray();
        return JsonOutput.Success(result with
        {
            domains = after,
            addedDomain = domain,
            alreadyInstalled = installed.Contains(domain),
            conflicts = collisions,
            warnings = warnings,
        });
    }
}

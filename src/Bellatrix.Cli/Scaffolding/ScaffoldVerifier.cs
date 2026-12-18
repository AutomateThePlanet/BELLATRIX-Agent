using System.Text.Json;
using Bellatrix.Cli.Commands;
using Bellatrix.Cli.Config;

namespace Bellatrix.Cli.Scaffolding;

/// <summary>One thing <c>bellatrix verify</c> found: a kind, the path it is about (if any), the agents it concerns and a message.</summary>
internal sealed record VerifyFinding(string kind, string? path, string[] agents, string message);

/// <summary>One agent's manifest as <c>verify</c> reports it.</summary>
internal sealed record VerifyAgent(string agent, string language, string[] domains, string? cli, string? templatePin, VerifyFiles files);

/// <summary>How the files one manifest records compare with the disk and with the current templates.</summary>
internal sealed record VerifyFiles(int recorded, int ok, int modified, int outdated, int missing);

internal sealed record VerifyReport(
    IReadOnlyList<VerifyFinding> Problems,
    IReadOnlyList<VerifyFinding> Warnings,
    IReadOnlyList<VerifyAgent> Agents,
    IReadOnlyList<FrameworkRow> Framework);

/// <summary>
/// <c>bellatrix verify</c>: is an initialized project still consistent? Read-only and offline: it reads the manifests,
/// <c>.bellatrix/config.json</c>, the files on disk, the agents' skill directories and the project files, and compares them
/// with what the current templates would produce by running the <c>init</c> planner in dry-run mode per recorded agent
/// (so "modified" and "outdated" mean exactly what <c>init</c> would do about them).
/// <para>
/// Problems (the project is not consistent): a recorded file is missing; a <c>bellatrix-*</c> skill or subagent sits in a
/// scaffold folder that no manifest records (hand-written scaffold); a file at a scaffold path is not BELLATRIX's; a domain
/// has a project in the config but no installed skills; the manifests name different languages; a manifest or the config
/// cannot be read. Warnings (a human should look; <c>--strict</c> fails on them): files you edited, outdated files,
/// manifests that disagree per agent, framework differs/unknown, host line missing, an installed domain without a config
/// project, a configured project file that is gone.
/// </para>
/// </summary>
internal static class ScaffoldVerifier
{
    private static readonly string[] Order = { "desktop", "web", "mobile", "api" };

    public static VerifyReport Verify(string root, IReadOnlyList<string>? onlyAgents)
    {
        var problems = new List<VerifyFinding>();
        var warnings = new List<VerifyFinding>();

        // ---- manifests ----
        var manifests = new Dictionary<string, ScaffoldManifest>(StringComparer.Ordinal);
        var unreadable = false;
        foreach (var agent in AgentSelection.Names)
        {
            var path = ManifestStore.PathFor(root, CustomTemplateSource.BuiltInProfile, agent);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                manifests[agent] = ScaffoldManifest.Load(path);
            }
            catch (JsonException e)
            {
                unreadable = true;
                Add(problems, "manifest-unreadable", ManifestStore.RelativePathFor(CustomTemplateSource.BuiltInProfile, agent), agent,
                    $"cannot be read ({e.Message}). Fix or delete it, then run bellatrix init --regenerate.");
            }
        }

        var legacy = ManifestStore.LegacyPath(root, CustomTemplateSource.BuiltInProfile);
        if (manifests.Count == 0 && !unreadable && !File.Exists(legacy))
        {
            throw new CliException("not_initialized",
                $"No BELLATRIX manifest in {root}: this project was not scaffolded by bellatrix init. Run bellatrix init first.");
        }

        if (File.Exists(legacy) && !manifests.ContainsKey("claude"))
        {
            try
            {
                manifests["claude"] = ScaffoldManifest.Load(legacy);
                Add(warnings, "manifest-old", ".bellatrix/manifest.json", "claude", "is the pre-2.2 single manifest; bellatrix init renames it to manifest.claude.json.");
            }
            catch (JsonException e)
            {
                unreadable = true;
                Add(problems, "manifest-unreadable", ".bellatrix/manifest.json", "claude", $"cannot be read ({e.Message}).");
            }
        }

        var selected = onlyAgents is null ? manifests.Keys.OrderBy(a => a, StringComparer.Ordinal).ToArray() : onlyAgents.ToArray();
        if (selected.FirstOrDefault(a => !manifests.ContainsKey(a)) is { } missingAgent)
        {
            throw new CliException("usage",
                $"Agent '{missingAgent}' has no manifest here (scaffolded: {string.Join(", ", manifests.Keys.OrderBy(a => a, StringComparer.Ordinal))}).", exitCode: 2);
        }

        // ---- config ----
        var config = BellatrixConfig.Load(root);
        if (!config.Exists)
        {
            Add(problems, "config-missing", BellatrixConfig.RelativePath, null, "does not exist. Run bellatrix init (it creates it) or create it by hand.");
        }
        else if (!config.Valid)
        {
            Add(problems, "config-invalid", BellatrixConfig.RelativePath, null,
                "is invalid: " + string.Join("; ", config.Errors.Select(e => $"{e.path}: {e.message}")) + " (bellatrix config validate shows the same).");
        }

        // ---- per-agent facts, and where the manifests disagree ----
        var languages = new Dictionary<string, string>(StringComparer.Ordinal);
        var domainsOf = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var agent in selected)
        {
            var manifest = manifests[agent];
            languages[agent] = manifest.Language ?? "csharp"; // scaffolded before 2.5 → C#
            var derived = Order.Where(d => manifest.Files.Any(f => ScaffoldCommand.DomainOf(f.Path) == d)).ToArray();
            domainsOf[agent] = manifest.Domains is { } recorded ? Order.Where(d => recorded.Contains(d, StringComparer.OrdinalIgnoreCase)).ToArray() : derived;
            if (manifest.Domains is not null && !derived.SequenceEqual(domainsOf[agent]))
            {
                Add(warnings, "manifest-stale", ManifestStore.RelativePathFor(CustomTemplateSource.BuiltInProfile, agent), agent,
                    $"records domains [{string.Join(", ", domainsOf[agent])}] but its files belong to [{string.Join(", ", derived)}].");
            }

            if (manifest.Cli is null)
            {
                Add(warnings, "manifest-old", ManifestStore.RelativePathFor(CustomTemplateSource.BuiltInProfile, agent), agent,
                    "was written by an older bellatrix and records no domains, cli version or framework; bellatrix init refreshes it.");
            }
        }

        if (languages.Values.Distinct(StringComparer.Ordinal).Count() > 1)
        {
            AddAgents(problems, "language-mismatch", null, selected,
                "the manifests name different languages: " + string.Join(", ", languages.Select(kv => $"{kv.Key}={kv.Value}")) + ". Use one language per repository folder.");
        }

        Disagreement(warnings, selected, "domains", a => string.Join(",", domainsOf[a]), manifests, includeNull: true);
        Disagreement(warnings, selected, "cli", a => manifests[a].Cli, manifests, includeNull: false);
        Disagreement(warnings, selected, "templatePin", a => manifests[a].Framework?.TemplatePin, manifests, includeNull: false);

        // ---- files: the init planner in dry-run mode, once per agent ----
        var agentRows = new List<VerifyAgent>();
        if (!unreadable)
        {
            foreach (var agent in selected)
            {
                var manifest = manifests[agent];
                var language = languages[agent];
                var activeDomains = new HashSet<string>(domainsOf[agent], StringComparer.OrdinalIgnoreCase);
                var plan = QuietPlan(root, agent, activeDomains, language);
                var hostPath = AgentSelection.Get(agent).Host(CustomTemplateSource.BuiltInProfile)?.Path;
                var recordedPaths = manifest.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
                int ok = 0, modified = 0, outdated = 0, missing = 0;

                foreach (var file in manifest.Files)
                {
                    if (!File.Exists(Path.Combine(root, file.Path)))
                    {
                        missing++;
                        Add(problems, "missing", file.Path, agent, "is recorded in the manifest but not on disk. Run bellatrix init to restore it.");
                    }
                }

                foreach (var row in plan)
                {
                    if (row.path == hostPath)
                    {
                        if (row.action != "unchanged")
                        {
                            Add(warnings, "host-file", row.path, agent, "lacks BELLATRIX's one line or block (the registration of the instruction fragment). Run bellatrix init.");
                        }

                        continue;
                    }

                    if (row.agents.Length == 0)
                    {
                        Add(warnings, "mcp-config", row.path, agent, "still has a BELLATRIX MCP server entry; bellatrix init removes it (BELLATRIX registers no MCP server).");
                        continue;
                    }

                    var inManifest = recordedPaths.Contains(row.path);
                    switch (row.action)
                    {
                        case "unchanged":
                            ok++;
                            break;
                        case "skip-edited":
                        case "keep-edited":
                            modified++;
                            Add(warnings, "modified", row.path, agent, "was edited by you since BELLATRIX wrote it. init keeps it; bellatrix init --regenerate takes the template's text.");
                            break;
                        case "update":
                        case "remove":
                            outdated++;
                            Add(warnings, "outdated", row.path, agent, row.action == "remove"
                                ? "is no longer part of the templates. Run bellatrix init to retire it."
                                : "differs from the current templates (unchanged by you). Run bellatrix init to refresh it.");
                            break;
                        case "create":
                            if (!inManifest)
                            {
                                outdated++;
                                Add(warnings, "outdated", row.path, agent, "is new in the current templates. Run bellatrix init to add it.");
                            }

                            break;
                        case "skip-unrecorded":
                            Add(problems, "unrecorded", row.path, agent, "is not BELLATRIX's: no manifest records it, yet it sits at a scaffold path with different content. Rename it, or run bellatrix init --regenerate to take the template's text.");
                            break;
                        case "record":
                            Add(warnings, "unrecorded", row.path, agent, "matches the template but no manifest records it. Run bellatrix init to record it.");
                            break;
                    }
                }

                agentRows.Add(new VerifyAgent(agent, language, domainsOf[agent], manifest.Cli, manifest.Framework?.TemplatePin,
                    new VerifyFiles(manifest.Files.Count, ok, modified, outdated, missing)));
            }
        }
        else
        {
            foreach (var agent in selected)
            {
                var manifest = manifests[agent];
                agentRows.Add(new VerifyAgent(agent, languages[agent], domainsOf[agent], manifest.Cli, manifest.Framework?.TemplatePin,
                    new VerifyFiles(manifest.Files.Count, 0, 0, 0, 0)));
            }
        }

        // ---- hand-written scaffold: bellatrix-* entries in a scaffold folder that no manifest records ----
        var allRecorded = manifests.Values.SelectMany(m => m.Files).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var extra in ExtraEntries(root, allRecorded))
        {
            Add(problems, "extra", extra, null, "is a bellatrix-* entry that no manifest records: scaffold files are written by bellatrix init, never by hand. Delete it, or rename it if it is yours.");
        }

        // ---- config against the installed domains ----
        var installed = domainsOf.Values.SelectMany(d => d).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if (config.Valid && !unreadable) // an unreadable manifest says nothing about what is installed
        {
            foreach (var domain in Order)
            {
                var hasProject = BellatrixConfig.ProjectOf(config.Document!, domain) is not null;
                if (hasProject && !installed.Contains(domain))
                {
                    Add(problems, "domain-not-installed", BellatrixConfig.RelativePath, null,
                        $"has a test project for {domain} but no {domain} skills are installed. Run bellatrix add-domain {domain}.");
                }
                else if (!hasProject && installed.Contains(domain))
                {
                    Add(warnings, "domain-no-project", BellatrixConfig.RelativePath, null,
                        $"has no test project for {domain}, whose skills are installed. Add domains.{domain}.project (bellatrix init --project <path> merges it in).");
                }
            }

            foreach (var warning in BellatrixConfig.DiskWarnings(root, config.Document!))
            {
                Add(warnings, "project-missing", BellatrixConfig.RelativePath, null, $"{warning.path}: {warning.message}");
            }
        }

        // ---- framework ----
        var framework = new List<FrameworkRow>();
        if (languages.Values.Distinct(StringComparer.Ordinal).Count() == 1)
        {
            var language = languages.Values.First();
            framework.AddRange(FrameworkDetector.Rows(root, language, config.Valid ? config.Document : null));
            foreach (var row in framework)
            {
                var where = $"{string.Join(", ", row.domains)} ({row.project})";
                if (row.status == "differs")
                {
                    Add(warnings, "framework-differs", row.project, null,
                        $"{where} uses {row.detected} but the templates were checked against {row.templatePin}.");
                }
                else if (row.status == "unknown")
                {
                    Add(warnings, "framework-unknown", row.project, null,
                        $"{where}: the BELLATRIX version is {row.detected}; the templates were checked against {row.templatePin}, which this could not compare it with (a package version is not a release tag, or git could not resolve the pin in the clone).");
                }
            }
        }

        return new VerifyReport(problems, warnings, agentRows, framework);
    }

    /// <summary>The init planner in dry-run mode; its progress lines on stderr ("skipped (user-edited)") are the report here.</summary>
    private static IReadOnlyList<ScaffoldCommand.PlanEntry> QuietPlan(string root, string agent, IReadOnlySet<string> domains, string language)
    {
        var original = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            return ScaffoldCommand.Scaffold(root, agent, regenerate: false, domains: domains, dryRun: true, language: language).plan!;
        }
        finally
        {
            Console.SetError(original);
        }
    }

    /// <summary>Adds a finding, merging the agents of an identical one (a shared file is reported once).</summary>
    private static void Add(List<VerifyFinding> list, string kind, string? path, string? agent, string message)
        => AddAgents(list, kind, path, agent is null ? Array.Empty<string>() : new[] { agent }, message);

    private static void AddAgents(List<VerifyFinding> list, string kind, string? path, string[] agents, string message)
    {
        var index = list.FindIndex(f => f.kind == kind && f.path == path && f.message == message);
        if (index < 0)
        {
            list.Add(new VerifyFinding(kind, path, agents, message));
            return;
        }

        list[index] = list[index] with { agents = list[index].agents.Concat(agents).Distinct(StringComparer.Ordinal).ToArray() };
    }

    private static void Disagreement(List<VerifyFinding> warnings, string[] agents, string field, Func<string, string?> value,
        Dictionary<string, ScaffoldManifest> manifests, bool includeNull)
    {
        var values = agents.Select(a => (agent: a, value: value(a))).Where(v => includeNull || v.value is not null).ToArray();
        if (values.Select(v => v.value).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            AddAgents(warnings, "manifests-disagree", null, agents,
                $"the manifests differ on {field}: " + string.Join("; ", values.Select(v => $"{v.agent}={(string.IsNullOrEmpty(v.value) ? "(none)" : v.value)}")) + ".");
        }
    }

    /// <summary>
    /// Entries named <c>bellatrix-*</c> in a folder that holds recorded scaffold (the folder of the first <c>bellatrix-*</c>
    /// segment of each recorded path) that no manifest records.
    /// </summary>
    internal static IEnumerable<string> ExtraEntries(string root, IReadOnlySet<string> recorded)
    {
        var folders = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var path in recorded)
        {
            var segments = path.Split('/');
            var at = Array.FindIndex(segments, s => s.StartsWith("bellatrix-", StringComparison.Ordinal));
            if (at > 0)
            {
                folders.Add(string.Join('/', segments.Take(at)));
            }
        }

        foreach (var folder in folders)
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var entry in Directory.EnumerateFileSystemEntries(dir, "bellatrix-*").OrderBy(e => e, StringComparer.Ordinal))
            {
                var relative = folder + "/" + Path.GetFileName(entry);
                if (!recorded.Any(r => r == relative || r.StartsWith(relative + "/", StringComparison.Ordinal)))
                {
                    yield return relative;
                }
            }
        }
    }
}

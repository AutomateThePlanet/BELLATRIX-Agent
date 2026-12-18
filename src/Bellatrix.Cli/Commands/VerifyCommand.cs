using Bellatrix.Cli.Output;
using Bellatrix.Cli.Scaffolding;

namespace Bellatrix.Cli.Commands;

/// <summary>
/// <c>bellatrix verify</c>: checks that an initialized project is consistent (manifests, config, files, installed domains,
/// framework version). Read-only and offline; see <see cref="ScaffoldVerifier"/>. Exit 0 when there is no problem (warnings
/// allowed), 1 with the report otherwise; <c>--strict</c> makes warnings fail too.
/// </summary>
internal static class VerifyCommand
{
    public static readonly IReadOnlyList<FlagSpec> VerifyFlags = Flags.Of(
        Flags.Value("out", "<dir>", "Repository root.", @default: "current directory"),
        Flags.Value("agent", "<a[,b,...]>", "Limit to these agents. Default: every agent that has a manifest in .bellatrix/.",
            allowed: AgentSelection.Names.ToArray()),
        Flags.Switch("strict", "Exit 1 on warnings too (modified or outdated files, manifests that disagree, framework differs or unknown)."));

    public const string Output =
        "{ok, strict, agents[{agent, language, domains[], cli, templatePin, files{recorded, ok, modified, outdated, missing}}], framework[{domains[], project, detected, templatePin, status: match|differs|unknown}], warnings[{kind, path, agents[], message}]} "
        + "| exit 1: error verify_failed with details{problems[], warnings[], agents[], framework[]}, or not_initialized | exit 2: an agent without a manifest";

    public static Task<int> Run(CommandContext ctx)
    {
        var root = ctx.Opt("out") ?? Directory.GetCurrentDirectory();
        var strict = ctx.Options.ContainsKey("strict");
        var agents = ctx.Opt("agent") is { } raw ? AgentSelection.Parse(raw) : null;

        var report = ScaffoldVerifier.Verify(root, agents);
        if (report.Problems.Count > 0 || (strict && report.Warnings.Count > 0))
        {
            var message = report.Problems.Count > 0
                ? $"{report.Problems.Count} problem(s)" + (report.Warnings.Count > 0 ? $" and {report.Warnings.Count} warning(s)" : string.Empty) + ": "
                  + string.Join("; ", report.Problems.Take(3).Select(p => $"{p.kind} {p.path}".Trim())) + (report.Problems.Count > 3 ? "; ..." : string.Empty)
                : $"{report.Warnings.Count} warning(s), and --strict was given: "
                  + string.Join("; ", report.Warnings.Take(3).Select(p => $"{p.kind} {p.path}".Trim())) + (report.Warnings.Count > 3 ? "; ..." : string.Empty);
            return Task.FromResult(JsonOutput.Error("verify_failed", message,
                details: new { problems = report.Problems, warnings = report.Warnings, agents = report.Agents, framework = report.Framework }));
        }

        return Task.FromResult(JsonOutput.Success(new
        {
            ok = true,
            strict,
            agents = report.Agents,
            framework = report.Framework,
            warnings = report.Warnings,
        }));
    }
}

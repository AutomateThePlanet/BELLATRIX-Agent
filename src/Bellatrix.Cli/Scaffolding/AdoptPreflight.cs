using System.Text.Json.Nodes;
using Bellatrix.Cli.Commands;
using Bellatrix.Cli.Config;

namespace Bellatrix.Cli.Scaffolding;

/// <summary>One BELLATRIX test project that <c>init --adopt</c> found, and the test framework it uses.</summary>
internal sealed record AdoptedProject(string domain, string path, string testFramework);

/// <summary>The <c>adopt</c> field of the init result.</summary>
internal sealed record AdoptReport(string language, AdoptedProject[] projects, FrameworkRow[] framework);

/// <summary>
/// The checks behind <c>bellatrix init --adopt</c>: initialize a repository that already has a BELLATRIX test project, without
/// moving or rewriting any of its code. Everything here only reads; when something cannot be established it refuses (exit 2,
/// code <c>adopt_refused</c>) and nothing has been written. The scaffold itself is the normal init run, which writes only
/// under <c>.bellatrix/</c>, the agents' skill and agent folders and one line or block in the agent's instruction file.
/// </summary>
internal static class AdoptPreflight
{
    /// <summary>
    /// The language of the BELLATRIX test projects in the repository: the recorded one, else the only language that has a
    /// project. No csharp fallback: with nothing to adopt there is nothing to do.
    /// </summary>
    public static string DetectLanguage(string root, string? recorded)
    {
        if (!string.IsNullOrEmpty(recorded) && LanguageSelection.Known.Contains(recorded))
        {
            return recorded;
        }

        var withProjects = LanguageSelection.Known.Where(l => ProjectDiscovery.Find(root, l).Count > 0).ToArray();
        return withProjects.Length switch
        {
            1 => withProjects[0],
            0 => throw Refuse("No BELLATRIX test project found in " + root + ": nothing is adopted. " + LooksFor + " Pass --language when the project is somewhere unusual, or run init without --adopt to scaffold a repository that has no test project yet."),
            _ => throw Refuse($"BELLATRIX test projects found for several languages ({string.Join(", ", withProjects)}). Pass --language with one of them (use --out <subdir> for the others)."),
        };
    }

    private const string LooksFor =
        "It looks for a C# *.csproj that references Bellatrix.Desktop/Web/Playwright/Mobile/API, a Java pom.xml or build.gradle that depends on solutions.bellatrix:bellatrix.*, or a package.json that depends on @bellatrix/web or @bellatrix/appium.";

    /// <summary>
    /// Settles which domains are adopted (those named by <c>--domains</c>, else every domain that has a test project) and the test
    /// framework of each project; refuses when a named domain has no project or a project's test framework is not supported.
    /// </summary>
    public static (IReadOnlySet<string> Domains, AdoptReport Report) Check(
        string root, string language, IReadOnlySet<string> domains, bool explicitDomains, InitConfig.Plan config)
    {
        if (config.Outcome.status == "kept-invalid")
        {
            throw Refuse(string.Join(" ", config.Outcome.warnings) + " Nothing was adopted.");
        }

        var document = config.Document ?? BellatrixConfig.Load(root).Document
                       ?? throw Refuse($"{BellatrixConfig.RelativePath} could not be read. Nothing was adopted.");
        var candidates = ScaffoldCommand.KnownDomains
            .Where(d => domains.Contains(d))
            .Select(d => (domain: d, project: BellatrixConfig.ProjectOf(document, d)))
            .ToArray();

        var without = candidates.Where(c => c.project is null).Select(c => c.domain).ToArray();
        if (explicitDomains && without.Length > 0)
        {
            throw Refuse($"No BELLATRIX {language} test project for {string.Join(", ", without)}. {LooksFor} Name it with --project, or leave {string.Join(", ", without)} out of --domains.");
        }

        var adopted = candidates.Where(c => c.project is not null).ToArray();
        if (adopted.Length == 0)
        {
            throw Refuse($"No BELLATRIX {language} test project found: nothing is adopted. {LooksFor}");
        }

        var projects = new List<AdoptedProject>();
        foreach (var (domain, project) in adopted)
        {
            if (!File.Exists(Path.Combine(root, project!.Path)))
            {
                throw Refuse($"The {domain} test project {project.Path} does not exist. Nothing was adopted.");
            }

            var frameworks = TestFrameworkDetector.Detect(root, language, project.Path);
            if (frameworks.Supported.Count == 0)
            {
                var seen = frameworks.Unsupported.Count > 0 ? $"It uses {string.Join(", ", frameworks.Unsupported)}, which BELLATRIX {language} does not support" : "No test framework found in it";
                throw Refuse($"{project.Path} ({domain}): {seen}; supported: {TestFrameworkDetector.SupportedFor(language)}. Nothing was adopted.");
            }

            projects.Add(new AdoptedProject(domain, project.Path, frameworks.Name));
        }

        var chosen = new HashSet<string>(adopted.Select(a => a.domain), StringComparer.OrdinalIgnoreCase);
        return (chosen, new AdoptReport(language, projects.ToArray(), FrameworkDetector.Rows(root, language, document).ToArray()));
    }

    private static CliException Refuse(string message) => new("adopt_refused", message, exitCode: 2);
}

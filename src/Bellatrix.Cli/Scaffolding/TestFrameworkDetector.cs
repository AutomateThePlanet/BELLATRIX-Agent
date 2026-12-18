using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bellatrix.Cli.Scaffolding;

/// <summary>The test frameworks a project file names: the ones BELLATRIX supports for its language, and others it recognised.</summary>
internal sealed record TestFrameworks(IReadOnlyList<string> Supported, IReadOnlyList<string> Unsupported)
{
    public string Name => string.Join("+", Supported);
}

/// <summary>
/// Reads the test framework of a BELLATRIX test project from its own project file (no build, no network): C# NUnit or MSTest
/// (<c>PackageReference</c>), Java JUnit 5 or TestNG (pom/gradle dependencies), TypeScript playwright or vitest
/// (<c>package.json</c> dependencies). A framework the project names that BELLATRIX has no support for (xUnit, JUnit 4, jest,
/// mocha) is reported as unsupported so <c>init --adopt</c> can say so.
/// </summary>
internal static class TestFrameworkDetector
{
    private static readonly Regex CsReference = new(@"<PackageReference\b[^>]*\bInclude\s*=\s*""(?<id>[^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>What <paramref name="projectPath"/> (repo-relative) uses, for <paramref name="language"/>.</summary>
    public static TestFrameworks Detect(string root, string language, string projectPath)
    {
        var full = Path.Combine(root, projectPath);
        var text = File.Exists(full) ? File.ReadAllText(full) : string.Empty;
        var supported = new List<string>();
        var unsupported = new List<string>();

        switch (language)
        {
            case "csharp":
                var ids = CsReference.Matches(text).Select(m => m.Groups["id"].Value).ToArray();
                if (ids.Any(i => i.StartsWith("NUnit", StringComparison.OrdinalIgnoreCase)))
                {
                    supported.Add("NUnit");
                }

                if (ids.Any(i => i.StartsWith("MSTest", StringComparison.OrdinalIgnoreCase)))
                {
                    supported.Add("MSTest");
                }

                if (ids.Any(i => i.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)))
                {
                    unsupported.Add("xUnit");
                }

                break;

            case "java":
                if (Regex.IsMatch(text, @"junit-jupiter|org\.junit\.jupiter|junit-bom|junit-platform", RegexOptions.IgnoreCase))
                {
                    supported.Add("JUnit 5");
                }

                if (Regex.IsMatch(text, @"testng", RegexOptions.IgnoreCase))
                {
                    supported.Add("TestNG");
                }

                if (Regex.IsMatch(text, @"<artifactId>\s*junit\s*</artifactId>|junit:junit:", RegexOptions.IgnoreCase))
                {
                    unsupported.Add("JUnit 4");
                }

                break;

            case "typescript":
                var dependencies = PackageNames(text);
                if (dependencies.Contains("@playwright/test"))
                {
                    supported.Add("playwright");
                }

                if (dependencies.Contains("vitest"))
                {
                    supported.Add("vitest");
                }

                unsupported.AddRange(new[] { "jest", "mocha" }.Where(dependencies.Contains));
                break;
        }

        return new TestFrameworks(supported, unsupported);
    }

    /// <summary>The supported frameworks of a language, for a refusal message.</summary>
    public static string SupportedFor(string language) => language switch
    {
        "csharp" => "NUnit or MSTest",
        "java" => "JUnit 5 or TestNG",
        "typescript" => "playwright or vitest",
        _ => "none",
    };

    private static HashSet<string> PackageNames(string packageJson)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(packageJson, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var section in new[] { "dependencies", "devDependencies", "peerDependencies" })
            {
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty(section, out var deps) && deps.ValueKind == JsonValueKind.Object)
                {
                    names.UnionWith(deps.EnumerateObject().Select(p => p.Name));
                }
            }
        }
        catch (JsonException)
        {
        }

        return names;
    }
}

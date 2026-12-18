using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Bellatrix.Cli.Config;

namespace Bellatrix.Cli.Scaffolding;

/// <summary>
/// The BELLATRIX framework a test project builds against. <see cref="Detected"/> is one of
/// <c>submodule@&lt;sha&gt;[+&lt;tag&gt;]</c> (a git submodule or a nested clone), <c>package:&lt;id&gt;@&lt;version&gt;</c> or <c>unknown</c>.
/// </summary>
internal sealed record FrameworkDetection(string Kind, string Detected, string? Sha, IReadOnlyList<string> Tags, string? Version, string? CloneDir = null);

/// <summary>One project's framework compared with the pin of its language (a row of <c>bellatrix verify</c>).</summary>
internal sealed record FrameworkRow(string[] domains, string project, string detected, string templatePin, string status);

/// <summary>
/// Finds out, offline (no network), which BELLATRIX framework a test project uses, and compares it with the ref in
/// <c>framework-pins.json</c> that the templates were checked against:
/// <list type="number">
/// <item>a git submodule (<c>.gitmodules</c> naming the BELLATRIX repository of the language) or a nested clone that a
/// C# <c>ProjectReference</c> to <c>Bellatrix.*.csproj</c> points into: the checked-out commit and the tags at it (for display)
/// are read from the git directory (<c>HEAD</c>, <c>refs/</c>, <c>packed-refs</c>);</item>
/// <item>a package reference: C# <c>PackageReference Bellatrix.*</c>, Java <c>solutions.bellatrix</c> dependency, npm
/// <c>@bellatrix/*</c> dependency;</item>
/// <item>otherwise <c>unknown</c>.</item>
/// </list>
/// A checked-out commit decides (<c>match</c> / <c>differs</c>). A commit pin is compared as it is. A tag pin (lightweight or
/// annotated, loose or packed) is resolved to its commit with <c>git rev-parse &lt;pin&gt;^{commit}</c> in the clone (a read-only
/// local command, see <see cref="GitCommitResolver"/>); when <c>git</c> is not on the PATH or the clone has no such ref the status
/// is <c>unknown</c>, never <c>differs</c>. A package version is not a release tag (the Java artifact of BELLATRIX-Java 4.7.1.0
/// is <c>1.0</c>), so it is only a <c>match</c> when it equals the pin and is otherwise <c>unknown</c>.
/// </summary>
internal static class FrameworkDetector
{
    public const string Unknown = "unknown";

    private static readonly Regex Sha40 = new("^[0-9a-fA-F]{40}$", RegexOptions.Compiled);

    private static readonly Regex CsPackage = new(
        @"<PackageReference\b(?<attrs>[^>]*?)(?:/>|>(?<body>.*?)</PackageReference>)", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    private static readonly Regex CsProjectReference = new(
        @"<ProjectReference\b[^>]*\bInclude\s*=\s*""(?<include>[^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex GradleDependency = new(
        @"solutions\.bellatrix:(?<artifact>bellatrix\.[a-z]+):(?<version>[^'""\s)]+)", RegexOptions.Compiled);

    public static bool IsSha(string value) => Sha40.IsMatch(value);

    /// <summary>Equal tags, ignoring a leading <c>v</c>.</summary>
    internal static bool SameTag(string a, string b)
        => string.Equals(a.TrimStart('v', 'V'), b.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);

    /// <summary>The language a project file belongs to (by its file name), or null.</summary>
    internal static string? LanguageOf(string projectPath)
    {
        var name = Path.GetFileName(projectPath);
        if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) return "csharp";
        if (name is "pom.xml" or "build.gradle" or "build.gradle.kts") return "java";
        if (name == "package.json") return "typescript";
        return null;
    }

    /// <summary>One row per distinct test project: the config's projects, else the discovered ones.</summary>
    public static IReadOnlyList<FrameworkRow> Rows(string root, string language, JsonObject? configDocument, CommitResolver? resolve = null)
    {
        var projects = new List<(List<string> Domains, ProjectSettings Project)>();
        void Add(string domain, ProjectSettings project)
        {
            var existing = projects.FirstOrDefault(p => p.Project.Path == project.Path);
            if (existing.Domains is null)
            {
                projects.Add((new List<string> { domain }, project));
            }
            else if (!existing.Domains.Contains(domain))
            {
                existing.Domains.Add(domain);
            }
        }

        if (configDocument is not null)
        {
            foreach (var domain in BellatrixConfig.Domains)
            {
                if (BellatrixConfig.ProjectOf(configDocument, domain) is { } project)
                {
                    Add(domain, project);
                }
            }
        }

        if (projects.Count == 0)
        {
            foreach (var candidate in ProjectDiscovery.Find(root, language))
            {
                Add(candidate.Domain, candidate.Project);
            }
        }

        var rows = new List<FrameworkRow>();
        foreach (var (domains, project) in projects)
        {
            var projectLanguage = LanguageOf(project.Path) ?? language;
            var pin = FrameworkPins.RefFor(projectLanguage) ?? "";
            var detection = Detect(root, projectLanguage, project.Path);
            rows.Add(new FrameworkRow(domains.ToArray(), project.Path, detection.Detected, pin, Status(detection, pin, resolve)));
        }

        return rows;
    }

    /// <summary>The manifest's <c>framework</c> record: the first project's detection and the language's pin.</summary>
    public static ManifestFramework Describe(string root, string language, JsonObject? configDocument)
    {
        var rows = Rows(root, language, configDocument);
        return new ManifestFramework
        {
            Detected = rows.Count > 0 ? rows[0].detected : Unknown,
            TemplatePin = FrameworkPins.RefFor(language) ?? "",
        };
    }

    /// <summary>Resolves a ref of a clone to the commit it points at (annotated tags peeled), or null.</summary>
    internal delegate string? CommitResolver(string cloneDir, string reference);

    public static string Status(FrameworkDetection detection, string? pin, CommitResolver? resolve = null)
    {
        if (string.IsNullOrEmpty(pin))
        {
            return "unknown";
        }

        switch (detection.Kind)
        {
            case "submodule":
                if (IsSha(pin))
                {
                    return detection.Sha is null ? "unknown"
                        : string.Equals(detection.Sha, pin, StringComparison.OrdinalIgnoreCase) ? "match" : "differs";
                }

                // A tag pin: the commit it names in the clone, not the tag names read from files.
                var commit = detection.CloneDir is null || detection.Sha is null
                    ? null
                    : (resolve ?? GitCommitResolver.Resolve)(detection.CloneDir, pin);
                return commit is null ? "unknown"
                    : string.Equals(commit, detection.Sha, StringComparison.OrdinalIgnoreCase) ? "match" : "differs";
            case "package":
                return detection.Version is not null && !IsSha(pin) && SameTag(detection.Version, pin) ? "match" : "unknown";
            default:
                return "unknown";
        }
    }

    public static FrameworkDetection Detect(string root, string language, string projectPath)
    {
        var projectFile = Path.Combine(root, projectPath.Replace('/', Path.DirectorySeparatorChar));
        var projectDir = Path.GetDirectoryName(projectFile)!;

        foreach (var dir in CloneCandidates(root, language, projectFile))
        {
            if (ReadGit(dir) is { } git)
            {
                var detected = "submodule@" + git.Sha + (git.Tags.Length > 0 ? "+" + string.Join("+", git.Tags) : "");
                return new FrameworkDetection("submodule", detected, git.Sha, git.Tags, null, dir);
            }
        }

        if (PackageOf(root, projectFile, projectDir) is { } package)
        {
            return new FrameworkDetection("package", $"package:{package.Id}@{package.Version}", null, Array.Empty<string>(), package.Version);
        }

        return new FrameworkDetection("unknown", Unknown, null, Array.Empty<string>(), null);
    }

    // ---------------------------------------------------------------- submodules and nested clones

    private static IEnumerable<string> CloneCandidates(string root, string language, string projectFile)
    {
        var repoName = FrameworkPins.All.TryGetValue(language, out var pin)
            ? pin.Repo.TrimEnd('/').Split('/')[^1]
            : null;

        if (repoName is not null)
        {
            foreach (var path in SubmodulePaths(root, repoName))
            {
                yield return path;
            }
        }

        if (language == "csharp" && File.Exists(projectFile))
        {
            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (Match match in CsProjectReference.Matches(File.ReadAllText(projectFile)))
            {
                var include = match.Groups["include"].Value.Replace('\\', '/');
                if (!Path.GetFileName(include).StartsWith("Bellatrix.", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var referenced = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectFile)!, include));
                for (var dir = Path.GetDirectoryName(referenced); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                {
                    var full = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase) || rootFull.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        break; // reached the repository itself (or above it): not a nested clone
                    }

                    if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")))
                    {
                        yield return dir;
                        break;
                    }
                }
            }
        }
    }

    /// <summary>Paths (as directories) of the submodules whose url names the framework repository.</summary>
    private static IEnumerable<string> SubmodulePaths(string root, string repoName)
    {
        var file = Path.Combine(root, ".gitmodules");
        if (!File.Exists(file))
        {
            yield break;
        }

        string? path = null;
        string? url = null;
        var results = new List<string>();

        void Flush()
        {
            if (path is not null && url is not null)
            {
                var normalized = url.Trim().Replace(':', '/').TrimEnd('/');
                if (normalized.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                {
                    normalized = normalized[..^4];
                }

                if (normalized.EndsWith("/" + repoName, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
                }
            }

            path = null;
            url = null;
        }

        foreach (var raw in File.ReadAllLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith("[submodule", StringComparison.Ordinal))
            {
                Flush();
            }
            else if (line.StartsWith("path", StringComparison.Ordinal) && line.Contains('='))
            {
                path = line[(line.IndexOf('=') + 1)..].Trim();
            }
            else if (line.StartsWith("url", StringComparison.Ordinal) && line.Contains('='))
            {
                url = line[(line.IndexOf('=') + 1)..].Trim();
            }
        }

        Flush();
        foreach (var result in results)
        {
            yield return result;
        }
    }

    /// <summary>The checked-out commit of a git working directory and the tags that point at it (read from the git files).</summary>
    internal static (string Sha, string[] Tags)? ReadGit(string dir)
    {
        var dotGit = Path.Combine(dir, ".git");
        string gitDir;
        if (Directory.Exists(dotGit))
        {
            gitDir = dotGit;
        }
        else if (File.Exists(dotGit))
        {
            var line = File.ReadAllLines(dotGit).FirstOrDefault(l => l.StartsWith("gitdir:", StringComparison.Ordinal));
            if (line is null)
            {
                return null;
            }

            var target = line["gitdir:".Length..].Trim();
            gitDir = Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(dir, target));
        }
        else
        {
            return null;
        }

        var headFile = Path.Combine(gitDir, "HEAD");
        if (!Directory.Exists(gitDir) || !File.Exists(headFile))
        {
            return null;
        }

        var common = gitDir;
        var commonFile = Path.Combine(gitDir, "commondir");
        if (File.Exists(commonFile))
        {
            var target = File.ReadAllText(commonFile).Trim();
            common = Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(gitDir, target));
        }

        var head = File.ReadAllText(headFile).Trim();
        string? sha = null;
        if (head.StartsWith("ref:", StringComparison.Ordinal))
        {
            sha = ResolveRef(head["ref:".Length..].Trim(), gitDir, common);
        }
        else if (IsSha(head))
        {
            sha = head.ToLowerInvariant();
        }

        return sha is null ? null : (sha, TagsAt(common, sha));
    }

    private static string? ResolveRef(string name, string gitDir, string common)
    {
        foreach (var baseDir in new[] { gitDir, common }.Distinct())
        {
            var loose = Path.Combine(baseDir, name.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(loose) && File.ReadAllText(loose).Trim() is { } value && IsSha(value))
            {
                return value.ToLowerInvariant();
            }
        }

        var packed = Path.Combine(common, "packed-refs");
        if (File.Exists(packed))
        {
            foreach (var line in File.ReadAllLines(packed))
            {
                var parts = line.Split(' ', 2);
                if (parts.Length == 2 && parts[1].Trim() == name && IsSha(parts[0]))
                {
                    return parts[0].ToLowerInvariant();
                }
            }
        }

        return null;
    }

    private static string[] TagsAt(string common, string sha)
    {
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        var tagsDir = Path.Combine(common, "refs", "tags");
        if (Directory.Exists(tagsDir))
        {
            foreach (var file in Directory.EnumerateFiles(tagsDir, "*", SearchOption.AllDirectories))
            {
                if (File.ReadAllText(file).Trim().Equals(sha, StringComparison.OrdinalIgnoreCase))
                {
                    tags.Add(Path.GetRelativePath(tagsDir, file).Replace('\\', '/'));
                }
            }
        }

        var packed = Path.Combine(common, "packed-refs");
        if (File.Exists(packed))
        {
            string? lastTag = null;
            foreach (var line in File.ReadAllLines(packed))
            {
                if (line.StartsWith('^'))
                {
                    if (lastTag is not null && line[1..].Trim().Equals(sha, StringComparison.OrdinalIgnoreCase))
                    {
                        tags.Add(lastTag); // the peeled commit of an annotated tag
                    }

                    continue;
                }

                lastTag = null;
                var parts = line.Split(' ', 2);
                if (parts.Length == 2 && parts[1].Trim().StartsWith("refs/tags/", StringComparison.Ordinal))
                {
                    lastTag = parts[1].Trim()["refs/tags/".Length..];
                    if (parts[0].Equals(sha, StringComparison.OrdinalIgnoreCase))
                    {
                        tags.Add(lastTag); // a lightweight tag
                    }
                }
            }
        }

        return tags.ToArray();
    }

    // ---------------------------------------------------------------- package references

    private static (string Id, string Version)? PackageOf(string root, string projectFile, string projectDir)
    {
        if (!File.Exists(projectFile))
        {
            return null;
        }

        var text = File.ReadAllText(projectFile);
        switch (LanguageOf(projectFile))
        {
            case "csharp":
                foreach (Match match in CsPackage.Matches(text))
                {
                    var attrs = match.Groups["attrs"].Value;
                    var id = Attribute(attrs, "Include");
                    if (id is null || !id.StartsWith("Bellatrix.", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var version = Attribute(attrs, "Version")
                                  ?? Regex.Match(match.Groups["body"].Value, @"<Version>\s*([^<\s]+)\s*</Version>").Groups[1].Value.NullIfEmpty()
                                  ?? CentralVersion(root, projectDir, id);
                    if (version is not null)
                    {
                        return (id, version);
                    }
                }

                return null;
            case "java":
                if (Path.GetFileName(projectFile) == "pom.xml")
                {
                    foreach (Match match in Regex.Matches(text, @"<dependency>(?<body>.*?)</dependency>", RegexOptions.Singleline))
                    {
                        var body = match.Groups["body"].Value;
                        if (Tag(body, "groupId") == "solutions.bellatrix" && Tag(body, "artifactId") is { } artifact
                            && Tag(body, "version") is { } version)
                        {
                            return (artifact, ResolveProperty(text, version));
                        }
                    }

                    return null;
                }

                return GradleDependency.Match(text) is { Success: true } g ? (g.Groups["artifact"].Value, g.Groups["version"].Value) : null;
            case "typescript":
                try
                {
                    using var json = JsonDocument.Parse(text);
                    foreach (var section in new[] { "dependencies", "devDependencies", "peerDependencies" })
                    {
                        if (json.RootElement.TryGetProperty(section, out var dependencies) && dependencies.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var dependency in dependencies.EnumerateObject())
                            {
                                if (dependency.Name.StartsWith("@bellatrix/", StringComparison.Ordinal) && dependency.Value.GetString() is { Length: > 0 } version)
                                {
                                    return (dependency.Name, version);
                                }
                            }
                        }
                    }
                }
                catch (JsonException)
                {
                    // An unreadable package.json is not a framework hint.
                }

                return null;
            default:
                return null;
        }
    }

    private static string? Attribute(string attrs, string name)
    {
        var match = Regex.Match(attrs, name + @"\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase);
        return match.Success && match.Groups[1].Value.Length > 0 ? match.Groups[1].Value : null;
    }

    private static string? CentralVersion(string root, string projectDir, string id)
    {
        var rootFull = Path.GetFullPath(root);
        for (var dir = Path.GetFullPath(projectDir); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            var props = Path.Combine(dir, "Directory.Packages.props");
            if (File.Exists(props))
            {
                var match = Regex.Match(File.ReadAllText(props),
                    @"<PackageVersion\b[^>]*Include\s*=\s*""" + Regex.Escape(id) + @"""[^>]*Version\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    return match.Groups[1].Value;
                }
            }

            if (string.Equals(dir.TrimEnd(Path.DirectorySeparatorChar), rootFull.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        return null;
    }

    private static string? Tag(string body, string name)
    {
        var match = Regex.Match(body, $@"<{name}>\s*([^<]+?)\s*</{name}>");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string ResolveProperty(string pom, string value)
    {
        var match = Regex.Match(value, @"^\$\{([^}]+)\}$");
        if (!match.Success)
        {
            return value;
        }

        var property = Regex.Match(pom, $@"<{Regex.Escape(match.Groups[1].Value)}>\s*([^<]+?)\s*</");
        return property.Success ? property.Groups[1].Value : value;
    }

    private static string? NullIfEmpty(this string value) => value.Length == 0 ? null : value;
}

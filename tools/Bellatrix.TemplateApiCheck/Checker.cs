namespace Bellatrix.TemplateApiCheck;

public sealed class CheckOptions
{
    public required string TemplatesDir { get; init; }

    public required Rules Rules { get; init; }

    public required Dictionary<string, PinEntry> Pins { get; init; }

    public required Dictionary<string, IFrameworkSource> Sources { get; init; }

    public List<ExceptionEntry> Exceptions { get; init; } = new();

    public string[]? Languages { get; init; }
}

public sealed class CheckResult
{
    public Dictionary<string, (PinEntry Pin, string ResolvedSha)> Pins { get; } = new();

    public List<FileReport> Files { get; } = new();

    public List<ExceptionEntry> StaleExceptions { get; } = new();

    public int Missing => Files.Sum(f => f.Missing.Count);

    public int Excepted => Files.Sum(f => f.Excepted.Count);

    public int Checked => Files.Sum(f => f.Checked);

    public int SkippedRegions => Files.Sum(f => f.SkippedRegions);
}

public static class Checker
{
    private static readonly HashSet<string> UniversalMembers = new(StringComparer.Ordinal)
    {
        "class", "length", "name", "prototype", "valueOf", "toString", "values", "keys", "ordinal", "equals", "hashCode",
        "java", "cs", "ts", "md", "json", "csproj", "xml", "yml", "yaml", "kt", "sln", "txt", "js", "py", "config",
    };

    /// <summary>0 clean; 1 unexplained missing names or stale exceptions.</summary>
    public static int ExitCodeFor(CheckResult result) => result.Missing > 0 || result.StaleExceptions.Count > 0 ? 1 : 0;

    public static CheckResult Run(CheckOptions options)
    {
        var result = new CheckResult();
        var checkedLanguages = options.Rules.Languages.Keys
            .Where(l => options.Languages is null || options.Languages.Contains(l))
            .OrderBy(l => l, StringComparer.Ordinal).ToList();

        foreach (var language in checkedLanguages)
        {
            var rules = options.Rules.Languages[language];
            if (!options.Sources.TryGetValue(language, out var source) || !options.Pins.TryGetValue(language, out var pin))
            {
                throw new InvalidOperationException($"No framework source or pin for language '{language}'.");
            }

            result.Pins[language] = (pin, source.ResolvedSha);
            var indexes = IndexBuilder.BuildPerDomain(language, rules, source);
            var extractor = ReferenceExtractor.For(language, rules);

            var languageDir = Path.Combine(options.TemplatesDir, "lang", language);
            if (!Directory.Exists(languageDir))
            {
                continue;
            }

            var docs = Directory.GetFiles(languageDir, "*.md", SearchOption.AllDirectories)
                .Select(p => (Relative: Path.GetRelativePath(options.TemplatesDir, p).Replace('\\', '/'), Path: p))
                .OrderBy(t => t.Relative, StringComparer.Ordinal)
                .Select(t => (t.Relative, Doc: TemplateDocument.Parse(File.ReadAllText(t.Path), options.Rules.Negative)))
                .ToList();

            // names the examples declare themselves (page objects, helpers): user code, never framework API
            var declared = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, doc) in docs)
            {
                foreach (var block in doc.Blocks.Where(b => rules.Fences.Contains(b.Lang, StringComparer.OrdinalIgnoreCase)))
                {
                    var code = TemplateDocument.NeutralisePlaceholders(string.Join('\n', block.Lines));
                    declared.UnionWith(extractor.Declared(CodeText.Strip(code, blankStrings: true)));
                }

                // a table row "Components/WinUiComboBox.cs | ComboBox | ..." declares the reader's own class
                foreach (var span in doc.Spans)
                {
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(span.Text, @"([A-Za-z_]\w*)\.(?:cs|java|ts)\b"))
                    {
                        declared.Add(m.Groups[1].Value);
                    }
                }
            }

            foreach (var (relative, doc) in docs)
            {
                var domain = relative.Split('/')[2];
                if (!indexes.TryGetValue(domain, out var index))
                {
                    continue;
                }

                var references = new List<Reference>();
                extractor.Domain = domain;
                foreach (var block in doc.Blocks.Where(b => !b.Skipped && rules.Fences.Contains(b.Lang, StringComparer.OrdinalIgnoreCase)))
                {
                    var code = TemplateDocument.NeutralisePlaceholders(TemplateDocument.CodeOf(block));
                    references.AddRange(extractor.Extract(CodeText.Strip(code, false), CodeText.Strip(code, true), block.StartLine));
                }

                foreach (var span in doc.Spans)
                {
                    var text = TemplateDocument.NeutralisePlaceholders(span.Text);
                    references.AddRange(extractor.Extract(text, CodeText.Strip(text, true), span.Line)
                        .Where(r => r.Shape != RefShape.BaseType // prose names the reader's own classes ("class BigCartPage extends CartPage")
                                    && !(r.Shape == RefShape.Attribute && language != "csharp"))); // '@Name' in prose is an XPath attribute, not an annotation
                }

                result.Files.Add(Resolve(relative, language, domain, doc, references, index, rules, declared, options.Exceptions));
            }
        }

        foreach (var exception in options.Exceptions.Where(e => checkedLanguages.Contains(e.Language)))
        {
            var used = result.Files.Any(f => f.Language == exception.Language && (exception.File == "*" || f.File == exception.File)
                                             && f.Excepted.Any(m => m.Name == exception.Name));
            if (!used)
            {
                result.StaleExceptions.Add(exception);
            }
        }

        result.Files.RemoveAll(f => f.Missing.Count == 0 && f.Excepted.Count == 0 && f.Checked == 0 && f.SkippedRegions == 0);
        return result;
    }

    private static FileReport Resolve(
        string file, string language, string domain, TemplateDocument doc, List<Reference> references, ApiIndex index,
        LanguageRules rules, HashSet<string> declared, List<ExceptionEntry> exceptions)
    {
        var report = new FileReport { File = file, Language = language, Domain = domain, SkippedRegions = doc.SkippedRegions };
        var seen = new Dictionary<(string, RefShape), (Reference First, int Count, bool Missing)>();
        foreach (var reference in references)
        {
            var verdict = Evaluate(reference, index, rules, declared);
            if (verdict == Verdict.Ignore)
            {
                continue;
            }

            var key = (Display(reference), reference.Shape);
            seen[key] = seen.TryGetValue(key, out var entry)
                ? (entry.First, entry.Count + 1, entry.Missing)
                : (reference, 1, verdict == Verdict.Missing);
        }

        report.Checked = seen.Count;
        foreach (var ((name, shape), (first, count, missing)) in seen.OrderBy(s => s.Value.First.Line).ThenBy(s => s.Key.Item1, StringComparer.Ordinal))
        {
            if (!missing)
            {
                continue;
            }

            var entry = new MissingName(name, ShapeName(shape), first.Line, first.Snippet, count);
            var excepted = exceptions.Any(e => e.Language == language && (e.File == "*" || e.File == file) && e.Name == name);
            (excepted ? report.Excepted : report.Missing).Add(entry);
        }

        return report;
    }

    private enum Verdict { Ignore, Ok, Missing }

    private static string Display(Reference r) => r.Shape switch
    {
        RefShape.TypeMember => r.Qualifier + "." + r.Name,
        RefShape.ImportedName => r.Name + " (from " + r.Qualifier + ")",
        _ => r.Name,
    };

    private static string ShapeName(RefShape shape) => shape switch
    {
        RefShape.Namespace => "namespace",
        RefShape.ModuleSpecifier => "module",
        RefShape.ImportedName => "imported-name",
        RefShape.JavaImport => "java-import",
        RefShape.TypeArgument => "type-argument",
        RefShape.Attribute => "attribute",
        RefShape.BaseType => "base-type",
        RefShape.TypeMember => "type-member",
        RefShape.AppMember => "app-member",
        _ => "member-family",
    };

    private static Verdict Evaluate(Reference r, ApiIndex index, LanguageRules rules, HashSet<string> declared)
    {
        bool Exempt(string name) => declared.Contains(name) || rules.ThirdPartySet.Contains(name);
        Verdict Of(bool ok) => ok ? Verdict.Ok : Verdict.Missing;

        switch (r.Shape)
        {
            case RefShape.Namespace:
                return Of(index.Namespaces.Contains(r.Name) || index.FullTypeNames.Contains(r.Name));

            case RefShape.JavaImport:
                return Of(JavaImportExists(r, index));

            case RefShape.ModuleSpecifier:
                return index.Modules is null ? Verdict.Ignore : Of(index.Modules.Resolve(r.Name) is not null);

            case RefShape.ImportedName:
                var module = index.Modules?.Resolve(r.Qualifier!);
                return module is null ? Verdict.Ignore : Of(module.Open || module.Names.Contains(r.Name));

            case RefShape.TypeArgument or RefShape.BaseType or RefShape.Attribute:
                return Of(Exempt(r.Name) || index.HasTypeOrValue(r.Name) || index.HasType(r.Name + "Attribute"));

            case RefShape.TypeMember:
                if (Exempt(r.Qualifier!) || !index.HasType(r.Qualifier!) || rules.AppTypes.Contains(r.Qualifier!))
                {
                    return Verdict.Ignore;
                }

                return Of(UniversalMembers.Contains(r.Name) || index.TypeHasMember(r.Qualifier!, r.Name) || index.HasType(r.Name) || index.ExtensionMembers.Contains(r.Name));

            case RefShape.AppMember:
                var appMembers = rules.AppTypes.Where(index.HasType).ToList();
                return appMembers.Count == 0
                    ? Verdict.Ignore
                    : Of(Exempt(r.Name) || appMembers.Any(t => index.TypeHasMember(t, r.Name)));

            default:
                return Of(Exempt(r.Name) || index.Members.Contains(r.Name) || index.Values.Contains(r.Name));
        }
    }

    private static bool JavaImportExists(Reference r, ApiIndex index)
    {
        switch (r.Qualifier)
        {
            case "wildcard":
                return index.Namespaces.Contains(r.Name) || index.FullTypeNames.Contains(r.Name);
            case "static":
                if (index.FullTypeNames.Contains(r.Name))
                {
                    return true; // import static a.B.*  (or a static nested type)
                }

                var dot = r.Name.LastIndexOf('.');
                if (dot < 0)
                {
                    return false;
                }

                var owner = r.Name[..dot];
                return index.FullTypeNames.Contains(owner) && index.TypeHasMember(owner[(owner.LastIndexOf('.') + 1)..], r.Name[(dot + 1)..]);
            default:
                return index.FullTypeNames.Contains(r.Name);
        }
    }
}

/// <summary>Builds the per-domain indexes of one framework from its pinned source.</summary>
public static class IndexBuilder
{
    public static Dictionary<string, ApiIndex> BuildPerDomain(string language, LanguageRules rules, IFrameworkSource source)
    {
        var all = source.ListFiles();
        bool Usable(string path) => path.EndsWith(rules.SourceExtension, StringComparison.Ordinal)
                                    && !path.EndsWith(".d.ts", StringComparison.Ordinal)
                                    && !rules.ExcludePaths.Any(e => path.Contains(e, StringComparison.Ordinal));

        IReadOnlyDictionary<string, string> manifestsAndSources = language == "typescript"
            ? source.ReadFiles(all.Where(p => !p.Contains("node_modules/") && !p.StartsWith("example/", StringComparison.Ordinal)
                                              && (p.EndsWith("/package.json", StringComparison.Ordinal) || (Usable(p) && p.Contains("/src/", StringComparison.Ordinal)))))
            : new Dictionary<string, string>();

        var perPrefix = new Dictionary<string, ApiIndex>(StringComparer.Ordinal);
        ApiIndex ForPrefix(string prefix)
        {
            if (perPrefix.TryGetValue(prefix, out var cached))
            {
                return cached;
            }

            var paths = all.Where(p => p.StartsWith(prefix + "/", StringComparison.Ordinal) && Usable(p)).ToList();
            var files = language == "typescript"
                ? paths.Where(manifestsAndSources.ContainsKey).ToDictionary(p => p, p => manifestsAndSources[p])
                : source.ReadFiles(paths).ToDictionary(f => f.Key, f => f.Value);
            return perPrefix[prefix] = language switch
            {
                "csharp" => CSharpIndexer.Build(files),
                "java" => JavaIndexer.Build(files),
                _ => TypeScriptIndexer.Build(manifestsAndSources, files),
            };
        }

        var result = new Dictionary<string, ApiIndex>(StringComparer.Ordinal);
        foreach (var (domain, prefixes) in rules.Domains)
        {
            var merged = new ApiIndex();
            foreach (var prefix in prefixes)
            {
                merged.Merge(ForPrefix(prefix));
            }

            result[domain] = merged;
        }

        return result;
    }
}

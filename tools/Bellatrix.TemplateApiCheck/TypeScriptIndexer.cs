using System.Text.RegularExpressions;

namespace Bellatrix.TemplateApiCheck;

/// <summary>Resolves <c>@scope/package[/subpath]</c> specifiers to the names the module exports (package.json + index files).</summary>
public sealed class TsModuleResolver
{
    private readonly Dictionary<string, string> _files;
    private readonly List<(string Name, string Dir, Dictionary<string, string> Exports)> _packages = new();
    private readonly Dictionary<string, ModuleExports> _cache = new(StringComparer.Ordinal);

    public sealed record ModuleExports(HashSet<string> Names, bool Open);

    public TsModuleResolver(IReadOnlyDictionary<string, string> files)
    {
        _files = new Dictionary<string, string>(files, StringComparer.Ordinal);
        foreach (var (path, text) in files.Where(f => f.Key.EndsWith("package.json", StringComparison.Ordinal)))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(text);
                if (!doc.RootElement.TryGetProperty("name", out var nameEl) || nameEl.GetString() is not { } name)
                {
                    continue;
                }

                var exports = new Dictionary<string, string>(StringComparer.Ordinal);
                if (doc.RootElement.TryGetProperty("exports", out var ex) && ex.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    foreach (var prop in ex.EnumerateObject())
                    {
                        var target = Target(prop.Value);
                        if (target is not null)
                        {
                            exports[prop.Name] = target;
                        }
                    }
                }

                var dir = path.Contains('/') ? path[..path.LastIndexOf('/')] : string.Empty;
                _packages.Add((name, dir, exports));
            }
            catch (System.Text.Json.JsonException)
            {
                // not a package manifest we can read
            }
        }
    }

    private static string? Target(System.Text.Json.JsonElement value)
    {
        if (value.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return value.GetString();
        }

        if (value.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            foreach (var key in new[] { "import", "types", "default", "require" })
            {
                if (value.TryGetProperty(key, out var inner) && Target(inner) is { } t)
                {
                    return t;
                }
            }
        }

        return null;
    }

    /// <summary>null when the package or the subpath does not exist.</summary>
    public ModuleExports? Resolve(string specifier)
    {
        var package = _packages.Where(p => specifier == p.Name || specifier.StartsWith(p.Name + "/", StringComparison.Ordinal))
            .OrderByDescending(p => p.Name.Length).Cast<(string Name, string Dir, Dictionary<string, string> Exports)?>().FirstOrDefault();
        if (package is null)
        {
            return null;
        }

        var sub = specifier.Length == package.Value.Name.Length ? "." : "./" + specifier[(package.Value.Name.Length + 1)..];
        string? file = null;
        if (package.Value.Exports.TryGetValue(sub, out var target))
        {
            file = Combine(package.Value.Dir, target);
        }
        else if (package.Value.Exports.Count == 0)
        {
            var baseDir = sub == "." ? "src" : "src/" + sub[2..];
            file = new[] { Combine(package.Value.Dir, baseDir + "/index.ts"), Combine(package.Value.Dir, baseDir + ".ts") }.FirstOrDefault(_files.ContainsKey);
        }

        return file is not null && _files.ContainsKey(file) ? ExportsOf(file, new HashSet<string>(StringComparer.Ordinal)) : null;
    }

    private static string Combine(string dir, string relative)
    {
        var parts = new List<string>(dir.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var segment in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }
            }
            else
            {
                parts.Add(segment);
            }
        }

        return string.Join('/', parts);
    }

    private ModuleExports ExportsOf(string file, HashSet<string> visiting)
    {
        if (_cache.TryGetValue(file, out var cached))
        {
            return cached;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var open = false;
        if (!visiting.Add(file))
        {
            return new ModuleExports(names, false);
        }

        var text = CodeText.Strip(_files[file], blankStrings: false);
        foreach (Match m in TypeScriptIndexer.DeclRx.Matches(text))
        {
            names.Add(m.Groups["name"].Value);
        }

        foreach (Match m in TypeScriptIndexer.NamedExportRx.Matches(text))
        {
            var from = m.Groups["from"].Success ? m.Groups["from"].Value : null;
            foreach (var item in m.Groups["names"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = Regex.Split(item.Trim(), @"\s+as\s+");
                var exported = parts[^1].Trim().Replace("type ", string.Empty).Trim();
                if (exported.Length > 0)
                {
                    names.Add(exported);
                }
            }
        }

        foreach (Match m in TypeScriptIndexer.StarExportRx.Matches(text))
        {
            if (m.Groups["alias"].Success)
            {
                names.Add(m.Groups["alias"].Value);
                continue;
            }

            var spec = m.Groups["from"].Value;
            if (!spec.StartsWith('.'))
            {
                open = true;
                continue;
            }

            var dir = file.Contains('/') ? file[..file.LastIndexOf('/')] : string.Empty;
            var relative = Regex.Replace(spec, @"\.(js|ts)$", string.Empty);
            var target = new[] { Combine(dir, relative + ".ts"), Combine(dir, relative + "/index.ts") }.FirstOrDefault(_files.ContainsKey);
            if (target is not null)
            {
                var inner = ExportsOf(target, visiting);
                names.UnionWith(inner.Names);
                open |= inner.Open;
            }
        }

        var result = new ModuleExports(names, open);
        _cache[file] = result;
        return result;
    }
}

/// <summary>Exported names and class members of TypeScript sources (a scanner: <c>export …</c> declarations and class bodies).</summary>
public static class TypeScriptIndexer
{
    internal static readonly Regex DeclRx = new(
        @"\bexport\s+(?:declare\s+)?(?:default\s+)?(?:abstract\s+)?(?:async\s+)?(?<kind>class|interface|enum|type|function|const|let|var|namespace)\s+(?<name>[A-Za-z_$][\w$]*)",
        RegexOptions.Compiled);

    internal static readonly Regex NamedExportRx = new(
        @"\bexport\s*(?:type\s*)?\{(?<names>[^}]*)\}\s*(?:from\s*['""](?<from>[^'""]+)['""])?",
        RegexOptions.Compiled);

    internal static readonly Regex StarExportRx = new(
        @"\bexport\s+(?:type\s+)?\*\s*(?:as\s+(?<alias>[\w$]+)\s*)?from\s*['""](?<from>[^'""]+)['""]",
        RegexOptions.Compiled);

    private static readonly Regex DecoratorRx = new(@"@[A-Za-z_$][\w$.]*(\s*\([^)]*\))?", RegexOptions.Compiled);
    private static readonly Regex IdentRx = new(@"[A-Za-z_$][\w$]*", RegexOptions.Compiled);

    private static readonly HashSet<string> MemberModifiers = new(StringComparer.Ordinal)
    {
        "public", "protected", "static", "readonly", "abstract", "override", "async", "declare", "accessor", "export", "default",
    };

    public static ApiIndex Build(IReadOnlyDictionary<string, string> allFiles, IEnumerable<KeyValuePair<string, string>> scopedFiles)
    {
        var index = new ApiIndex { Modules = new TsModuleResolver(allFiles) };
        foreach (var (_, raw) in scopedFiles)
        {
            var text = CodeText.Strip(raw, blankStrings: true);
            foreach (Match decl in DeclRx.Matches(text))
            {
                var kind = decl.Groups["kind"].Value;
                var name = decl.Groups["name"].Value;
                switch (kind)
                {
                    case "function" or "const" or "let" or "var":
                        index.Values.Add(name);
                        break;
                    case "type":
                        index.AddType(new ApiType(name, string.Empty, ApiTypeKind.Interface));
                        break;
                    case "namespace":
                        index.AddType(ReadNamespace(text, decl, name));
                        break;
                    default:
                        index.AddType(ReadType(text, decl, kind, name));
                        break;
                }
            }
        }

        foreach (var file in scopedFiles)
        {
            var text = CodeText.Strip(file.Value, blankStrings: true);
            foreach (Match m in NamedExportRx.Matches(text).Where(x => !x.Groups["from"].Success))
            {
                foreach (var item in m.Groups["names"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var exported = Regex.Split(item.Trim(), @"\s+as\s+")[^1].Trim();
                    if (IdentRx.IsMatch(exported) && !index.HasType(exported))
                    {
                        index.Values.Add(exported); // a function/constant (decorator, helper) exported by name
                    }
                }
            }
        }

        return index;
    }

    /// <summary>A TypeScript namespace is a bag of exported functions/constants/classes (Assert.areEqual).</summary>
    private static ApiType ReadNamespace(string text, Match decl, string name)
    {
        var type = new ApiType(name, string.Empty, ApiTypeKind.Class);
        var open = text.IndexOf('{', decl.Index + decl.Length);
        if (open < 0)
        {
            return type;
        }

        var close = CodeText.Match(text, open, text.Length);
        foreach (Match m in DeclRx.Matches(text[open..close]))
        {
            type.Members.Add(m.Groups["name"].Value);
        }

        return type;
    }

    private static ApiType ReadType(string text, Match decl, string kind, string name)
    {
        var type = new ApiType(name, string.Empty, kind switch
        {
            "interface" => ApiTypeKind.Interface,
            "enum" => ApiTypeKind.Enum,
            _ => ApiTypeKind.Class,
        });

        var open = text.IndexOf('{', decl.Index + decl.Length);
        if (open < 0)
        {
            return type;
        }

        var header = text[(decl.Index + decl.Length)..open];
        var heritage = header;
        string previous;
        do
        {
            previous = heritage;
            heritage = Regex.Replace(heritage, "<[^<>]*>", string.Empty);
        }
        while (heritage != previous);

        foreach (var part in Regex.Split(heritage, @"\b(?:extends|implements)\b|,").Skip(1))
        {
            var simple = part.Trim().Split('.').LastOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(simple) && IdentRx.IsMatch(simple))
            {
                type.Bases.Add(simple);
            }
        }

        var close = CodeText.Match(text, open, text.Length);
        if (kind == "enum")
        {
            foreach (var part in text[(open + 1)..close].Split(','))
            {
                var ident = IdentRx.Match(part);
                if (ident.Success)
                {
                    type.Members.Add(ident.Value);
                }
            }

            return type;
        }

        foreach (var member in CodeText.SplitBody(text, open + 1, close))
        {
            var clean = DecoratorRx.Replace(member.Header, " ").Trim();
            if (clean.Length == 0 || clean.Contains('#') || Regex.IsMatch(clean, @"\bprivate\b"))
            {
                continue;
            }

            var tokens = IdentRx.Matches(clean).Select(m => m.Value).ToList();
            var i = 0;
            while (i < tokens.Count && MemberModifiers.Contains(tokens[i]))
            {
                i++;
            }

            if (i + 1 < tokens.Count && tokens[i] is "get" or "set" && Regex.IsMatch(clean, @"\b" + tokens[i] + @"\s+" + Regex.Escape(tokens[i + 1]) + @"\s*[(<]"))
            {
                i++;
            }

            if (i >= tokens.Count || tokens[i] == "constructor")
            {
                continue;
            }

            type.Members.Add(tokens[i]);
        }

        return type;
    }
}

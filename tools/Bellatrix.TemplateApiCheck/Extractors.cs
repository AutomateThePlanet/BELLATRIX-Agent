using System.Text.RegularExpressions;

namespace Bellatrix.TemplateApiCheck;

/// <summary>Finds the framework-shaped names in one code snippet. Everything outside the checked shapes is ignored.</summary>
public abstract class ReferenceExtractor
{
    protected static readonly Regex PlaceholderRx = new(@"\{(?:project\.[\w.]+|testCasesDir)\}", RegexOptions.Compiled);

    protected ReferenceExtractor(LanguageRules rules) => Rules = rules;

    protected LanguageRules Rules { get; }

    /// <summary>Domain of the template being read: selects the domain-only member families.</summary>
    public string? Domain { get; set; }

    public static ReferenceExtractor For(string language, LanguageRules rules) => language switch
    {
        "csharp" => new CSharpExtractor(rules),
        "java" => new JavaExtractor(rules),
        "typescript" => new TypeScriptExtractor(rules),
        _ => throw new ArgumentException("Unknown language " + language),
    };

    /// <summary>Names the snippet declares itself (user code in an example): exempt from the check.</summary>
    public abstract IEnumerable<string> Declared(string blanked);

    /// <param name="noComments">snippet without comments, string contents kept (import specifiers)</param>
    /// <param name="blanked">snippet without comments and without string contents</param>
    /// <param name="baseLine">1-based line of the snippet's first line</param>
    public IEnumerable<Reference> Extract(string noComments, string blanked, int baseLine)
    {
        _display = noComments.Length == blanked.Length ? noComments : blanked;
        return ExtractCore(noComments, blanked, baseLine).ToList();
    }

    protected abstract IEnumerable<Reference> ExtractCore(string noComments, string blanked, int baseLine);

    protected static int LineOf(string text, int index, int baseLine)
    {
        var line = baseLine;
        for (var i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private string _display = "";

    /// <summary>The line around <paramref name="index"/>, from the snippet with its strings (the offsets match the blanked text).</summary>
    protected string SnippetAt(string blankedText, int index)
    {
        var text = _display.Length == blankedText.Length ? _display : blankedText;
        var start = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        var end = text.IndexOf('\n', index);
        var line = (end < 0 ? text[start..] : text[start..end]).Trim();
        return line.Length > 120 ? line[..120] : line;
    }

    protected static string SimpleName(string typeText)
    {
        var text = typeText.Trim();
        var generic = text.IndexOf('<');
        if (generic >= 0)
        {
            text = text[..generic];
        }

        text = text.TrimEnd('?', '[', ']').Trim();
        var dot = text.LastIndexOf('.');
        return dot >= 0 ? text[(dot + 1)..] : text;
    }

    protected static bool LooksLikeTypeParameter(string name) => Regex.IsMatch(name, @"^T([A-Z]\w*)?$") || name.Length == 1;

    protected static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var current = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (c is '<' or '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is '>' or ')' or ']' or '}')
            {
                depth--;
            }

            if (c == separator && depth == 0)
            {
                parts.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        parts.Add(current.ToString());
        return parts;
    }

    protected IEnumerable<Reference> Families(string blanked, int baseLine, Regex callRx)
    {
        foreach (Match m in callRx.Matches(blanked))
        {
            var name = m.Groups["name"].Value;
            if (Rules.IsFamily(name, Domain))
            {
                yield return new Reference(name, RefShape.MemberFamily, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
            }
        }
    }

    protected IEnumerable<Reference> TypeMembers(string blanked, int baseLine, Regex memberRx)
    {
        foreach (Match m in memberRx.Matches(blanked))
        {
            yield return new Reference(m.Groups["member"].Value, RefShape.TypeMember, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index), m.Groups["type"].Value);
        }
    }
}

public sealed class CSharpExtractor : ReferenceExtractor
{
    private static readonly Regex DeclTypeRx = new(@"\b(?:class|interface|enum|struct|record)\s+(?<n>\w+)", RegexOptions.Compiled);
    private static readonly Regex DeclMemberRx = new(
        @"\b(?:public|private|protected|internal|static|override|virtual|abstract|async|sealed|partial|readonly|const)\s+(?:[\w<>\[\],.?()\s]+?\s+)?(?<n>\w+)\s*(?:\(|=>|\{|=|;)",
        RegexOptions.Compiled);
    private static readonly Regex EnumBodyRx = new(@"\benum\s+\w+\s*\{(?<body>[^}]*)\}", RegexOptions.Compiled);
    private static readonly Regex IdentRx = new(@"[A-Za-z_]\w*", RegexOptions.Compiled);
    private static readonly Regex UsingRx = new(@"^\s*using\s+(?:static\s+)?(?<ns>[A-Za-z_][\w.]*)\s*;", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex FactoryRx = new(@"\b(?<name>Create(?:All)?By\w+)\s*<\s*(?<args>[^()]+?)\s*>\s*\(", RegexOptions.Compiled);
    private static readonly Regex CallRx = new(@"(?<![\w])(?<name>[A-Z]\w*)\s*(?:<[^<>()]*(?:<[^<>()]*>)?[^<>()]*>)?\s*\(", RegexOptions.Compiled);
    private static readonly Regex AttrLineRx = new(@"^[ \t]*\[(?<body>[^\]\n]*)\]", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex BaseRx = new(@"\b(?:class|struct|interface|record)\s+\w+(?:\s*<[^>{]*>)?\s*(?:\([^)]*\))?\s*:\s*(?<list>[^{\n]+?)\s*(?:\bwhere\b|\{|$)", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex TypeMemberRx = new(@"(?<![\w.])(?<type>[A-Z]\w*)\.(?<member>[A-Z]\w*)\b", RegexOptions.Compiled);
    private static readonly Regex AppRx = new(@"(?<![\w.])App\.(?<member>[A-Z]\w*)", RegexOptions.Compiled);

    public CSharpExtractor(LanguageRules rules) : base(rules)
    {
    }

    public override IEnumerable<string> Declared(string blanked)
    {
        foreach (Match m in DeclTypeRx.Matches(blanked))
        {
            yield return m.Groups["n"].Value;
        }

        foreach (Match m in DeclMemberRx.Matches(blanked))
        {
            yield return m.Groups["n"].Value;
        }

        foreach (Match m in EnumBodyRx.Matches(blanked))
        {
            foreach (Match id in IdentRx.Matches(m.Groups["body"].Value))
            {
                yield return id.Value;
            }
        }
    }

    protected override IEnumerable<Reference> ExtractCore(string noComments, string blanked, int baseLine)
    {
        foreach (Match m in UsingRx.Matches(noComments))
        {
            var ns = m.Groups["ns"].Value;
            if (ns == Rules.RootPrefix || ns.StartsWith(Rules.RootPrefix + ".", StringComparison.Ordinal))
            {
                yield return new Reference(ns, RefShape.Namespace, LineOf(noComments, m.Index, baseLine), SnippetAt(noComments, m.Index));
            }
        }

        foreach (Match m in FactoryRx.Matches(blanked))
        {
            var line = LineOf(blanked, m.Index, baseLine);
            foreach (var arg in SplitTopLevel(m.Groups["args"].Value, ','))
            {
                var name = SimpleName(arg);
                if (name.Length > 0 && !LooksLikeTypeParameter(name) && IdentRx.IsMatch(name))
                {
                    yield return new Reference(name, RefShape.TypeArgument, line, SnippetAt(blanked, m.Index));
                }
            }
        }

        foreach (var reference in Families(blanked, baseLine, CallRx))
        {
            yield return reference;
        }

        foreach (Match m in AttrLineRx.Matches(blanked))
        {
            foreach (var part in SplitTopLevel(m.Groups["body"].Value, ','))
            {
                var text = part.Trim();
                var colon = text.IndexOf(':');
                if (colon > 0 && !text.Contains('('))
                {
                    text = text[(colon + 1)..].Trim();
                }
                else if (colon > 0 && colon < text.IndexOf('('))
                {
                    text = text[(colon + 1)..].Trim();
                }

                var name = IdentRx.Match(text);
                if (name.Success && char.IsUpper(name.Value[0]) && text.StartsWith(name.Value, StringComparison.Ordinal))
                {
                    yield return new Reference(SimpleName(Regex.Match(text, @"^[\w.]+").Value), RefShape.Attribute, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
                }
            }
        }

        foreach (Match m in BaseRx.Matches(blanked))
        {
            foreach (var part in SplitTopLevel(m.Groups["list"].Value, ','))
            {
                var name = SimpleName(part);
                if (name.Length > 0 && IdentRx.IsMatch(name) && !LooksLikeTypeParameter(name))
                {
                    yield return new Reference(name, RefShape.BaseType, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
                }
            }
        }

        foreach (var reference in TypeMembers(blanked, baseLine, TypeMemberRx))
        {
            yield return reference;
        }

        foreach (Match m in AppRx.Matches(blanked))
        {
            yield return new Reference(m.Groups["member"].Value, RefShape.AppMember, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
        }
    }
}

public sealed class JavaExtractor : ReferenceExtractor
{
    private static readonly Regex DeclTypeRx = new(@"(?:@interface|\bclass|\binterface|\benum|\brecord)\s+(?<n>\w+)", RegexOptions.Compiled);
    private static readonly Regex DeclMemberRx = new(
        @"\b(?:public|private|protected|static|final|abstract|default|synchronized)\s+(?:[\w<>\[\],.?\s]+?\s+)?(?<n>\w+)\s*(?:\(|=|;)",
        RegexOptions.Compiled);
    private static readonly Regex PlainMethodRx = new(@"\b(?:void|[A-Z]\w*(?:<[^>]*>)?)\s+(?<n>\w+)\s*\([^)]*\)\s*(?:throws[\w\s,.]+)?\{", RegexOptions.Compiled);
    private static readonly Regex EnumBodyRx = new(@"\benum\s+\w+\s*\{(?<body>[^}]*)\}", RegexOptions.Compiled);
    private static readonly Regex IdentRx = new(@"[A-Za-z_]\w*", RegexOptions.Compiled);
    private static readonly Regex ImportRx = new(@"^\s*import\s+(?<static>static\s+)?(?<name>[A-Za-z_][\w.]*?)(?<star>\.\*)?\s*;", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex ClassLiteralRx = new(@"(?<![\w.])(?<name>[A-Z]\w*)\.class\b", RegexOptions.Compiled);
    private static readonly Regex CreateCallRx = new(@"\b(?:by[A-Z]\w*|createBy\w+|allBy[A-Z]\w*)\s*\(", RegexOptions.Compiled);
    private static readonly Regex CallRx = new(@"(?<![\w])(?<name>[a-z]\w*)\s*\(", RegexOptions.Compiled);
    private static readonly Regex AnnotationRx = new(@"^[ \t]*@(?<name>[A-Z][\w.]*)", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex HeritageRx = new(@"\b(?:class|interface|enum|record)\s+\w+(?:\s*<[^>{]*>)?[^{;]*?\b(?:extends|implements)\s+(?<list>[^{;]+)", RegexOptions.Compiled);
    private static readonly Regex TypeMemberRx = new(@"(?<![\w.])(?<type>[A-Z]\w*)\.(?<member>[A-Za-z_]\w*)\b", RegexOptions.Compiled);
    private static readonly Regex AppRx = new(@"\bapp\(\)\s*\.\s*(?<member>[a-z]\w*)", RegexOptions.Compiled);

    public JavaExtractor(LanguageRules rules) : base(rules)
    {
    }

    public override IEnumerable<string> Declared(string blanked)
    {
        foreach (Match m in DeclTypeRx.Matches(blanked))
        {
            yield return m.Groups["n"].Value;
        }

        foreach (Match m in DeclMemberRx.Matches(blanked))
        {
            yield return m.Groups["n"].Value;
        }

        foreach (Match m in PlainMethodRx.Matches(blanked))
        {
            yield return m.Groups["n"].Value;
        }

        foreach (Match m in EnumBodyRx.Matches(blanked))
        {
            foreach (Match id in IdentRx.Matches(m.Groups["body"].Value))
            {
                yield return id.Value;
            }
        }
    }

    protected override IEnumerable<Reference> ExtractCore(string noComments, string blanked, int baseLine)
    {
        foreach (Match m in ImportRx.Matches(noComments))
        {
            var name = m.Groups["name"].Value;
            if (name.StartsWith(Rules.RootPrefix, StringComparison.Ordinal))
            {
                var qualifier = m.Groups["static"].Success ? "static" : m.Groups["star"].Success ? "wildcard" : null;
                yield return new Reference(name, RefShape.JavaImport, LineOf(noComments, m.Index, baseLine), SnippetAt(noComments, m.Index), qualifier);
            }
        }

        foreach (Match m in ClassLiteralRx.Matches(blanked))
        {
            var lineStart = blanked.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
            var lineEnd = blanked.IndexOf('\n', m.Index);
            var line = lineEnd < 0 ? blanked[lineStart..] : blanked[lineStart..lineEnd];
            if (CreateCallRx.IsMatch(line) && !LooksLikeTypeParameter(m.Groups["name"].Value))
            {
                yield return new Reference(m.Groups["name"].Value, RefShape.TypeArgument, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
            }
        }

        foreach (var reference in Families(blanked, baseLine, CallRx))
        {
            yield return reference;
        }

        foreach (Match m in AnnotationRx.Matches(blanked))
        {
            var name = SimpleName(m.Groups["name"].Value);
            if (name != "interface")
            {
                yield return new Reference(name, RefShape.Attribute, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
            }
        }

        foreach (Match m in HeritageRx.Matches(blanked))
        {
            foreach (var part in SplitTopLevel(Regex.Replace(m.Groups["list"].Value, @"\b(?:extends|implements)\b", ","), ','))
            {
                var name = SimpleName(part);
                if (name.Length > 0 && IdentRx.IsMatch(name) && !LooksLikeTypeParameter(name))
                {
                    yield return new Reference(name, RefShape.BaseType, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
                }
            }
        }

        foreach (var reference in TypeMembers(blanked, baseLine, TypeMemberRx))
        {
            yield return reference;
        }

        foreach (Match m in AppRx.Matches(blanked))
        {
            yield return new Reference(m.Groups["member"].Value, RefShape.AppMember, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
        }
    }
}

public sealed class TypeScriptExtractor : ReferenceExtractor
{
    private static readonly Regex DeclRx = new(@"\b(?:class|interface|enum|type|function|const|let|var|namespace)\s+(?<n>[A-Za-z_$][\w$]*)", RegexOptions.Compiled);
    private static readonly Regex MemberDeclRx = new(@"^[ \t]*(?:(?:public|private|protected|static|readonly|async|abstract|override|get|set)\s+)*(?<n>[A-Za-z_$][\w$]*)\s*[(<:=?!]", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex ImportRx = new(@"\bimport\s+(?:type\s+)?(?:(?<default>[\w$]+)\s*,?\s*)?(?:\{(?<names>[^}]*)\}\s*)?(?:from\s*)?['""](?<spec>[^'""]+)['""]", RegexOptions.Compiled);
    private static readonly Regex CreateRx = new(@"\bcreate\(\s*(?<name>[A-Z]\w*)\s*\)", RegexOptions.Compiled);
    private static readonly Regex CallRx = new(@"(?<![\w$])(?<name>[a-z]\w*)\s*(?:<[^<>()]*>)?\s*\(", RegexOptions.Compiled);
    private static readonly Regex DecoratorRx = new(@"^[ \t]*@(?<name>[A-Z][\w$]*)", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex HeritageRx = new(@"\bclass\s+[\w$]+(?:\s*<[^{]*?>)?\s+(?:extends\s+(?<ext>[\w$.]+)(?:\s*<[^{]*?>)?)?(?:\s*implements\s+(?<impl>[^{]+))?\s*\{", RegexOptions.Compiled);
    private static readonly Regex TypeMemberRx = new(@"(?<![\w$.])(?<type>[A-Z]\w*)\.(?<member>[A-Za-z_]\w*)\b", RegexOptions.Compiled);
    private static readonly Regex AppRx = new(@"(?<![\w$.])(?:this\.)?app\.(?<member>[A-Za-z_]\w*)|\bthis\.app\.(?<member2>[A-Za-z_]\w*)", RegexOptions.Compiled);
    private static readonly Regex IdentRx = new(@"[A-Za-z_$][\w$]*", RegexOptions.Compiled);

    public TypeScriptExtractor(LanguageRules rules) : base(rules)
    {
    }

    public override IEnumerable<string> Declared(string blanked)
    {
        foreach (Match m in DeclRx.Matches(blanked))
        {
            yield return m.Groups["n"].Value;
        }

        foreach (Match m in MemberDeclRx.Matches(blanked))
        {
            yield return m.Groups["n"].Value;
        }
    }

    protected override IEnumerable<Reference> ExtractCore(string noComments, string blanked, int baseLine)
    {
        foreach (Match m in ImportRx.Matches(noComments))
        {
            var spec = m.Groups["spec"].Value;
            if (!spec.StartsWith(Rules.RootPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var line = LineOf(noComments, m.Index, baseLine);
            yield return new Reference(spec, RefShape.ModuleSpecifier, line, SnippetAt(noComments, m.Index));
            if (m.Groups["default"].Success && m.Groups["default"].Value is not ("type"))
            {
                continue;
            }

            foreach (var item in m.Groups["names"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var original = Regex.Split(item.Trim(), @"\s+as\s+")[0].Trim();
                original = Regex.Replace(original, @"^type\s+", string.Empty).Trim();
                if (Regex.IsMatch(original, @"^[A-Za-z_$][\w$]*$"))
                {
                    yield return new Reference(original, RefShape.ImportedName, line, SnippetAt(noComments, m.Index), spec);
                }
            }
        }

        foreach (Match m in CreateRx.Matches(blanked))
        {
            if (!LooksLikeTypeParameter(m.Groups["name"].Value))
            {
                yield return new Reference(m.Groups["name"].Value, RefShape.TypeArgument, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
            }
        }

        foreach (var reference in Families(blanked, baseLine, CallRx))
        {
            yield return reference;
        }

        foreach (Match m in DecoratorRx.Matches(blanked))
        {
            yield return new Reference(m.Groups["name"].Value, RefShape.Attribute, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
        }

        foreach (Match m in HeritageRx.Matches(blanked))
        {
            var names = new List<string>();
            if (m.Groups["ext"].Success)
            {
                names.Add(m.Groups["ext"].Value);
            }

            if (m.Groups["impl"].Success)
            {
                names.AddRange(SplitTopLevel(m.Groups["impl"].Value, ','));
            }

            foreach (var part in names)
            {
                var name = SimpleName(part);
                if (name.Length > 0 && IdentRx.IsMatch(name) && !LooksLikeTypeParameter(name))
                {
                    yield return new Reference(name, RefShape.BaseType, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
                }
            }
        }

        foreach (var reference in TypeMembers(blanked, baseLine, TypeMemberRx))
        {
            yield return reference;
        }

        foreach (Match m in AppRx.Matches(blanked))
        {
            var member = m.Groups["member"].Success ? m.Groups["member"].Value : m.Groups["member2"].Value;
            yield return new Reference(member, RefShape.AppMember, LineOf(blanked, m.Index, baseLine), SnippetAt(blanked, m.Index));
        }
    }
}

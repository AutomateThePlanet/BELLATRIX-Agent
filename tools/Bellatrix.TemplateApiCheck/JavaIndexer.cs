using System.Text.RegularExpressions;

namespace Bellatrix.TemplateApiCheck;

/// <summary>
/// Public/protected API names of Java sources. A scanner, not a parser: comments and string contents are blanked,
/// types and members are read from their headers. Lombok accessors (<c>@Getter</c>, <c>@Setter</c>, <c>@Data</c>) are synthesised.
/// </summary>
public static class JavaIndexer
{
    private static readonly Regex PackageRx = new(@"\bpackage\s+([\w.]+)\s*;", RegexOptions.Compiled);
    private static readonly Regex TypeRx = new(@"(?<kw>@interface|\bclass|\binterface|\benum|\brecord)\s+(?<name>\w+)", RegexOptions.Compiled);
    private static readonly Regex AnnotationRx = new(@"@(?<name>[A-Za-z_][\w.]*)(\s*\([^)]*\))?", RegexOptions.Compiled);
    private static readonly Regex CallNameRx = new(@"(\w+)\s*\(", RegexOptions.Compiled);
    private static readonly Regex IdentRx = new(@"[A-Za-z_]\w*", RegexOptions.Compiled);

    public static ApiIndex Build(IEnumerable<KeyValuePair<string, string>> files)
    {
        var index = new ApiIndex();
        foreach (var (_, raw) in files)
        {
            var text = CodeText.Strip(raw, blankStrings: true);
            var package = PackageRx.Match(text) is { Success: true } m ? m.Groups[1].Value : string.Empty;
            if (package.Length > 0)
            {
                index.AddNamespace(package);
            }

            foreach (var segment in CodeText.SplitBody(text, 0, text.Length))
            {
                if (segment.Terminator == '{' && TypeRx.IsMatch(segment.Header))
                {
                    VisitType(index, text, segment, package, null);
                }
            }
        }

        return index;
    }

    private static void VisitType(ApiIndex index, string text, CodeText.Segment segment, string package, ApiType? parent)
    {
        var header = segment.Header;
        var match = TypeRx.Match(header);
        var keyword = match.Groups["kw"].Value;
        var name = match.Groups["name"].Value;
        var kind = keyword switch
        {
            "@interface" => ApiTypeKind.Annotation,
            "interface" => ApiTypeKind.Interface,
            "enum" => ApiTypeKind.Enum,
            "record" => ApiTypeKind.Record,
            _ => ApiTypeKind.Class,
        };
        var parentIsInterface = parent is { Kind: ApiTypeKind.Interface or ApiTypeKind.Annotation };
        var inInterface = kind is ApiTypeKind.Interface or ApiTypeKind.Annotation;
        var visible = Regex.IsMatch(header[..match.Index], @"\b(public|protected)\b") || parentIsInterface;
        var type = new ApiType(name, parent is null ? package : parent.FullName, kind);

        var afterName = header[(match.Index + match.Length)..];
        foreach (var baseName in BaseNames(afterName))
        {
            type.Bases.Add(baseName);
        }

        var annotations = AnnotationRx.Matches(header[..match.Index]).Select(a => a.Groups["name"].Value).ToHashSet();
        var classGetter = annotations.Overlaps(new[] { "Getter", "Data", "Value" });
        var classSetter = annotations.Overlaps(new[] { "Setter", "Data" });

        var bodyStart = segment.BodyStart;
        if (kind == ApiTypeKind.Enum)
        {
            bodyStart = ReadEnumConstants(text, bodyStart, segment.BodyEnd, type);
        }

        foreach (var member in CodeText.SplitBody(text, bodyStart, segment.BodyEnd))
        {
            var memberHeader = member.Header;
            if (member.Terminator == '{' && TypeRx.IsMatch(memberHeader))
            {
                VisitType(index, text, member, package, type);
                continue;
            }

            var memberAnnotations = AnnotationRx.Matches(memberHeader).Select(a => a.Groups["name"].Value).ToHashSet();
            var clean = AnnotationRx.Replace(memberHeader, " ");
            var isStatic = Regex.IsMatch(clean, @"\bstatic\b");
            var isVisible = inInterface ? !Regex.IsMatch(clean, @"\bprivate\b") : Regex.IsMatch(clean, @"\b(public|protected)\b");

            // header "(" before any "=" means a method or constructor
            var paren = clean.IndexOf('(');
            if (paren >= 0)
            {
                var call = CallNameRx.Match(clean);
                if (call.Success && call.Groups[1].Value != name && isVisible)
                {
                    type.Members.Add(call.Groups[1].Value);
                }

                continue;
            }

            var idents = IdentRx.Matches(clean).Select(i => i.Value).Where(i => !Modifiers.Contains(i)).ToList();
            if (idents.Count < 2)
            {
                continue; // not a field: needs a type and a name
            }

            var field = idents[^1];
            if (isVisible)
            {
                type.Members.Add(field);
            }

            if (!isStatic && (classGetter || memberAnnotations.Contains("Getter")))
            {
                type.Members.Add("get" + CodeText.Capitalize(field));
                type.Members.Add("is" + CodeText.Capitalize(field));
            }

            if (!isStatic && (classSetter || memberAnnotations.Contains("Setter")))
            {
                type.Members.Add("set" + CodeText.Capitalize(field));
            }
        }

        if (visible)
        {
            index.AddType(type);
        }
    }

    private static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal)
    {
        "public", "protected", "private", "static", "final", "abstract", "default", "synchronized", "volatile", "transient", "native", "strictfp", "sealed",
    };

    private static IEnumerable<string> BaseNames(string afterName)
    {
        var cut = afterName;
        var parenOrBrace = cut.IndexOfAny(new[] { '{', '(' });
        if (parenOrBrace >= 0)
        {
            cut = cut[..parenOrBrace];
        }

        var noGenerics = cut;
        string previous;
        do
        {
            previous = noGenerics;
            noGenerics = Regex.Replace(noGenerics, "<[^<>]*>", string.Empty);
        }
        while (noGenerics != previous);

        var keywordAt = Regex.Match(noGenerics, @"\b(extends|implements|permits)\b");
        if (!keywordAt.Success)
        {
            yield break;
        }

        foreach (var part in Regex.Split(noGenerics[keywordAt.Index..], @"\b(?:extends|implements|permits)\b|,"))
        {
            var simple = part.Trim().Split('.').LastOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(simple) && IdentRx.IsMatch(simple))
            {
                yield return simple;
            }
        }
    }

    /// <summary>Reads the constants of an enum body; returns the offset where its members start.</summary>
    private static int ReadEnumConstants(string text, int start, int end, ApiType type)
    {
        var depth = 0;
        var i = start;
        for (; i < end; i++)
        {
            var c = text[i];
            if (c is '(' or '{' or '[')
            {
                depth++;
            }
            else if (c is ')' or '}' or ']')
            {
                depth--;
            }
            else if (c == ';' && depth <= 0)
            {
                break;
            }
        }

        var constants = text[start..Math.Min(i, end)];
        var level = 0;
        var current = new System.Text.StringBuilder();
        var parts = new List<string>();
        foreach (var c in constants)
        {
            if (c is '(' or '{' or '[')
            {
                level++;
            }
            else if (c is ')' or '}' or ']')
            {
                level--;
            }
            else if (c == ',' && level == 0)
            {
                parts.Add(current.ToString());
                current.Clear();
                continue;
            }

            if (level == 0 && c is not (')' or '}' or ']'))
            {
                current.Append(c);
            }
        }

        parts.Add(current.ToString());
        foreach (var part in parts)
        {
            var clean = AnnotationRx.Replace(part, " ");
            var ident = IdentRx.Match(clean);
            if (ident.Success)
            {
                type.Members.Add(ident.Value);
            }
        }

        return Math.Min(i + 1, end);
    }
}

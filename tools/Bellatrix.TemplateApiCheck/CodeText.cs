using System.Text;

namespace Bellatrix.TemplateApiCheck;

/// <summary>Helpers shared by the regex based scanners (Java and TypeScript framework sources, template snippets).</summary>
public static class CodeText
{
    /// <summary>
    /// Replaces comments (and, with <paramref name="blankStrings"/>, the inside of string / char / template literals)
    /// with spaces. Length and line breaks are kept, so offsets and line numbers still match the input.
    /// </summary>
    public static string Strip(string text, bool blankStrings)
    {
        var sb = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i < text.Length && text[i] != '\n' && text[i] != '\r')
                {
                    sb.Append(' ');
                    i++;
                }
            }
            else if (c == '/' && next == '*')
            {
                sb.Append("  ");
                i += 2;
                while (i < text.Length && !(text[i] == '*' && i + 1 < text.Length && text[i + 1] == '/'))
                {
                    sb.Append(text[i] is '\n' or '\r' ? text[i] : ' ');
                    i++;
                }

                if (i < text.Length)
                {
                    sb.Append("  ");
                    i += 2;
                }
            }
            else if (c is '"' or '\'' or '`')
            {
                if (c == '"' && text.AsSpan(i).StartsWith("\"\"\"") )
                {
                    // Java text block
                    var end = text.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                    end = end < 0 ? text.Length : end + 3;
                    AppendLiteral(sb, text, i, end, blankStrings);
                    i = end;
                    continue;
                }

                var j = i + 1;
                while (j < text.Length && text[j] != c && !(c != '`' && (text[j] == '\n' || text[j] == '\r')))
                {
                    j += text[j] == '\\' ? 2 : 1;
                }

                j = Math.Min(j + 1, text.Length);
                AppendLiteral(sb, text, i, j, blankStrings);
                i = j;
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }

        return sb.ToString();
    }

    private static void AppendLiteral(StringBuilder sb, string text, int start, int end, bool blank)
    {
        for (var k = start; k < end; k++)
        {
            var ch = text[k];
            sb.Append(blank && ch is not ('\n' or '\r') ? ' ' : ch);
        }
    }

    /// <summary>Index of the bracket that closes the one at <paramref name="open"/> (or <paramref name="end"/>).</summary>
    public static int Match(string s, int open, int end)
    {
        var depth = 0;
        for (var i = open; i < end; i++)
        {
            if (s[i] == '{')
            {
                depth++;
            }
            else if (s[i] == '}' && --depth == 0)
            {
                return i;
            }
        }

        return end;
    }

    public sealed record Segment(string Header, char Terminator, int BodyStart, int BodyEnd);

    /// <summary>
    /// Splits a type body (already stripped of comments and string contents) into its direct members: the header
    /// text up to <c>{</c>, <c>;</c> or <c>=</c>, ignoring brackets inside parentheses.
    /// </summary>
    public static List<Segment> SplitBody(string s, int start, int end)
    {
        var segments = new List<Segment>();
        var headerStart = start;
        var paren = 0;
        var i = start;
        while (i < end)
        {
            var c = s[i];
            if (c is '(' or '[')
            {
                paren++;
            }
            else if (c is ')' or ']')
            {
                paren--;
            }
            else if (paren <= 0)
            {
                if (c == ';')
                {
                    segments.Add(new Segment(s[headerStart..i], ';', -1, -1));
                    headerStart = i + 1;
                }
                else if (c == '{')
                {
                    var close = Match(s, i, end);
                    segments.Add(new Segment(s[headerStart..i], '{', i + 1, close));
                    i = close;
                    headerStart = close + 1;
                }
                else if (c == '=' && !(i + 1 < end && s[i + 1] == '>'))
                {
                    segments.Add(new Segment(s[headerStart..i], '=', -1, -1));
                    i = SkipInitializer(s, i + 1, end);
                    headerStart = i + 1;
                }
            }

            i++;
        }

        return segments;
    }

    private static int SkipInitializer(string s, int from, int end)
    {
        var depth = 0;
        for (var i = from; i < end; i++)
        {
            var c = s[i];
            if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}')
            {
                depth--;
            }
            else if (c == ';' && depth <= 0)
            {
                return i;
            }
        }

        return end;
    }

    public static string Capitalize(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}

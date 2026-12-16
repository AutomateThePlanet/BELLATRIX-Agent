using System.Text.RegularExpressions;

namespace Bellatrix.TemplateApiCheck;

public sealed record CodeBlock(string Lang, int StartLine, string[] Lines, bool[] SkipLine, bool Skipped);

public sealed record InlineSpan(string Text, int Line);

/// <summary>A language template (markdown): its code fences and inline code spans, minus the deliberate negative examples.</summary>
public sealed class TemplateDocument
{
    private static readonly Regex SpanRx = new("(?<!\\x60)\\x60([^\\x60\\r\\n]+)\\x60(?!\\x60)", RegexOptions.Compiled);
    private static readonly Regex HeadingRx = new(@"^(#{1,6})\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex PlaceholderRx = new(@"\{(?:project\.[\w.]+|testCasesDir)\}", RegexOptions.Compiled);

    public List<CodeBlock> Blocks { get; } = new();

    public List<InlineSpan> Spans { get; } = new();

    /// <summary>Negative examples left out of the check (sections, table cells, prose lines, marked code).</summary>
    public int SkippedRegions { get; private set; }

    public static string NeutralisePlaceholders(string text) => PlaceholderRx.Replace(text, "Placeholder");

    public static TemplateDocument Parse(string markdown, NegativeRules negative)
    {
        var doc = new TemplateDocument();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var fenceOpen = false;
        string fenceMarker = "";
        string fenceLang = "";
        var fenceStart = 0;
        var fenceLines = new List<string>();
        int? skipLevel = null;
        HashSet<int>? negativeColumns = null;
        var tableRow = 0;
        var previousProse = string.Empty;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith('|'))
            {
                previousProse = string.Empty;
            }

            if (fenceOpen)
            {
                if (trimmed.StartsWith(fenceMarker, StringComparison.Ordinal))
                {
                    fenceOpen = false;
                    var skipLine = MarkNegative(fenceLines, negative, out var runs);
                    var skipped = skipLevel is not null;
                    doc.SkippedRegions += skipped ? 1 : runs;
                    doc.Blocks.Add(new CodeBlock(fenceLang, fenceStart, fenceLines.ToArray(), skipLine, skipped));
                    fenceLines = new List<string>();
                }
                else
                {
                    fenceLines.Add(line);
                }

                continue;
            }

            if (trimmed.StartsWith("\x60\x60\x60", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                fenceOpen = true;
                fenceMarker = trimmed.StartsWith("~~~", StringComparison.Ordinal) ? "~~~" : "\x60\x60\x60";
                fenceLang = trimmed[fenceMarker.Length..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                fenceStart = i + 2; // 1-based line of the first code line
                negativeColumns = null;
                tableRow = 0;
                continue;
            }

            var heading = HeadingRx.Match(line);
            if (heading.Success)
            {
                var level = heading.Groups[1].Length;
                if (skipLevel is not null && level <= skipLevel)
                {
                    skipLevel = null;
                }

                if (skipLevel is null && negative.HeadingRx.IsMatch(heading.Groups[2].Value))
                {
                    skipLevel = level;
                    doc.SkippedRegions++;
                }

                negativeColumns = null;
                tableRow = 0;
                continue;
            }

            if (skipLevel is not null)
            {
                continue;
            }

            if (trimmed.StartsWith('|'))
            {
                var cells = SplitRow(trimmed);
                if (tableRow == 0)
                {
                    negativeColumns = new HashSet<int>();
                    for (var c = 0; c < cells.Count; c++)
                    {
                        if (negative.ColumnRx.IsMatch(cells[c]))
                        {
                            negativeColumns.Add(c);
                        }
                    }
                }
                else if (!cells.All(c => Regex.IsMatch(c, @"^\s*:?-{2,}:?\s*$")))
                {
                    for (var c = 0; c < cells.Count; c++)
                    {
                        var spans = SpanRx.Matches(cells[c]).Select(m => m.Groups[1].Value).ToList();
                        if (spans.Count == 0)
                        {
                            continue;
                        }

                        // a "WRONG | CORRECT" table skips only its wrong column; elsewhere a negative phrase skips its own cell
                        if (negativeColumns?.Contains(c) == true || (negativeColumns!.Count == 0 && negative.ProseRx.IsMatch(cells[c])))
                        {
                            doc.SkippedRegions++;
                        }
                        else
                        {
                            doc.Spans.AddRange(spans.Select(s => new InlineSpan(s, i + 1)));
                        }
                    }
                }

                tableRow++;
                continue;
            }

            negativeColumns = null;
            tableRow = 0;
            var isContinuation = previousProse.Length > 0 && !Regex.IsMatch(trimmed, @"^(?:[-*+]\s|\d+[.)]\s)");
            var paragraph = isContinuation ? previousProse + " " + line : line;
            previousProse = trimmed.Length == 0 ? string.Empty : line;
            var proseSpans = SpanRx.Matches(line).Select(m => m.Groups[1].Value).ToList();
            if (proseSpans.Count == 0)
            {
                continue;
            }

            if (negative.ProseRx.IsMatch(paragraph))
            {
                doc.SkippedRegions++;
            }
            else
            {
                doc.Spans.AddRange(proseSpans.Select(s => new InlineSpan(s, i + 1)));
            }
        }

        return doc;
    }

    private static List<string> SplitRow(string row)
    {
        var trimmed = row.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|'))
        {
            trimmed = trimmed[..^1];
        }

        // a pipe inside an inline code span does not split the cell
        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        var inCode = false;
        foreach (var ch in trimmed)
        {
            if (ch == '\x60')
            {
                inCode = !inCode;
            }

            if (ch == '|' && !inCode)
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        cells.Add(current.ToString());
        return cells;
    }

    /// <summary>Marks the lines of a code block that a negative comment (WRONG, DO NOT, ...) covers.</summary>
    private static bool[] MarkNegative(List<string> lines, NegativeRules rules, out int runs)
    {
        var skip = new bool[lines.Count];
        runs = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var comment = CommentOf(lines[i], out var standalone);
            if (comment is null || !rules.CommentRx.IsMatch(comment))
            {
                continue;
            }

            runs++;
            skip[i] = true;
            if (standalone)
            {
                // the block below a standalone "WRONG" comment: up to a blank line or a "CORRECT"-style comment
                for (var j = i + 1; j < lines.Count && lines[j].Trim().Length > 0; j++)
                {
                    var next = CommentOf(lines[j], out var nextStandalone);
                    if (next is not null && nextStandalone && rules.PositiveRx.IsMatch(next))
                    {
                        break;
                    }

                    skip[j] = true;
                    i = j;
                }
            }
        }

        return skip;
    }

    private static string? CommentOf(string line, out bool standalone)
    {
        standalone = false;
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('#') || trimmed.StartsWith("/*", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
        {
            standalone = true;
            return trimmed;
        }

        var at = line.IndexOf("//", StringComparison.Ordinal);
        return at >= 0 ? line[(at + 2)..] : null;
    }

    /// <summary>The code of a block with the skipped lines emptied (line numbers are kept).</summary>
    public static string CodeOf(CodeBlock block)
        => string.Join('\n', block.Lines.Select((l, i) => block.SkipLine[i] ? string.Empty : l));
}

using System.Text;
using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>
/// The desktop half of "lines v1" (docs/snapshot-lines-v1.md, section "Desktop (UIA)"): raw UIA element records in
/// document order in, one line per kept element out, with the same result type as the web formatter so the store, the
/// query and the size guard are shared. A line is <c>n&lt;ref&gt; &lt;ControlType&gt; AutomationId=... Name=... ClassName=...</c>:
/// the keys that are present, generated AutomationIds and ClassNames left out, state and geometry never printed.
/// Pure C# with no driver.
/// </summary>
public static class DesktopLinesFormatter
{
    /// <summary>A Name is cut after this many characters (then <c>...</c>).</summary>
    public const int MaxNameLength = 80;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Formats the records (document order) into lines.</summary>
    public static SnapshotLinesResult Format(IReadOnlyList<RawElementRecord> records, SnapshotLinesOptions? options = null)
    {
        options ??= new SnapshotLinesOptions();
        if (options.MaxLines is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxLines must be positive.");
        }

        var lines = new List<string>();
        var entries = new List<SnapshotLinesEntry>();
        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            if (!record.Visible)
            {
                continue;
            }

            var interactive = SnapshotQuery.IsInteractiveType(record.Tag);
            var keys = BuildKeys(record, out var fullName);
            var hasIdentity = keys.Any(k => k.Key is "AutomationId" or "Name");
            if (!hasIdentity && !interactive)
            {
                continue; // an unnamed container: it stays in the records (an XPath anchor) but has no line
            }

            if (keys.Count == 0 && options.IncludeBrittle)
            {
                // A control whose only handles are generated is shown on request, as a ~ key.
                if (Normalize(record.Attr("AutomationId")) is { Length: > 0 } generatedId)
                {
                    keys.Add(("~AutomationId", generatedId));
                }
                else if (Normalize(record.Attr("ClassName")) is { Length: > 0 } generatedClass
                         && !string.Equals(generatedClass, record.Tag, StringComparison.OrdinalIgnoreCase))
                {
                    keys.Add(("~ClassName", generatedClass));
                }
            }

            var line = BuildLine(lines.Count + 1, record.Tag, keys);
            lines.Add(line);
            entries.Add(new SnapshotLinesEntry
            {
                Ref = lines.Count,
                RecordIndex = i,
                Line = line,
                Tag = record.Tag,
                Keys = keys.Select(k => new KeyValuePair<string, string>(k.Key, k.Value)).ToArray(),
                Text = fullName,
                IsInteractive = interactive,
            });
        }

        var emitted = options.MaxLines is { } cap && lines.Count > cap ? lines.GetRange(0, cap) : lines;
        var textOut = string.Join("\n", emitted);
        return new SnapshotLinesResult
        {
            Lines = emitted,
            Text = textOut,
            TotalLines = lines.Count,
            ApproxTokens = (textOut.Length + 3) / 4,
            Truncated = emitted.Count < lines.Count,
            Entries = entries,
        };
    }

    // AutomationId, Name, ClassName in that order, only when present and (for the two ids) not generated.
    private static List<(string Key, string Value)> BuildKeys(RawElementRecord record, out string fullName)
    {
        var keys = new List<(string, string)>();

        var automationId = Normalize(record.Attr("AutomationId"));
        if (automationId.Length > 0 && !DesktopVolatilityRules.IsGeneratedAutomationId(automationId))
        {
            keys.Add(("AutomationId", automationId));
        }

        fullName = Normalize(record.Attr("Name"));
        if (fullName.Length > 0)
        {
            keys.Add(("Name", Cut(fullName, MaxNameLength)));
        }

        var className = Normalize(record.Attr("ClassName"));
        if (className.Length > 0
            && !DesktopVolatilityRules.IsGeneratedClassName(className)
            && !string.Equals(className, record.Tag, StringComparison.OrdinalIgnoreCase))
        {
            keys.Add(("ClassName", className));
        }

        return keys;
    }

    private static string BuildLine(int ordinal, string controlType, List<(string Key, string Value)> keys)
    {
        var line = new StringBuilder();
        line.Append('n').Append(ordinal).Append(' ').Append(controlType);
        foreach (var (key, value) in keys)
        {
            line.Append(' ').Append(key).Append('=').Append(Quote(value));
        }

        return line.ToString();
    }

    private static string Quote(string value)
        => value.IndexOfAny(new[] { ' ', '"', '\\' }) < 0
            ? value
            : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static string Normalize(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : Whitespace.Replace(value, " ").Trim();

    private static string Cut(string value, int max)
    {
        if (value.Length <= max)
        {
            return value;
        }

        var end = char.IsHighSurrogate(value[max - 1]) ? max - 1 : max;
        return value[..end] + "...";
    }
}

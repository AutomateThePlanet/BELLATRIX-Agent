using System.Text.RegularExpressions;

namespace Bellatrix.Execution.Snapshots.Lines;

/// <summary>How <see cref="SnapshotLinesQuery"/> selects lines.</summary>
public enum SnapshotLinesQueryMode
{
    /// <summary>Text, aria-label or placeholder contains the value.</summary>
    Text,

    /// <summary>A printed field matches the regular expression.</summary>
    Grep,

    /// <summary>The printed id contains the value.</summary>
    Id,

    /// <summary>data-testid, data-test or data-qa contains the value.</summary>
    DataTestid,

    /// <summary>The name attribute (web) or the printed Name (desktop) contains the value.</summary>
    Name,

    /// <summary>The printed AutomationId contains the value (desktop).</summary>
    AutomationId,

    /// <summary>The control type (the line's tag) equals the value, ignoring case (desktop).</summary>
    ControlType,

    /// <summary>The role equals the value.</summary>
    Role,

    /// <summary>Interactive elements.</summary>
    Interactive,
}

/// <summary>The outcome of a query: at most <c>max</c> lines, the number returned, and the number of matches.</summary>
public sealed class SnapshotLinesQueryResult
{
    /// <summary>The matching lines, in document order, at most the requested maximum.</summary>
    public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();

    /// <summary>How many lines are in <see cref="Lines"/>.</summary>
    public int Count => Lines.Count;

    /// <summary>How many lines matched in all.</summary>
    public int Total { get; init; }

    /// <summary>True when more lines matched than were returned.</summary>
    public bool Truncated => Total > Lines.Count;
}

/// <summary>
/// Narrow queries over the lines of a snapshot. Only what a line prints can match: generated ids and classes are
/// never printed, so they never match; text is matched whole (not cut at 80); <c>class</c> matches the printed
/// tokens only. Results are lines, in document order.
/// </summary>
public static class SnapshotLinesQuery
{
    /// <summary>Runs a query over the entries, returning at most <paramref name="max"/> lines.</summary>
    public static SnapshotLinesQueryResult Run(IReadOnlyList<SnapshotLinesEntry> entries, SnapshotLinesQueryMode mode, string? value, int max)
    {
        if (max <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(max), "max must be positive.");
        }

        Func<SnapshotLinesEntry, bool> predicate = mode switch
        {
            SnapshotLinesQueryMode.Interactive => e => e.IsInteractive,
            SnapshotLinesQueryMode.Text => e => Contains(e.Text, value) || Contains(e.Key("aria-label"), value) || Contains(e.Key("placeholder"), value),
            SnapshotLinesQueryMode.Id => e => Contains(e.Key("id"), value),
            SnapshotLinesQueryMode.DataTestid => e => Contains(e.Key("data-testid"), value) || Contains(e.Key("data-test"), value) || Contains(e.Key("data-qa"), value),
            SnapshotLinesQueryMode.Name => e => Contains(e.Key("name"), value) || Contains(e.Key("Name"), value),
            SnapshotLinesQueryMode.AutomationId => e => Contains(e.Key("AutomationId"), value),
            SnapshotLinesQueryMode.ControlType => e => value is { Length: > 0 } && string.Equals(e.Tag, value, StringComparison.OrdinalIgnoreCase),
            SnapshotLinesQueryMode.Role => e => string.Equals(e.Key("role"), value, StringComparison.OrdinalIgnoreCase) && value is { Length: > 0 },
            SnapshotLinesQueryMode.Grep => GrepPredicate(value),
            _ => _ => false,
        };

        var matches = entries.Where(predicate).ToList();
        return new SnapshotLinesQueryResult { Lines = matches.Take(max).Select(e => e.Line).ToList(), Total = matches.Count };
    }

    private static Func<SnapshotLinesEntry, bool> GrepPredicate(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return _ => false;
        }

        var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        return e => Fields(e).Any(regex.IsMatch);
    }

    // Each printed field on its own; class is one field per printed token; text is the whole text.
    private static IEnumerable<string> Fields(SnapshotLinesEntry entry)
    {
        yield return entry.Tag;
        foreach (var (key, value) in entry.Keys)
        {
            if (key is "class" or "~class")
            {
                foreach (var token in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    yield return token;
                }
            }
            else
            {
                yield return value;
            }
        }

        if (entry.Text.Length > 0)
        {
            yield return entry.Text;
        }
    }

    private static bool Contains(string? haystack, string? needle)
        => !string.IsNullOrEmpty(needle) && haystack is not null && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
}

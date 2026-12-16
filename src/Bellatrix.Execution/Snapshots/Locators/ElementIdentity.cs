using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots.Locators;

/// <summary>
/// Whether a record the collector produced for an element on the LIVE page describes the same element as a saved
/// record: same tag, same collected attributes (state-like class tokens ignored, so a toggled <c>is-active</c> does not
/// make a snapshot look stale), same own text and text content (whitespace collapsed), same shadow host chain and host ids.
/// Visibility is not compared: it is state, not identity.
/// </summary>
public static class ElementIdentity
{
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>True when <paramref name="live"/> and <paramref name="saved"/> describe the same element.</summary>
    public static bool Matches(RawElementRecord live, RawElementRecord saved)
    {
        if (!string.Equals(live.Tag, saved.Tag, StringComparison.Ordinal)
            || !string.Equals(Norm(live.OwnText), Norm(saved.OwnText), StringComparison.Ordinal)
            || !string.Equals(Norm(live.TextContent), Norm(saved.TextContent), StringComparison.Ordinal)
            || !live.HostChain.SequenceEqual(saved.HostChain, StringComparer.Ordinal)
            || !SameHostIds(live, saved))
        {
            return false;
        }

        var names = live.Attrs.Keys.Union(saved.Attrs.Keys, StringComparer.Ordinal);
        foreach (var name in names)
        {
            live.Attrs.TryGetValue(name, out var a);
            saved.Attrs.TryGetValue(name, out var b);
            if (name == "class")
            {
                if (!ClassSet(a).SetEquals(ClassSet(b)))
                {
                    return false;
                }
            }
            else if (!string.Equals(a, b, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameHostIds(RawElementRecord a, RawElementRecord b)
    {
        for (var i = 0; i < a.HostChain.Count; i++)
        {
            if (!string.Equals(a.HostId(i), b.HostId(i), StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static HashSet<string> ClassSet(string? value)
        => (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !CandidateChecks.IsStateClass(t))
            .ToHashSet(StringComparer.Ordinal);

    private static string Norm(string? value) => value is null ? string.Empty : Whitespace.Replace(value, " ").Trim();
}

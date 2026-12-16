using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots.Locators;

/// <summary>How to reach one shadow host: its selectors in order of preference, and what the host must turn out to be.</summary>
public sealed class HostPlan
{
    /// <summary>CSS selectors for the host, best first (<c>#id</c>, a test attribute, the tag); each must be unique inside its own root.</summary>
    public IReadOnlyList<string> Selectors { get; init; } = Array.Empty<string>();

    /// <summary>The host's saved record when it could be found (compared as a whole); else null.</summary>
    public RawElementRecord? Record { get; init; }

    /// <summary>The host's tag (used when <see cref="Record"/> is null).</summary>
    public string Tag { get; init; } = string.Empty;

    /// <summary>The host's raw id, if any (used when <see cref="Record"/> is null).</summary>
    public string? Id { get; init; }
}

/// <summary>What the builder derives from the saved records, before anything is tried on the page.</summary>
public sealed class LocatorPlan
{
    /// <summary>One entry per enclosing shadow host, outermost first; empty outside shadow DOM.</summary>
    public IReadOnlyList<HostPlan> Hosts { get; init; } = Array.Empty<HostPlan>();

    /// <summary>The candidates in ladder order (stable ones first; brittle ones last, and only when requested).</summary>
    public IReadOnlyList<LocatorCandidate> Candidates { get; init; } = Array.Empty<LocatorCandidate>();

    /// <summary>How many brittle candidates exist for the target (built or not), to tell the caller about <c>--allow-brittle</c>.</summary>
    public int BrittleAvailable { get; init; }
}

/// <summary>
/// Builds the ranked locator candidates for one saved element, from the saved records only (no browser): the ladder
/// data-testid / data-test / data-qa, static id, role + aria-label, name, placeholder, readable class, then XPath (label
/// forms, interactive text), then, on request, brittle ones. Inside shadow DOM only CSS is built.
/// </summary>
public static class LocatorCandidateBuilder
{
    /// <summary>Longest text an XPath text or label candidate is built from.</summary>
    public const int MaxTextLength = 80;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex CssIdentifier = new(@"^-?[_A-Za-z][_A-Za-z0-9-]*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly string[] TestAttributes = { "data-testid", "data-test", "data-qa" };

    /// <summary>Builds the plan for <paramref name="target"/>, which must be one of <paramref name="records"/>.</summary>
    public static LocatorPlan Build(RawElementRecord target, IReadOnlyList<RawElementRecord> records, bool allowBrittle)
    {
        var inShadow = target.HostChain.Count > 0;
        var stable = new List<LocatorCandidate>();
        var brittle = new List<LocatorCandidate>();

        foreach (var attr in TestAttributes)
        {
            if (target.Attr(attr) is { } testId && Quote(testId) is { } q)
            {
                stable.Add(CssCandidate($"[{attr}={q}]", "data-testid"));
            }
        }

        var id = target.Attr("id");
        var idUsable = id is not null && !VolatilityRules.IsGeneratedId(id) && IdSelector(id) is not null;
        if (idUsable)
        {
            stable.Add(CssCandidate(IdSelector(id!)!, "id"));
        }

        if (target.Attr("aria-label") is { } label && Quote(label) is { } ql)
        {
            if (target.Attr("role") is { } role && Quote(role) is { } qr)
            {
                stable.Add(CssCandidate($"[role={qr}][aria-label={ql}]", "role"));
            }
            else
            {
                stable.Add(CssCandidate($"{target.Tag}[aria-label={ql}]", "aria-label"));
            }
        }

        foreach (var (attr, signal) in new[] { ("name", "name"), ("placeholder", "placeholder") })
        {
            if (target.Attr(attr) is { } v && Quote(v) is { } qv)
            {
                stable.Add(CssCandidate($"{target.Tag}[{attr}={qv}]", signal));
            }
        }

        var tokens = ClassTokens(target).Where(IsPlainClass).ToList();
        var readable = tokens.Where(t => !VolatilityRules.IsGeneratedClass(t) && !CandidateChecks.IsStateClass(t)).ToList();
        foreach (var token in readable)
        {
            stable.Add(CssCandidate($"{target.Tag}.{token}", "class"));
        }

        if (readable.Count > 1)
        {
            stable.Add(CssCandidate(target.Tag + string.Concat(readable.Take(3).Select(t => "." + t)), "class"));
        }

        if (!inShadow)
        {
            stable.AddRange(XPathCandidates(target, records, id, idUsable));
        }

        if (id is not null && !idUsable && IdSelector(id) is { } generatedId)
        {
            brittle.Add(CssCandidate(generatedId, "id", brittle: true));
        }

        foreach (var token in tokens.Where(t => VolatilityRules.IsGeneratedClass(t) && !CandidateChecks.IsStateClass(t)))
        {
            brittle.Add(CssCandidate($"{target.Tag}.{token}", "class", brittle: true));
        }

        var candidates = stable.Concat(allowBrittle ? brittle : Enumerable.Empty<LocatorCandidate>())
            .GroupBy(c => (c.Kind, c.Value)).Select(g => g.First()).ToList();
        return new LocatorPlan { Hosts = inShadow ? HostPlans(target, records) : Array.Empty<HostPlan>(), Candidates = candidates, BrittleAvailable = brittle.Count };
    }

    private static IEnumerable<LocatorCandidate> XPathCandidates(RawElementRecord target, IReadOnlyList<RawElementRecord> records, string? id, bool idUsable)
    {
        if (target.Tag != "label" && id is not null && !idUsable)
        {
            // Its own id is generated or unusable, but a label points at it: the label's text is the stable handle.
            var forLabel = records.FirstOrDefault(r => r.Tag == "label" && r.Attr("for") == id && TextOf(r) is { Length: > 0 and <= MaxTextLength });
            if (forLabel is not null && XPathLiteral(TextOf(forLabel)) is { } lit)
            {
                yield return XPath($"//{target.Tag}[@id=//label[normalize-space()={lit}]/@for]", "label");
            }
        }

        if (target.Tag != "label" && !idUsable && WrappingLabel(target, records) is { } wrapper
            && TextOf(wrapper) is { Length: > 0 and <= MaxTextLength } wrapperText && XPathLiteral(wrapperText) is { } wl)
        {
            yield return XPath($"//label[normalize-space()={wl}]//{target.Tag}", "label");
        }

        if (target.IsInteractive && TextOf(target) is { Length: > 0 and <= MaxTextLength } text && XPathLiteral(text) is { } tl)
        {
            yield return XPath($"//{target.Tag}[normalize-space()={tl}]", "text");
        }
    }

    // The nearest enclosing <label> that has no for attribute (the control is its child).
    private static RawElementRecord? WrappingLabel(RawElementRecord target, IReadOnlyList<RawElementRecord> records)
    {
        var parent = target.Parent;
        for (var guard = 0; parent >= 0 && parent < records.Count && guard < 64; guard++)
        {
            var ancestor = records[parent];
            if (ancestor.Tag == "label")
            {
                return ancestor.Attr("for") is null ? ancestor : null;
            }

            parent = ancestor.Parent;
        }

        return null;
    }

    private static IReadOnlyList<HostPlan> HostPlans(RawElementRecord target, IReadOnlyList<RawElementRecord> records)
    {
        var hosts = new HostPlan[target.HostChain.Count];
        var current = target;
        for (var level = hosts.Length - 1; level >= 0; level--)
        {
            // The host of level L is the nearest ancestor on the render path with that tag and the chain prefix [0..L-1].
            RawElementRecord? hostRecord = null;
            var parent = current.Parent;
            for (var guard = 0; parent >= 0 && parent < records.Count && guard < 4096; guard++)
            {
                var candidate = records[parent];
                if (candidate.Tag == target.HostChain[level] && candidate.HostChain.SequenceEqual(target.HostChain.Take(level), StringComparer.Ordinal))
                {
                    hostRecord = candidate;
                    break;
                }

                parent = candidate.Parent;
            }

            var rawId = hostRecord?.Attr("id") ?? target.HostId(level);
            var selectors = new List<string>();
            if (rawId is not null && !VolatilityRules.IsGeneratedId(rawId) && IdSelector(rawId) is { } idSel)
            {
                selectors.Add(idSel);
            }

            foreach (var attr in TestAttributes)
            {
                if (hostRecord?.Attr(attr) is { } v && Quote(v) is { } q)
                {
                    selectors.Add($"[{attr}={q}]");
                }
            }

            selectors.Add(target.HostChain[level]);
            hosts[level] = new HostPlan { Selectors = selectors, Record = hostRecord, Tag = target.HostChain[level], Id = rawId };
            if (hostRecord is null)
            {
                continue;
            }

            current = hostRecord;
        }

        return hosts;
    }

    private static string TextOf(RawElementRecord record)
        => Whitespace.Replace(record.TextContent ?? record.OwnText ?? string.Empty, " ").Trim();

    private static IEnumerable<string> ClassTokens(RawElementRecord record)
        => (record.Attr("class") ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal);

    private static bool IsPlainClass(string token) => CssIdentifier.IsMatch(token);

    private static string? IdSelector(string id)
        => CssIdentifier.IsMatch(id) ? "#" + id : Quote(id) is { } q ? $"[id={q}]" : null;

    // A single-quoted CSS string, or null when the value cannot be quoted safely.
    private static string? Quote(string value) => value.IndexOfAny(new[] { '\'', '\\', '\n', '\r' }) >= 0 ? null : "'" + value + "'";

    // An XPath string literal, or null when it contains both quote kinds.
    private static string? XPathLiteral(string value)
        => !value.Contains('\'') ? "'" + value + "'" : !value.Contains('"') ? "\"" + value + "\"" : null;

    private static LocatorCandidate CssCandidate(string value, string signal, bool brittle = false)
        => new() { Kind = LocatorKinds.Css, Value = value, Signal = signal, Stability = brittle ? "brittle" : "stable" };

    private static LocatorCandidate XPath(string value, string signal)
        => new() { Kind = LocatorKinds.XPath, Value = value, Signal = signal };
}

using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>
/// Builds the ranked locator candidates for one saved UIA element, from the saved records only (no window): the ladder
/// AutomationId, then Name with the control type, then ClassName with the control type, then an XPath scoped under the nearest
/// ancestor that has a stable AutomationId (last, and the only multi-step form), then, on request, ones built on a generated
/// AutomationId or ClassName. Desktop element verbs take XPath only, so every candidate is an XPath; the <c>signal</c> says
/// what it is built on. No function, axis or index is ever generated: the driver evaluates the XPath itself.
/// </summary>
public static class DesktopLocatorCandidateBuilder
{
    /// <summary>Longest Name a candidate is built from.</summary>
    public const int MaxNameLength = DesktopLinesFormatter.MaxNameLength;

    /// <summary>Builds the plan for <paramref name="target"/>, which must be one of <paramref name="records"/>.</summary>
    public static LocatorPlan Build(RawElementRecord target, IReadOnlyList<RawElementRecord> records, bool allowBrittle)
    {
        var stable = new List<LocatorCandidate>();
        var brittle = new List<LocatorCandidate>();

        var automationId = target.Attr("AutomationId");
        var idUsable = automationId is not null && !DesktopVolatilityRules.IsGeneratedAutomationId(automationId);
        if (idUsable && Literal(automationId!) is { } idLiteral)
        {
            stable.Add(Candidate($"//*[@AutomationId={idLiteral}]", "automation-id"));
        }

        var name = target.Attr("Name");
        var nameLiteral = name is { Length: > 0 and <= MaxNameLength } ? Literal(name) : null;
        if (nameLiteral is not null)
        {
            stable.Add(Candidate($"//{target.Tag}[@Name={nameLiteral}]", "name"));
        }

        var className = target.Attr("ClassName");
        var classUsable = className is not null && !DesktopVolatilityRules.IsGeneratedClassName(className)
                          && !string.Equals(className, target.Tag, StringComparison.OrdinalIgnoreCase);
        var classLiteral = classUsable ? Literal(className!) : null;
        if (classLiteral is not null)
        {
            stable.Add(Candidate($"//{target.Tag}[@ClassName={classLiteral}]", "class"));
        }

        if (AnchorOf(target, records) is { } anchor)
        {
            if (nameLiteral is not null)
            {
                stable.Add(Candidate($"//{anchor}//{target.Tag}[@Name={nameLiteral}]", "name"));
            }

            if (classLiteral is not null)
            {
                stable.Add(Candidate($"//{anchor}//{target.Tag}[@ClassName={classLiteral}]", "class"));
            }

            if (nameLiteral is null && classLiteral is null && !(idUsable && Literal(automationId!) is not null))
            {
                stable.Add(Candidate($"//{anchor}//{target.Tag}", "control-type"));
            }
        }

        if (automationId is not null && !idUsable && Literal(automationId) is { } generatedId)
        {
            brittle.Add(Candidate($"//*[@AutomationId={generatedId}]", "automation-id", brittle: true));
        }

        if (className is not null && !classUsable && !string.Equals(className, target.Tag, StringComparison.OrdinalIgnoreCase)
            && Literal(className) is { } generatedClass)
        {
            brittle.Add(Candidate($"//{target.Tag}[@ClassName={generatedClass}]", "class", brittle: true));
        }

        var candidates = stable.Concat(allowBrittle ? brittle : Enumerable.Empty<LocatorCandidate>())
            .GroupBy(c => (c.Kind, c.Value)).Select(g => g.First()).ToList();
        return new LocatorPlan { Candidates = candidates, BrittleAvailable = brittle.Count };
    }

    // `Tag[@AutomationId='x']` of the nearest ancestor with a stable AutomationId, or null.
    private static string? AnchorOf(RawElementRecord target, IReadOnlyList<RawElementRecord> records)
    {
        var parent = target.Parent;
        for (var guard = 0; parent >= 0 && parent < records.Count && guard < 4096; guard++)
        {
            var ancestor = records[parent];
            var id = ancestor.Attr("AutomationId");
            if (id is not null && !DesktopVolatilityRules.IsGeneratedAutomationId(id) && Literal(id) is { } literal)
            {
                return $"{ancestor.Tag}[@AutomationId={literal}]";
            }

            parent = ancestor.Parent;
        }

        return null;
    }

    // An XPath string literal, or null when the value cannot be written safely (both quote kinds, or a control character).
    private static string? Literal(string value)
    {
        if (value.Any(char.IsControl))
        {
            return null;
        }

        return !value.Contains('\'') ? "'" + value + "'" : !value.Contains('"') ? "\"" + value + "\"" : null;
    }

    private static LocatorCandidate Candidate(string value, string signal, bool brittle = false)
        => new() { Kind = LocatorKinds.XPath, Value = value, Signal = signal, Stability = brittle ? "brittle" : "stable" };
}

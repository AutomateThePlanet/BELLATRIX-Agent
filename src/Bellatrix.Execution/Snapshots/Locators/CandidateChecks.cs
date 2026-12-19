using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots.Locators;

/// <summary>
/// The static checks every locator candidate passes before it is tried on the page, computed from the selector TEXT
/// (whatever built it): no generated tokens, no positional pieces, no state. Quoted values are taken apart first, so a
/// label such as <c>Page [2]</c> or <c>Add 1.5</c> is not mistaken for selector syntax.
/// </summary>
public static class CandidateChecks
{
    private static readonly Regex CssAttribute = new(@"\[\s*(?<name>[\w:-]+)\s*(?:[~|^$*]?=\s*'(?<value>[^']*)'\s*)?\]", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Quoted = new(@"'[^']*'|""[^""]*""", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex CssId = new(@"#(?<v>[\w-]+)", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex CssClass = new(@"\.(?<v>[\w-]+)", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Positional = new(
        @":nth-[\w-]+|:first-child|:last-child|:only-child|:first-of-type|:last-of-type|:only-of-type|\[\s*\d+\s*\]|\bposition\s*\(|\blast\s*\(",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex StatePseudo = new(
        @":(?:checked|disabled|enabled|selected|focus|focus-within|focus-visible|hover|active|invalid|valid|indeterminate|read-only|read-write|target)\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex XPathStateAttribute = new(@"@(?:value|checked|disabled|selected|aria-(?:selected|checked|expanded|pressed|disabled|current|busy|hidden))\b", RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex StateClass = new(
        @"^(?:is|has)[-_]|(?:^|[-_])(?:active|selected|disabled|open|opened|checked|focus|focused|expanded|collapsed|hover|hovered|loading|current|pressed|invalid)$|^Mui-(?:focused|selected|disabled|checked|expanded|active|error|focusVisible|readOnly|required)$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> IdLikeAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "data-testid", "data-test", "data-qa", "name", "for",
    };

    private static readonly HashSet<string> StateAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "value", "checked", "disabled", "selected", "aria-selected", "aria-checked", "aria-expanded", "aria-pressed",
        "aria-disabled", "aria-current", "aria-busy", "aria-hidden",
    };

    /// <summary>The text with every quoted literal replaced by <c>''</c>, so syntax checks never look inside a label.</summary>
    internal static string WithoutQuoted(string value) => Quoted.Replace(value, "''");

    /// <summary>True when selector text (quoted literals already removed) has a positional piece: an index, <c>position()</c>, <c>last()</c>, <c>:nth-*</c>.</summary>
    internal static bool IsPositional(string selectorWithoutQuoted) => Positional.IsMatch(selectorWithoutQuoted);

    /// <summary>True for a class token that names a state (<c>is-active</c>, <c>selected</c>, <c>Mui-focused</c>, ...).</summary>
    public static bool IsStateClass(string token) => StateClass.IsMatch(token);

    /// <summary>Evaluates the static checks of a candidate.</summary>
    public static CandidateStaticChecks Evaluate(string kind, string value)
    {
        var idLike = new List<string>();
        var classes = new List<string>();
        var freeText = new List<string>();
        var stateAttribute = false;

        string rest;
        if (kind == LocatorKinds.XPath)
        {
            freeText.AddRange(Quoted.Matches(value).Select(m => m.Value[1..^1]));
            rest = Quoted.Replace(value, "''");
            stateAttribute = XPathStateAttribute.IsMatch(rest);
        }
        else
        {
            foreach (Match m in CssAttribute.Matches(value))
            {
                var name = m.Groups["name"].Value;
                var v = m.Groups["value"].Success ? m.Groups["value"].Value : null;
                stateAttribute |= StateAttributes.Contains(name);
                if (v is null)
                {
                    continue;
                }

                if (name.Equals("class", StringComparison.OrdinalIgnoreCase))
                {
                    classes.AddRange(v.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                }
                else if (IdLikeAttributes.Contains(name))
                {
                    idLike.Add(v);
                }
                else
                {
                    freeText.Add(v);
                }
            }

            rest = CssAttribute.Replace(value, "[]");
            rest = Quoted.Replace(rest, "''");
            idLike.AddRange(CssId.Matches(rest).Select(m => m.Groups["v"].Value));
            classes.AddRange(CssClass.Matches(rest).Select(m => m.Groups["v"].Value));
            stateAttribute |= StatePseudo.IsMatch(rest);
        }

        var nonVolatile = !idLike.Any(VolatilityRules.IsGeneratedId)
                          && !classes.Any(VolatilityRules.IsGeneratedClass)
                          && !freeText.SelectMany(t => t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Any(VolatilityRules.IsGeneratedHash);
        var nonPositional = !Positional.IsMatch(rest);
        var noState = !stateAttribute && !classes.Any(IsStateClass);
        var digits = freeText.Any(t => t.Any(char.IsDigit));
        return new CandidateStaticChecks(nonVolatile, nonPositional, noState, digits);
    }
}

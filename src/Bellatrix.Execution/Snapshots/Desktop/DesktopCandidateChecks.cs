using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>
/// The static checks every desktop locator candidate passes before it is tried on the window, computed from the XPath TEXT
/// (whatever built it): no generated AutomationId, ClassName or hash-like Name, no positional pieces, no state attribute.
/// Quoted values are taken apart first, so a Name such as <c>Page [2]</c> or <c>Add 1.5</c> is not mistaken for XPath syntax.
/// </summary>
public static class DesktopCandidateChecks
{
    private static readonly Regex AttributeEquals = new(
        @"@(?<name>[\w.]+)\s*=\s*(?<literal>'[^']*'|""[^""]*"")",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Quoted = new(@"'[^']*'|""[^""]*""", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex StateAttribute = new(
        @"@(?:IsEnabled|IsOffscreen|HasKeyboardFocus|IsSelected|ToggleState|Value(?:\.Value)?|ExpandCollapseState|IsPassword)\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Evaluates the static checks of a candidate (desktop candidates are XPath only).</summary>
    public static CandidateStaticChecks Evaluate(string kind, string value)
    {
        var nonVolatile = true;
        var digits = false;

        // Each @Attr='literal' on its own: AutomationId and ClassName by their rule, Name (and any other) as free text.
        foreach (Match m in AttributeEquals.Matches(value))
        {
            var literal = m.Groups["literal"].Value[1..^1];
            switch (m.Groups["name"].Value)
            {
                case "AutomationId":
                    nonVolatile &= !DesktopVolatilityRules.IsGeneratedAutomationId(literal);
                    break;
                case "ClassName":
                    nonVolatile &= !DesktopVolatilityRules.IsGeneratedClassName(literal);
                    break;
                default:
                    nonVolatile &= !HasGeneratedHash(literal);
                    digits |= m.Groups["name"].Value == "Name" && literal.Any(char.IsDigit);
                    break;
            }
        }

        // Quoted literals that are not an attribute comparison (a foreign selector) count as free text.
        var rest = AttributeEquals.Replace(value, "@x=''");
        foreach (Match m in Quoted.Matches(rest))
        {
            nonVolatile &= !HasGeneratedHash(m.Value[1..^1]);
        }

        var syntax = CandidateChecks.WithoutQuoted(value);
        return new CandidateStaticChecks(
            nonVolatile,
            !CandidateChecks.IsPositional(syntax),
            !StateAttribute.IsMatch(syntax),
            digits);
    }

    private static bool HasGeneratedHash(string text)
        => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(VolatilityRules.IsGeneratedHash);
}

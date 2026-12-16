namespace Bellatrix.Execution.Snapshots.Locators;

/// <summary>Where a locator is looked up: a CSS selector or an XPath.</summary>
public static class LocatorKinds
{
    /// <summary>CSS selector (works in the document and inside shadow roots).</summary>
    public const string Css = "css";

    /// <summary>XPath (document level only; never inside shadow DOM).</summary>
    public const string XPath = "xpath";
}

/// <summary>One locator candidate for a snapshot element, before it is tried against the live page.</summary>
public sealed class LocatorCandidate
{
    /// <summary><c>css</c> or <c>xpath</c>.</summary>
    public string Kind { get; init; } = LocatorKinds.Css;

    /// <summary>The selector text, relative to the innermost shadow root for a shadow target.</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>
    /// What the candidate is built on: <c>data-testid</c>, <c>id</c>, <c>aria-label</c>, <c>role</c>, <c>name</c>,
    /// <c>placeholder</c>, <c>label</c>, <c>class</c> or <c>text</c>.
    /// </summary>
    public string Signal { get; init; } = string.Empty;

    /// <summary><c>stable</c>, or <c>brittle</c> (built on a generated id or class; only with <c>--allow-brittle</c>).</summary>
    public string Stability { get; init; } = "stable";

    /// <summary>True for a candidate built on a generated token.</summary>
    public bool IsBrittle => Stability == "brittle";
}

/// <summary>The outcome of the static checks on a candidate's text (no browser involved).</summary>
public sealed record CandidateStaticChecks(bool NonVolatile, bool NonPositional, bool NoState, bool FreeTextHasDigits);

/// <summary>One candidate that passed every live check.</summary>
public sealed class VerifiedCandidate
{
    /// <summary>The candidate.</summary>
    public LocatorCandidate Candidate { get; init; } = new();

    /// <summary>Host selectors to resolve through, outermost first; empty outside shadow DOM.</summary>
    public IReadOnlyList<string> ShadowPath { get; init; } = Array.Empty<string>();

    /// <summary>How many elements the candidate matched (always 1 for a verified candidate).</summary>
    public int Matches { get; init; }

    /// <summary>The static checks that were evaluated.</summary>
    public CandidateStaticChecks Static { get; init; } = new(true, true, true, false);
}

/// <summary>What <c>web locator</c> returns for one ref.</summary>
public sealed class LocatorResult
{
    /// <summary>At most three verified candidates, best first.</summary>
    public IReadOnlyList<VerifiedCandidate> Candidates { get; init; } = Array.Empty<VerifiedCandidate>();

    /// <summary>True when nothing passed (there is no guess to give).</summary>
    public bool Lacked => Candidates.Count == 0;

    /// <summary>How many candidates were tried and failed a check.</summary>
    public int Rejected { get; init; }

    /// <summary>A short explanation (at most <see cref="LocatorResolver.MaxNoteLength"/> characters).</summary>
    public string Note { get; init; } = string.Empty;
}

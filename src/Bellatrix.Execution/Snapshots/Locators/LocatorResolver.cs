using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots.Locators;

/// <summary>What one live lookup found.</summary>
public sealed class ProbeResult
{
    /// <summary>How many elements matched.</summary>
    public int Matches { get; init; }

    /// <summary>The collector's record of the matched element, when exactly one matched.</summary>
    public RawElementRecord? Only { get; init; }

    /// <summary>Why the lookup could not run (invalid selector, host not found, no open shadow root), or null.</summary>
    public string? Error { get; init; }
}

/// <summary>The browser side of the locator checks, kept behind an interface so the rules run without a browser in tests.</summary>
public interface ILocatorProbe
{
    /// <summary>
    /// Looks <paramref name="value"/> up inside the search context reached through <paramref name="hostPath"/> (empty = the
    /// document) and reports the match count and, for exactly one match, the collector's record of that element.
    /// </summary>
    ProbeResult Probe(IReadOnlyList<string> hostPath, string kind, string value);
}

/// <summary>
/// Turns a saved element into verified locator candidates: builds them (<see cref="LocatorCandidateBuilder"/>), resolves
/// the shadow path host by host, and keeps the first three that pass every check on the live page: static checks
/// (<see cref="CandidateChecks"/>), exactly one match in the candidate's own search context, and that match is the
/// target (<see cref="ElementIdentity"/>). When nothing passes it says so; it never guesses.
/// </summary>
public static class LocatorResolver
{
    /// <summary>At most this many candidates are returned.</summary>
    public const int MaxCandidates = 3;

    /// <summary>The longest note.</summary>
    public const int MaxNoteLength = 160;

    /// <summary>Resolves candidates for <paramref name="target"/> (one of <paramref name="records"/>) against the live page behind <paramref name="probe"/>.</summary>
    public static LocatorResult Resolve(RawElementRecord target, IReadOnlyList<RawElementRecord> records, bool allowBrittle, ILocatorProbe probe)
    {
        var plan = LocatorCandidateBuilder.Build(target, records, allowBrittle);

        var hostPath = new List<string>();
        foreach (var host in plan.Hosts)
        {
            var chosen = host.Selectors.FirstOrDefault(selector => HostMatches(probe, hostPath, selector, host));
            if (chosen is null)
            {
                return new LocatorResult
                {
                    Note = Cut($"Shadow host <{host.Tag}> cannot be addressed uniquely (it needs a stable id, a data-testid or a unique tag)."),
                };
            }

            hostPath.Add(chosen);
        }

        return Verify(plan, target, hostPath, allowBrittle, probe, CandidateChecks.Evaluate, ElementIdentity.Matches, NoSignalNote);
    }

    private const string NoSignalNote = "No stable signal on this element (no test id, id, aria-label, name, placeholder, readable class or text).";

    /// <summary>
    /// The live half of resolving, shared by every domain: keeps the first <see cref="MaxCandidates"/> candidates of the
    /// plan that pass the static checks, match exactly one element, and whose match is the target. The domain supplies
    /// how a candidate's text is checked statically, how a live record is compared with the saved one, and the note for
    /// an element that has no candidate at all.
    /// </summary>
    internal static LocatorResult Verify(LocatorPlan plan, RawElementRecord target, IReadOnlyList<string> hostPath, bool allowBrittle,
        ILocatorProbe probe, Func<string, string, CandidateStaticChecks> evaluate, Func<RawElementRecord, RawElementRecord, bool> sameElement,
        string noSignalNote)
    {
        var accepted = new List<VerifiedCandidate>();
        int notUnique = 0, offTarget = 0, failedStatic = 0, errored = 0;
        foreach (var candidate in plan.Candidates)
        {
            if (accepted.Count == MaxCandidates)
            {
                break;
            }

            var checks = evaluate(candidate.Kind, candidate.Value);
            if (!checks.NoState || !checks.NonPositional || (!checks.NonVolatile && !candidate.IsBrittle))
            {
                failedStatic++;
                continue;
            }

            var found = probe.Probe(hostPath, candidate.Kind, candidate.Value);
            if (found.Error is not null)
            {
                errored++;
            }
            else if (found.Matches != 1 || found.Only is null)
            {
                notUnique++;
            }
            else if (!sameElement(found.Only, target))
            {
                offTarget++;
            }
            else
            {
                accepted.Add(new VerifiedCandidate { Candidate = candidate, ShadowPath = hostPath.ToArray(), Matches = 1, Static = checks });
            }
        }

        var rejected = notUnique + offTarget + failedStatic + errored;
        return new LocatorResult
        {
            Candidates = accepted,
            Rejected = rejected,
            Note = BuildNote(plan, accepted, allowBrittle, rejected, notUnique, offTarget, failedStatic, errored, noSignalNote),
        };
    }

    private static bool HostMatches(ILocatorProbe probe, IReadOnlyList<string> prefix, string selector, HostPlan host)
    {
        var found = probe.Probe(prefix, LocatorKinds.Css, selector);
        if (found.Error is not null || found.Matches != 1 || found.Only is null)
        {
            return false;
        }

        return host.Record is not null
            ? ElementIdentity.Matches(found.Only, host.Record)
            : found.Only.Tag == host.Tag && string.Equals(found.Only.Attr("id"), host.Id, StringComparison.Ordinal);
    }

    private static string BuildNote(LocatorPlan plan, IReadOnlyList<VerifiedCandidate> accepted, bool allowBrittle, int rejected,
        int notUnique, int offTarget, int failedStatic, int errored, string noSignalNote)
    {
        var parts = new List<string>();
        if (accepted.Count > 0)
        {
            if (accepted.Any(a => a.Candidate.IsBrittle))
            {
                parts.Add("Brittle: built on a generated token.");
            }

            if (accepted.Any(a => a.Static.FreeTextHasDigits))
            {
                parts.Add("Text contains digits and may be dynamic.");
            }

            if (rejected > 0)
            {
                parts.Add($"{rejected} other candidate(s) failed a check.");
            }

            return Cut(string.Join(' ', parts));
        }

        if (plan.Candidates.Count == 0)
        {
            parts.Add(noSignalNote);
        }
        else
        {
            var why = new List<string>();
            if (notUnique > 0) why.Add($"{notUnique} matched several elements or none");
            if (offTarget > 0) why.Add($"{offTarget} matched another element");
            if (failedStatic > 0) why.Add($"{failedStatic} failed static checks");
            if (errored > 0) why.Add($"{errored} could not run");
            parts.Add("No candidate passed: " + string.Join(", ", why) + ".");
        }

        if (!allowBrittle && plan.BrittleAvailable > 0)
        {
            parts.Add("Retry with --allow-brittle for a brittle one.");
        }

        return Cut(string.Join(' ', parts));
    }

    private static string Cut(string note) => note.Length <= MaxNoteLength ? note : note[..(MaxNoteLength - 3)] + "...";
}

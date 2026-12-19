using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>
/// Turns a saved UIA element into verified locator candidates, the desktop twin of <see cref="LocatorResolver"/>: builds
/// them (<see cref="DesktopLocatorCandidateBuilder"/>) and keeps the first three that pass every check on the live window:
/// static checks (<see cref="DesktopCandidateChecks"/>), exactly one match, and that match is the target
/// (<see cref="DesktopElementIdentity"/>). When nothing passes it says so; it never guesses.
/// </summary>
public static class DesktopLocatorResolver
{
    private const string NoSignalNote = "No stable signal on this element (no AutomationId, Name or readable ClassName, and no ancestor with a stable AutomationId).";

    /// <summary>Resolves candidates for <paramref name="target"/> (one of <paramref name="records"/>) against the live window behind <paramref name="probe"/>.</summary>
    public static LocatorResult Resolve(RawElementRecord target, IReadOnlyList<RawElementRecord> records, bool allowBrittle, ILocatorProbe probe)
    {
        var plan = DesktopLocatorCandidateBuilder.Build(target, records, allowBrittle);
        return LocatorResolver.Verify(plan, target, Array.Empty<string>(), allowBrittle, probe,
            DesktopCandidateChecks.Evaluate, DesktopElementIdentity.Matches, NoSignalNote);
    }
}

using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>
/// Whether a record the live probe read for an element in the window describes the same element as a saved record.
/// The UIA <c>RuntimeId</c> is the identity when both sides have one (it stays the same for the life of the element, so a
/// Name that changes, such as a calculator display, does not make the target look wrong). Without it the comparison falls
/// back to AutomationId, Name and ClassName. The control type is not compared: drivers spell a live element's tag
/// differently from the page source, and the candidate's own XPath already names it.
/// </summary>
public static class DesktopElementIdentity
{
    /// <summary>True when <paramref name="live"/> and <paramref name="saved"/> describe the same element.</summary>
    public static bool Matches(RawElementRecord live, RawElementRecord saved)
    {
        var liveId = live.Attr("RuntimeId");
        var savedId = saved.Attr("RuntimeId");
        if (!string.IsNullOrEmpty(liveId) && !string.IsNullOrEmpty(savedId))
        {
            return string.Equals(liveId, savedId, StringComparison.Ordinal);
        }

        return Same(live, saved, "AutomationId") && Same(live, saved, "Name") && Same(live, saved, "ClassName");
    }

    private static bool Same(RawElementRecord a, RawElementRecord b, string name)
        => string.Equals(a.Attr(name) ?? string.Empty, b.Attr(name) ?? string.Empty, StringComparison.Ordinal);
}

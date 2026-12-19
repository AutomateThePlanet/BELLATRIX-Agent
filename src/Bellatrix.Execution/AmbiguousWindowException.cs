namespace Bellatrix.Execution;

/// <summary>
/// A window title matched more than one top-level window by "contains" and none by exact title, so the target is a guess.
/// The CLI reports it as the error code <c>ambiguous_window</c> and lists <see cref="Candidates"/> (the full titles) in
/// <c>details</c>, so the caller can repeat the verb with one of them.
/// </summary>
public sealed class AmbiguousWindowException : InvalidOperationException
{
    /// <summary>The title that was asked for.</summary>
    public string WindowTitle { get; }

    /// <summary>The full titles of the windows that contain <see cref="WindowTitle"/>.</summary>
    public IReadOnlyList<string> Candidates { get; }

    /// <summary>Creates the error for <paramref name="windowTitle"/> and the titles of the windows it matched.</summary>
    public AmbiguousWindowException(string windowTitle, IReadOnlyList<string> candidates)
        : base($"The title '{windowTitle}' matches {candidates.Count} windows and none exactly: {string.Join(", ", candidates.Select(c => $"'{c}'"))}. Repeat with the full title of one of them.")
    {
        WindowTitle = windowTitle;
        Candidates = candidates;
    }
}

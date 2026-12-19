namespace Bellatrix.Execution;

/// <summary>
/// A window title does not pick one top-level window: it matched several by "contains" and none exactly, or several windows have
/// exactly that title. The target would be a guess. The CLI reports it as the error code <c>ambiguous_window</c> and lists
/// <see cref="Candidates"/> (the full titles) in <c>details</c>, so the caller can repeat the verb with a title that is unique.
/// </summary>
public sealed class AmbiguousWindowException : InvalidOperationException
{
    /// <summary>The title that was asked for.</summary>
    public string WindowTitle { get; }

    /// <summary>The full titles of the windows the title matched.</summary>
    public IReadOnlyList<string> Candidates { get; }

    /// <summary>Creates the error for <paramref name="windowTitle"/> and the titles of the windows it matched; <paramref name="exact"/> is true when they all equal it.</summary>
    public AmbiguousWindowException(string windowTitle, IReadOnlyList<string> candidates, bool exact = false)
        : base(exact
            ? $"{candidates.Count} windows have exactly the title '{windowTitle}', so it cannot tell them apart. Close the one you do not mean, or give the window a unique title."
            : $"The title '{windowTitle}' matches {candidates.Count} windows and none exactly: {string.Join(", ", candidates.Select(c => $"'{c}'"))}. Repeat with the full title of one of them.")
    {
        WindowTitle = windowTitle;
        Candidates = candidates;
    }
}

namespace Bellatrix.Execution;

/// <summary>
/// A desktop <c>reattach-session</c> did not finish within its time budget (<see cref="DesktopSessionManager.DefaultReattachBudget"/>
/// unless <c>McpSettings__ReattachTimeoutSeconds</c> says otherwise): the window was not found within the retries, or the driver did
/// not answer in time. The CLI reports it as the error code <c>reattach_timeout</c>. The session is left exactly as it was.
/// </summary>
public sealed class ReattachTimeoutException : TimeoutException
{
    /// <summary>The title that was asked for.</summary>
    public string WindowTitle { get; }

    /// <summary>The time budget that ran out.</summary>
    public TimeSpan Budget { get; }

    /// <summary>Creates the error for <paramref name="windowTitle"/>; <paramref name="message"/> replaces the default text.</summary>
    public ReattachTimeoutException(string windowTitle, TimeSpan budget, string? message = null)
        : base(message ?? $"Re-attaching to the window '{windowTitle}' did not finish within {budget.TotalSeconds:0.#} s: the driver did not answer in time. The session was not changed and still answers; check that the driver responds and the window exists, then repeat.")
    {
        WindowTitle = windowTitle;
        Budget = budget;
    }
}

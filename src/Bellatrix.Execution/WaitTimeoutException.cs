namespace Bellatrix.Execution;

/// <summary>
/// A <c>wait-visible</c> / <c>wait-enabled</c> / <c>wait-gone</c> whose condition did not hold within the timeout. The CLI reports it as
/// <c>wait_timeout</c> with the condition and the timeout as details.
/// </summary>
public sealed class WaitTimeoutException : TimeoutException
{
    public WaitTimeoutException(string condition, int timeoutMs, string locator)
        : base($"Timed out after {timeoutMs} ms waiting for the element to be {condition}: {locator}")
    {
        Condition = condition;
        TimeoutMs = timeoutMs;
        Locator = locator;
    }

    /// <summary>What was waited for: <c>visible</c>, <c>enabled</c> or <c>gone</c>.</summary>
    public string Condition { get; }

    /// <summary>The timeout that elapsed, in milliseconds.</summary>
    public int TimeoutMs { get; }

    /// <summary>The XPath that was polled.</summary>
    public string Locator { get; }
}

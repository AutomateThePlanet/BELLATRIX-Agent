using System.Net.Http;
using System.Net.Sockets;
using Bellatrix.Cli.Output;
using OpenQA.Selenium;

namespace Bellatrix.Cli;

/// <summary>
/// Turns a failure of a driver call into the error code of the JSON envelope. The same classifier serves the desktop, web and
/// mobile runners, so one failure has one code in every domain.
/// <para>
/// <c>driver_unreachable</c> is only for a failure to connect (nothing answered, the connection broke or timed out, the local driver
/// could not be started). When the driver answered with an error, that answer decides the code: <c>element_not_interactable</c>,
/// <c>stale_element</c>, <c>invalid_selector</c>, <c>no_such_window</c>, <c>javascript_error</c>, <c>wait_timeout</c>,
/// <c>element_not_found</c>, or <c>driver_error</c> for any other answer. The chain of inner exceptions is walked, because the
/// services wrap a driver failure (desktop: "Failed to click element: ...") and the wrapper's message is kept. An exception with
/// no driver failure in its chain is not classified (the caller reports the generic <c>error</c>).
/// </para>
/// </summary>
internal static class DriverErrors
{
    /// <summary>The code for a failure, or null when no driver call failed in it.</summary>
    internal static string? Classify(Exception ex)
    {
        var chain = Chain(ex);
        if (!chain.Any(e => e is WebDriverException))
        {
            return null;
        }

        if (IsConnectionFailure(chain))
        {
            return "driver_unreachable";
        }

        foreach (var e in chain)
        {
            var code = Answered(e);
            if (code is not null)
            {
                return code;
            }
        }

        return "driver_error";
    }

    /// <summary>Writes the error envelope for a failure: the classified code, else the generic <c>error</c>.</summary>
    /// <param name="ex">What failed.</param>
    /// <param name="unreachableMessage">The "start your driver" text, used only for <c>driver_unreachable</c>.</param>
    internal static int Report(Exception ex, string unreachableMessage)
    {
        var code = Classify(ex);
        return code switch
        {
            null => JsonOutput.Error("error", ex.Message),
            "driver_unreachable" => JsonOutput.Error(code, $"{unreachableMessage} ({ex.Message})"),
            _ => JsonOutput.Error(code, ex.Message),
        };
    }

    // What the driver said.
    private static string? Answered(Exception e) => e switch
    {
        InvalidSelectorException => "invalid_selector",
        StaleElementReferenceException => "stale_element",
        ElementNotInteractableException or ElementClickInterceptedException or InvalidElementStateException => "element_not_interactable",
        NoSuchWindowException => "no_such_window",
        JavaScriptException => "javascript_error",
        WebDriverTimeoutException => "wait_timeout",
        NoSuchElementException => "element_not_found",
        _ => null,
    };

    // Called with a chain that holds a WebDriverException: an inner socket/HTTP failure, a timed-out request, or a driver that
    // could not be started at all means that nothing answered.
    private static bool IsConnectionFailure(IReadOnlyList<Exception> chain)
    {
        foreach (var e in chain)
        {
            if (e is HttpRequestException or SocketException or TaskCanceledException or TimeoutException
                or DriverServiceNotFoundException or NoSuchDriverException)
            {
                return true;
            }

            if (e.GetType() == typeof(WebDriverException)
                && (e.Message.StartsWith("Cannot start the driver service", StringComparison.Ordinal)
                    || e.Message.StartsWith("The HTTP request to the remote WebDriver server", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static List<Exception> Chain(Exception root)
    {
        var chain = new List<Exception>();
        var pending = new Queue<Exception>();
        pending.Enqueue(root);
        while (pending.Count > 0 && chain.Count < 32)
        {
            var e = pending.Dequeue();
            chain.Add(e);
            if (e is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Enqueue(inner);
                }
            }
            else if (e.InnerException is not null)
            {
                pending.Enqueue(e.InnerException);
            }
        }

        return chain;
    }
}

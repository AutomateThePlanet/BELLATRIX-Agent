using OpenQA.Selenium;
using OpenQA.Selenium.Appium;
using OpenQA.Selenium.Remote;

namespace Bellatrix.Execution.SessionMounting;

/// <summary>
/// The core of attach-by-id: a command executor that suppresses the W3C
/// <c>NewSession</c> handshake and instead binds the driver to a <em>pre-existing</em> server
/// session id read from the <see cref="SessionStore"/>. Every other command is forwarded to
/// the real server at <c>/session/{id}/...</c>. This lets a fresh, daemon-less CLI process mount
/// onto a session the driver server still holds, rather than creating a new one.
/// </summary>
public sealed class AttachExistingSessionExecutor : HttpCommandExecutor
{
    private readonly string _sessionId;
    private readonly IReadOnlyDictionary<string, object>? _caps;

    public AttachExistingSessionExecutor(
        Uri serverUri, string sessionId, TimeSpan commandTimeout, IReadOnlyDictionary<string, object>? caps = null)
        : base(serverUri, commandTimeout)
    {
        _sessionId = sessionId ?? throw new ArgumentNullException(nameof(sessionId));
        _caps = caps;
    }

    /// <summary>The existing server session id this executor mounts onto.</summary>
    public string SessionId => _sessionId;

    /// <summary>
    /// Pure decision: is this the session-creation command that must be intercepted rather than
    /// sent to the server? Exposed for unit testing without a live driver.
    /// </summary>
    public static bool IsNewSessionCommand(string? commandName)
        => string.Equals(commandName, DriverCommand.NewSession, StringComparison.Ordinal);

    /// <summary>
    /// Builds the synthetic <c>NewSession</c> response that reports the already-open session id, so
    /// the constructed driver believes it created a session but is in fact bound to the existing one.
    /// Replays the cached capabilities from the original session when available, so the
    /// driver's <c>Capabilities</c> reflect the live session; falls back to an empty bag otherwise
    /// (the verified default behavior).
    /// </summary>
    public Response BuildAttachResponse()
        => new(
            _sessionId,
            _caps is null ? new Dictionary<string, object>() : new Dictionary<string, object>(_caps),
            WebDriverResult.Success);

    /// <summary>
    /// WinAppDriver 1.2 names an element <c>{"ELEMENT": id}</c> (JSON Wire) where Selenium 4 reads only the W3C key
    /// <c>element-6066-11e4-a52e-4f735466cecf</c> and throws "The specified dictionary does not contain an element reference".
    /// Adds the W3C key next to every such reference in a response; a response that already has it (W3C drivers, NovaWindows)
    /// is left as it is.
    /// </summary>
    public static Response WithW3CElementKeys(Response response)
    {
        AddW3CElementKey(response.Value);
        return response;
    }

    /// <summary>
    /// WinAppDriver 1.2 answers a malformed XPath with the JSON Wire error <c>{"status":19,"value":{"error":"XPath Lookup Error",
    /// "message":"Invalid XPath expression: ..."}}</c> (seen in the Desktop E2E job). Selenium 4 knows only W3C error strings, so it
    /// throws a plain <see cref="WebDriverException"/>; the error becomes the W3C <c>invalid selector</c>, so the CLI reports
    /// <c>invalid_selector</c>. Any other answer is left as it is.
    /// </summary>
    public static Response WithW3CErrors(Response response)
    {
        if (response.Status != WebDriverResult.Success
            && response.Value is Dictionary<string, object?> error
            && error.TryGetValue("error", out var name)
            && string.Equals(name as string, LegacyXPathLookupError, StringComparison.Ordinal))
        {
            error["error"] = "invalid selector";
            return new Response(response.SessionId, error, WebDriverResult.InvalidSelector);
        }

        return response;
    }

    private const string LegacyXPathLookupError = "XPath Lookup Error";
    private const string LegacyElementKey = "ELEMENT";
    private const string W3CElementKey = "element-6066-11e4-a52e-4f735466cecf";

    private static void AddW3CElementKey(object? value)
    {
        switch (value)
        {
            case Dictionary<string, object?> dictionary:
                if (dictionary.TryGetValue(LegacyElementKey, out var id) && !dictionary.ContainsKey(W3CElementKey))
                {
                    dictionary[W3CElementKey] = id;
                }

                foreach (var child in dictionary.Values.ToList())
                {
                    AddW3CElementKey(child);
                }

                break;
            case string:
                break;
            case System.Collections.IEnumerable items:
                foreach (var item in items)
                {
                    AddW3CElementKey(item);
                }

                break;
        }
    }

    public override Response Execute(Command commandToExecute)
    {
        if (IsNewSessionCommand(commandToExecute.Name))
        {
            return BuildAttachResponse();
        }

        return WithW3CErrors(WithW3CElementKeys(base.Execute(commandToExecute)));
    }

    /// <summary>
    /// <see cref="AppiumDriver"/>'s session-start path calls the async overload, not <see cref="Execute"/>
    /// — confirmed by tracing which override the .NET client actually invokes when constructing a driver
    /// (live-validated). Without this override, NewSession would still be sent to the real server despite
    /// <see cref="Execute"/> being intercepted, defeating attach-by-id.
    /// </summary>
    public override Task<Response> ExecuteAsync(Command commandToExecute)
    {
        if (IsNewSessionCommand(commandToExecute.Name))
        {
            return Task.FromResult(BuildAttachResponse());
        }

        return ExecuteAndNormalizeAsync(commandToExecute);
    }

    private async Task<Response> ExecuteAndNormalizeAsync(Command commandToExecute)
        => WithW3CErrors(WithW3CElementKeys(await base.ExecuteAsync(commandToExecute).ConfigureAwait(false)));
}

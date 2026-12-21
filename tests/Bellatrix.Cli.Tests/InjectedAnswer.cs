namespace Bellatrix.Cli.Tests;

/// <summary>
/// An answer a fake driver server gives to every request whose path ends with <see cref="PathSuffix"/> (and whose method is
/// <see cref="Method"/> when set): a W3C error body, or a JSON Wire body as WinAppDriver 1.2 writes it.
/// </summary>
public sealed record InjectedAnswer(string PathSuffix, int Status, string Body, string? Method = null)
{
    /// <summary>A W3C error answer: <c>{"value":{"error","message","stacktrace"}}</c>.</summary>
    public static InjectedAnswer W3c(string pathSuffix, int status, string error, string message, string? method = null)
        => new(pathSuffix, status, "{\"value\":{\"error\":\"" + error + "\",\"message\":\"" + message + "\",\"stacktrace\":\"\"}}", method);

    /// <summary>
    /// A JSON Wire (legacy) error answer, as WinAppDriver 1.2 answers: <c>{"status": n, "value": {"error", "message"}}</c>;
    /// with a null <paramref name="error"/> the value holds only the message.
    /// </summary>
    public static InjectedAnswer JsonWire(string pathSuffix, int httpStatus, int wireStatus, string? error, string message, string? method = null)
        => new(pathSuffix, httpStatus, "{\"sessionId\":\"existing-session-id\",\"status\":" + wireStatus + ",\"value\":{"
            + (error is null ? "" : "\"error\":\"" + error + "\",") + "\"message\":\"" + message + "\"}}", method);

    public bool Matches(string method, string path)
        => path.EndsWith(PathSuffix, StringComparison.Ordinal) && (Method is null || string.Equals(Method, method, StringComparison.Ordinal));
}

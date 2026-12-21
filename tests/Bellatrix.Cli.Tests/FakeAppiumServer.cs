using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Bellatrix.Cli.Tests;

/// <summary>One request the fake server received.</summary>
public sealed record RecordedRequest(string Method, string Path, string Body);

/// <summary>
/// Minimal in-process stand-in for a WinAppDriver/Appium server, used to prove the attach-by-id
/// mounting path (<see cref="Bellatrix.Execution.DesktopSessionManager.MountExisting"/>) forwards
/// real commands over the wire without ever re-issuing <c>NewSession</c>. Matches responses by
/// request-path suffix rather than replicating the full W3C route table, so it stays robust to
/// exact route detail while still exercising a genuine HTTP round trip — no external
/// application or real Appium/WinAppDriver install required.
/// </summary>
public sealed class FakeAppiumServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly Thread _thread;
    private volatile bool _stop;

    public string BaseUrl { get; }
    public int NewSessionRequestCount;
    public bool ClickReceived;
    public bool ClearReceived;
    public bool TypeTextReceived;

    /// <summary>The JSON body of the last NewSession (<c>POST /session</c>) request, so a test can check the capabilities sent.</summary>
    public string? LastNewSessionBody;

    /// <summary>When set, the answer to the new-session request (with <see cref="NewSessionStatus"/>), instead of a W3C success.</summary>
    public volatile string? NewSessionResponse;

    /// <summary>Answers element lookups the way WinAppDriver 1.2 does (JSON Wire: <c>{"ELEMENT": id}</c>, no W3C element key).</summary>
    public volatile bool LegacyElementKey;

    private string ElementKey => LegacyElementKey ? "ELEMENT" : "element-6066-11e4-a52e-4f735466cecf";

    /// <summary>The HTTP status of the new-session answer.</summary>
    public volatile int NewSessionStatus = 200;

    /// <summary>Every new-session request body, oldest first.</summary>
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> NewSessionBodies = new();

    /// <summary>When true, every element-lookup POST responds with a W3C "no such element" 404 —
    /// used to exercise <c>DesktopSessionManager</c>'s window-lookup retry-exhaustion path.</summary>
    public bool AlwaysFailFindElement { get; set; }

    /// <summary>The page source (<c>GET /source</c>) the server returns; default an empty window.</summary>
    public volatile string PageSource = "<Window/>";

    /// <summary>What <c>GET .../displayed</c> answers (an element that exists but is hidden answers false).</summary>
    public volatile bool DisplayedAnswer = true;

    /// <summary>What <c>GET .../enabled</c> answers (an element that exists but is disabled answers false).</summary>
    public volatile bool EnabledAnswer = true;

    /// <summary>When true, <c>displayed</c> and <c>enabled</c> answer a W3C "unknown error" 500 instead of a value, a protocol failure that is not "no such element".</summary>
    public volatile bool FailElementState;

    /// <summary>The window title (<c>GET /title</c>) the server returns.</summary>
    public volatile string Title = "FakeWindowTitle";

    /// <summary>
    /// When true, <c>POST /elements</c> evaluates the XPath over <see cref="PageSource"/> (real, case-sensitive XML) and the
    /// attribute endpoint reads the matched element's XML attributes, so a locator can be checked over real HTTP.
    /// </summary>
    public volatile bool EvaluateXPath;

    private volatile List<System.Xml.Linq.XElement> _matched = new();

    /// <summary>
    /// When true, every new session gets its own id (<c>sess-1</c>, <c>sess-2</c>...), <c>DELETE /session/{id}</c> is recorded in
    /// <see cref="DeletedSessions"/> and ends that session: later requests on it answer <c>invalid session id</c>. Off by default
    /// (every session is then <c>unexpected-real-session</c> and a delete is a no-op).
    /// </summary>
    public volatile bool TrackSessions;

    /// <summary>The ids of the sessions that were ended with <c>DELETE /session/{id}</c>, in order (see <see cref="TrackSessions"/>).</summary>
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> DeletedSessions = new();

    /// <summary>
    /// When set, every element lookup (<c>POST .../element</c> and <c>.../elements</c>) blocks until the gate is opened (at most 20 s),
    /// like a driver that walks a huge UI tree. The server answers one request at a time, so it answers nothing else meanwhile.
    /// </summary>
    public volatile ManualResetEventSlim? HoldElementLookups;

    /// <summary>When set, every request that matches it is answered with this error instead of its normal answer (checked first).</summary>
    public volatile InjectedAnswer? Inject;

    /// <summary>Every request the server received, oldest first (method, path, body).</summary>
    public readonly System.Collections.Concurrent.ConcurrentQueue<RecordedRequest> Requests = new();

    /// <summary>Called with (method, path) for every request, before it is answered: a test uses it to change what the server says next.</summary>
    public volatile Action<string, string>? OnRequest;

    /// <summary>Answers of <c>GET .../attribute/{name}</c> by attribute name (a null value answers JSON null), checked before the XML attributes.</summary>
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> Attributes = new();

    /// <summary>What <c>GET .../text</c> answers.</summary>
    public volatile string TextAnswer = "FakeElementText";

    /// <summary>The JSON literal <c>POST .../execute/sync</c> answers (default null), e.g. <c>"\"Off\""</c>.</summary>
    public volatile string ExecuteAnswer = "null";

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _dead = new();
    private int _sessionCounter;

    public FakeAppiumServer()
    {
        var port = GetFreeTcpPort();
        BaseUrl = $"http://127.0.0.1:{port}/";
        _listener = new HttpListener();
        _listener.Prefixes.Add(BaseUrl);
        _listener.Start();
        _thread = new Thread(Loop) { IsBackground = true };
        _thread.Start();
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private void Loop()
    {
        while (!_stop)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = _listener.GetContext();
            }
            catch (Exception)
            {
                return;
            }

            try
            {
                Handle(ctx);
            }
            catch (Exception)
            {
                // best-effort fake server; swallow so the accept loop keeps running
            }
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        var path = ctx.Request.Url!.AbsolutePath;
        var method = ctx.Request.HttpMethod;
        string json;
        var status = 200;

        string requestBody;
        using (var bodyReader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
        {
            requestBody = bodyReader.ReadToEnd();
        }

        Requests.Enqueue(new RecordedRequest(method, path, requestBody));
        OnRequest?.Invoke(method, path);

        if (method == "POST" && (path.EndsWith("/elements", StringComparison.Ordinal) || path.EndsWith("/element", StringComparison.Ordinal)))
        {
            HoldElementLookups?.Wait(TimeSpan.FromSeconds(20));
        }

        var sessionMatch = TrackSessions ? System.Text.RegularExpressions.Regex.Match(path, "^/session/([^/]+)") : System.Text.RegularExpressions.Match.Empty;

        if (Inject is { } injected && injected.Matches(method, path))
        {
            status = injected.Status;
            json = injected.Body;
        }
        else if (sessionMatch.Success && method == "DELETE" && path.TrimEnd('/') == "/session/" + sessionMatch.Groups[1].Value)
        {
            DeletedSessions.Enqueue(sessionMatch.Groups[1].Value);
            _dead[sessionMatch.Groups[1].Value] = 0;
            json = "{\"value\":null}";
        }
        else if (sessionMatch.Success && _dead.ContainsKey(sessionMatch.Groups[1].Value))
        {
            status = 404;
            json = "{\"value\":{\"error\":\"invalid session id\",\"message\":\"invalid session id: the session was ended\",\"stacktrace\":\"\"}}";
        }
        else if (method == "POST" && path.EndsWith("/session", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref NewSessionRequestCount);
            using (var reader = new StringReader(requestBody))
            {
                LastNewSessionBody = reader.ReadToEnd();
                NewSessionBodies.Enqueue(LastNewSessionBody);
            }

            var sessionId = TrackSessions ? "sess-" + Interlocked.Increment(ref _sessionCounter) : "unexpected-real-session";
            json = NewSessionResponse ?? "{\"value\":{\"sessionId\":\"" + sessionId + "\",\"capabilities\":{}}}";
            status = NewSessionStatus;
        }
        else if (AlwaysFailFindElement && method == "POST" && path.EndsWith("/element", StringComparison.Ordinal))
        {
            status = 404;
            json = "{\"value\":{\"error\":\"no such element\",\"message\":\"no such element: Unable to locate element\",\"stacktrace\":\"\"}}";
        }
        else if (EvaluateXPath && method == "POST" && path.EndsWith("/elements", StringComparison.Ordinal))
        {
            string xpath;
            using (var reader = new StringReader(requestBody))
            {
                xpath = System.Text.Json.JsonDocument.Parse(reader.ReadToEnd()).RootElement.GetProperty("value").GetString()!;
            }

            try
            {
                _matched = System.Xml.XPath.Extensions.XPathSelectElements(System.Xml.Linq.XDocument.Parse(PageSource), xpath).ToList();
                json = "{\"value\":[" + string.Join(",", _matched.Select((_, i) => "{\"" + ElementKey + "\":\"e" + i + "\"}")) + "]}";
            }
            catch (System.Xml.XPath.XPathException)
            {
                status = 400;
                json = "{\"value\":{\"error\":\"invalid selector\",\"message\":\"invalid selector: bad xpath\",\"stacktrace\":\"\"}}";
            }
        }
        else if (EvaluateXPath && method == "POST" && path.EndsWith("/element", StringComparison.Ordinal))
        {
            string xpath;
            using (var reader = new StringReader(requestBody))
            {
                xpath = System.Text.Json.JsonDocument.Parse(reader.ReadToEnd()).RootElement.GetProperty("value").GetString()!;
            }

            _matched = System.Xml.XPath.Extensions.XPathSelectElements(System.Xml.Linq.XDocument.Parse(PageSource), xpath).ToList();
            if (_matched.Count == 0)
            {
                status = 404;
                json = "{\"value\":{\"error\":\"no such element\",\"message\":\"no such element: Unable to locate element\",\"stacktrace\":\"\"}}";
            }
            else
            {
                json = "{\"value\":{\"" + ElementKey + "\":\"e0\"}}";
            }
        }
        else if (path.EndsWith("/click", StringComparison.Ordinal))
        {
            ClickReceived = true;
            json = "{\"value\":null}";
        }
        else if (path.EndsWith("/clear", StringComparison.Ordinal))
        {
            ClearReceived = true;
            json = "{\"value\":null}";
        }
        else if (path.EndsWith("/value", StringComparison.Ordinal) && method == "POST")
        {
            TypeTextReceived = true;
            json = "{\"value\":null}";
        }
        else if (path.EndsWith("/text", StringComparison.Ordinal))
        {
            json = "{\"value\":" + System.Text.Json.JsonSerializer.Serialize(TextAnswer) + "}";
        }
        else if (method == "POST" && path.EndsWith("/execute/sync", StringComparison.Ordinal))
        {
            json = "{\"value\":" + ExecuteAnswer + "}";
        }
        else if (path.Contains("/attribute/", StringComparison.Ordinal) && Attributes.TryGetValue(path.Split('/')[^1], out var overridden))
        {
            json = "{\"value\":" + (overridden is null ? "null" : System.Text.Json.JsonSerializer.Serialize(overridden)) + "}";
        }
        else if (EvaluateXPath && path.Contains("/attribute/", StringComparison.Ordinal))
        {
            var segments = path.Split('/');
            var index = int.Parse(segments[Array.IndexOf(segments, "element") + 1][1..]);
            var element = _matched[index];
            var attribute = (string?)element.Attribute(segments[^1]);
            json = "{\"value\":" + (attribute is null ? "null" : System.Text.Json.JsonSerializer.Serialize(attribute)) + "}";
        }
        else if (path.Contains("/attribute/", StringComparison.Ordinal))
        {
            json = "{\"value\":\"FakeAttributeValue\"}";
        }
        else if (FailElementState && (path.EndsWith("/displayed", StringComparison.Ordinal) || path.EndsWith("/enabled", StringComparison.Ordinal)))
        {
            status = 500;
            json = "{\"value\":{\"error\":\"unknown error\",\"message\":\"unknown error: the UI Automation call failed\",\"stacktrace\":\"\"}}";
        }
        else if (path.EndsWith("/displayed", StringComparison.Ordinal))
        {
            json = "{\"value\":" + (DisplayedAnswer ? "true" : "false") + "}";
        }
        else if (path.EndsWith("/enabled", StringComparison.Ordinal))
        {
            json = "{\"value\":" + (EnabledAnswer ? "true" : "false") + "}";
        }
        else if (path.EndsWith("/title", StringComparison.Ordinal))
        {
            json = "{\"value\":" + System.Text.Json.JsonSerializer.Serialize(Title) + "}";
        }
        else if (path.EndsWith("/source", StringComparison.Ordinal))
        {
            json = "{\"value\":" + System.Text.Json.JsonSerializer.Serialize(PageSource) + "}";
        }
        else if (path.EndsWith("/screenshot", StringComparison.Ordinal))
        {
            json = "{\"value\":\"" + Convert.ToBase64String(new byte[] { 1, 2, 3 }) + "\"}";
        }
        else if (method == "POST" && path.EndsWith("/element", StringComparison.Ordinal))
        {
            json = "{\"value\":{\"element-6066-11e4-a52e-4f735466cecf\":\"fake-element-1\"}}";
        }
        else
        {
            json = "{\"value\":null}";
        }

        var bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        ctx.Response.OutputStream.Close();
    }

    public void Dispose()
    {
        _stop = true;
        try { _listener.Stop(); } catch (Exception) { /* best-effort teardown */ }
        try { _listener.Close(); } catch (Exception) { /* best-effort teardown */ }
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OpenQA.Selenium;
using OpenQA.Selenium.Appium;

namespace Bellatrix.Execution.SessionMounting;

/// <summary>
/// Creates a WinAppDriver 1.2 session. WinAppDriver answers every W3C new-session request
/// (<c>capabilities.alwaysMatch</c> / <c>firstMatch</c>, prefixed or not, flat or under <c>appium:options</c>) with
/// "Bad capabilities. Specify either app or appTopLevelWindow"; it reads only the legacy
/// <c>{"desiredCapabilities": {...}}</c> body (checked against WinAppDriver 1.2.2009 in the Desktop E2E job,
/// <c>capability-probe.json</c>). So the session is opened with that body, and the driver is then bound to the new session
/// id with the same executor attach-by-id uses; every later command is the ordinary Selenium one.
/// </summary>
internal static class WinAppDriverSession
{
    /// <summary>The legacy capabilities WinAppDriver reads: the caller's keys as they are, plus <c>platformName</c>.</summary>
    internal static string BuildBody(IReadOnlyDictionary<string, object> capabilities)
    {
        var caps = new Dictionary<string, object> { ["platformName"] = "Windows" };
        foreach (var (key, value) in capabilities)
        {
            if (key != "automationName")   // a NovaWindows / Appium key; WinAppDriver has no use for it
            {
                caps[key] = value;
            }
        }

        return JsonSerializer.Serialize(new Dictionary<string, object> { ["desiredCapabilities"] = caps });
    }

    internal static AppiumDriver Create(Uri serverUri, IReadOnlyDictionary<string, object> capabilities, TimeSpan timeout)
    {
        var (sessionId, returned) = Open(serverUri, BuildBody(capabilities), timeout);

        var executor = new AttachExistingSessionExecutor(serverUri, sessionId, timeout, returned);
        var options = new AppiumOptions { PlatformName = "Windows" };
        return new AttachedWindowsDriver(executor, options.ToCapabilities());
    }

    private static (string SessionId, IReadOnlyDictionary<string, object> Capabilities) Open(Uri serverUri, string body, TimeSpan timeout)
    {
        using var client = new HttpClient { Timeout = timeout };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(serverUri.AbsoluteUri.TrimEnd('/') + "/session"))
        {
            Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
        };

        string text;
        HttpStatusCode status;
        try
        {
            using var response = client.Send(request);
            status = response.StatusCode;
            using var reader = new StreamReader(response.Content.ReadAsStream(), Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new WebDriverException($"Cannot start a WinAppDriver session at {serverUri}: {ex.Message}", ex);
        }

        JsonElement root;
        try
        {
            root = JsonDocument.Parse(text).RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new WebDriverException($"WinAppDriver answered the new-session request with HTTP {(int)status} and no JSON: {text}");
        }

        var value = root.TryGetProperty("value", out var v) ? v : default;
        var sessionId = root.TryGetProperty("sessionId", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()
            : value.ValueKind == JsonValueKind.Object && value.TryGetProperty("sessionId", out var vs) && vs.ValueKind == JsonValueKind.String ? vs.GetString()
            : null;
        if ((int)status >= 400 || string.IsNullOrEmpty(sessionId))
        {
            var message = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("message", out var m) ? m.GetString() : text;
            throw new WebDriverException(message ?? text);
        }

        var returned = new Dictionary<string, object>();
        var capsElement = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("capabilities", out var c) ? c : value;
        if (capsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in capsElement.EnumerateObject())
            {
                if (property.Name != "sessionId")
                {
                    returned[property.Name] = property.Value.ValueKind switch
                    {
                        JsonValueKind.String => property.Value.GetString()!,
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Number => property.Value.GetRawText(),
                        _ => property.Value.GetRawText(),
                    };
                }
            }
        }

        return (sessionId!, returned);
    }
}

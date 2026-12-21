using Bellatrix.Execution.SessionMounting;
using Microsoft.Extensions.Logging;
using OpenQA.Selenium;
using OpenQA.Selenium.Appium;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace Bellatrix.Execution;

/// <summary>
/// Manages Windows desktop application sessions supporting both WinAppDriver and NovaWindows driver.
/// Uses the same approach as BELLATRIX WrappedWebDriverCreateService.
/// Tracks per-session last-activity time and runs a background watchdog that closes idle sessions
/// older than <see cref="DesktopMcpSettings.SessionTimeoutMinutes"/>.
/// </summary>
public class DesktopSessionManager : IDisposable
{
    private sealed class SessionEntry
    {
        public required AppiumDriver Driver { get; set; }
        public DateTime LastActivityUtc { get; set; }
    }

    private readonly ConcurrentDictionary<string, SessionEntry> _sessions = new();
    private readonly ILogger<DesktopSessionManager> _logger;
    private readonly DesktopMcpSettings _settings;
    private readonly Timer? _watchdogTimer;
    private const string DefaultServerUrl = "http://127.0.0.1:4723";

    /// <summary>The overall time budget of one <see cref="ReattachSession"/> (the documented 15 retries x 2 s), unless a setting or the caller says otherwise.</summary>
    public static readonly TimeSpan DefaultReattachBudget = TimeSpan.FromSeconds(30);

    public DesktopSessionManager(ILogger<DesktopSessionManager> logger, DesktopMcpSettings settings)
    {
        _logger = logger;
        _settings = settings;

        if (_settings.SessionTimeoutMinutes > 0)
        {
            // Run the idle check at a cadence of min(1min, timeout/4) so short timeouts still fire promptly.
            var periodMs = Math.Max(10_000, Math.Min(60_000, _settings.SessionTimeoutMinutes * 60_000 / 4));
            _watchdogTimer = new Timer(WatchdogTick, null, periodMs, periodMs);
            _logger.LogInformation("Session watchdog enabled — closing sessions idle > {Minutes}m (check every {PeriodMs}ms)",
                _settings.SessionTimeoutMinutes, periodMs);
        }
        else
        {
            _logger.LogInformation("Session watchdog disabled (SessionTimeoutMinutes=0)");
        }
    }

    /// <summary>
    /// Starts a new desktop application session for the given app definition.
    /// Per-app fields (Path, WorkingDirectory, Arguments) come from <paramref name="app"/>;
    /// global driver behavior (timeouts, log file, additional capabilities) comes from <paramref name="settings"/>.
    /// </summary>
    public string StartSession(DesktopAppDefinition app, string driverType = "WinAppDriver", string? sessionId = null, string? serverUrl = null, DesktopMcpSettings? settings = null)
    {
        sessionId ??= Guid.NewGuid().ToString();
        serverUrl ??= DefaultServerUrl;

        try
        {
            if (settings?.KillExistingApps == true)
            {
                KillExistingAppInstances(app.Path);
            }

            var appiumOptions = new Dictionary<string, object>
            {
                { "app", app.Path }
            };

            ApplyAppOptions(appiumOptions, app);
            ApplySettingsToCapabilities(appiumOptions, settings);

            var driver = CreateDriver(serverUrl, driverType, appiumOptions, settings?.CreateSessionTimeout);

            if (!TryAddSession(sessionId, driver))
            {
                driver.Quit();
                throw new InvalidOperationException($"Session {sessionId} already exists");
            }

            _logger.LogInformation("Started {DriverType} session {SessionId} for app '{AppName}' ({AppPath})", driverType, sessionId, app.Name, app.Path);
            return sessionId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start {DriverType} session for app '{AppName}' ({AppPath})", driverType, app.Name, app.Path);
            throw;
        }
    }

    /// <summary>
    /// Attaches to an existing application window by title. <paramref name="retryCount"/>/
    /// <paramref name="retryDelayMs"/> default to the production values (10 / 2000ms) and only exist
    /// so tests can exercise the retry-exhaustion path without waiting 20 seconds.
    /// </summary>
    public string AttachToWindow(string windowTitle, string driverType = "WinAppDriver", string? sessionId = null, string? serverUrl = null, DesktopMcpSettings? settings = null, int retryCount = 10, int retryDelayMs = 2000)
    {
        sessionId ??= Guid.NewGuid().ToString();
        serverUrl ??= DefaultServerUrl;

        try
        {
            var (windowHandle, rootDriver) = FindWindowByTitle(serverUrl, driverType, windowTitle, retryCount, retryDelayMs);
            rootDriver.Quit();

            // Create session attached to specific window
            var windowOptions = new Dictionary<string, object>
            {
                { "appTopLevelWindow", windowHandle }
            };
            ApplyIdleTimeout(windowOptions, settings);

            var driver = CreateDriver(serverUrl, driverType, windowOptions, settings?.CreateSessionTimeout);

            if (!TryAddSession(sessionId, driver))
            {
                driver.Quit();
                throw new InvalidOperationException($"Session {sessionId} already exists");
            }

            _logger.LogInformation("Attached to window '{WindowTitle}' with {DriverType} session {SessionId}", windowTitle, driverType, sessionId);
            return sessionId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to attach to window '{WindowTitle}'", windowTitle);
            throw;
        }
    }

    /// <summary>
    /// Creates the desktop session driver using the same pattern as BELLATRIX WrappedWebDriverCreateService.
    /// NovaWindows gets the capabilities nested under "appium:options". WinAppDriver 1.2 only reads the legacy
    /// "desiredCapabilities" form of the new-session request (it answers every W3C "capabilities" shape with "Bad
    /// capabilities. Specify either app or appTopLevelWindow"), so it is created by <see cref="WinAppDriverSession"/>.
    /// </summary>
    private static AppiumDriver CreateDriver(string serverUrl, string driverType, Dictionary<string, object> appiumOptions, int? createSessionTimeoutSeconds = null)
    {
        var timeout = createSessionTimeoutSeconds.HasValue
            ? TimeSpan.FromSeconds(createSessionTimeoutSeconds.Value)
            : TimeSpan.FromMinutes(10);

        var isNovaWindows = driverType.Equals("NovaWindows", StringComparison.OrdinalIgnoreCase);
        if (!isNovaWindows)
        {
            return WinAppDriverSession.Create(new Uri(serverUrl), appiumOptions, timeout);
        }

        // Appium 2.0 always requires automationName
        appiumOptions["automationName"] = "NovaWindows";

        var driverOptions = new AppiumOptions();
        driverOptions.PlatformName = "Windows";
        driverOptions.AddAdditionalAppiumOption("appium:options", appiumOptions);

        return new WindowsSessionDriver(new Uri(serverUrl), driverOptions, timeout);
    }

    /// <summary>
    /// Applies per-app options (working directory, arguments) to the Appium capabilities dictionary.
    /// </summary>
    private static void ApplyAppOptions(Dictionary<string, object> appiumOptions, DesktopAppDefinition app)
    {
        if (!string.IsNullOrEmpty(app.WorkingDirectory))
        {
            appiumOptions["appWorkingDir"] = app.WorkingDirectory;
        }

        if (!string.IsNullOrEmpty(app.Arguments))
        {
            appiumOptions["appArguments"] = app.Arguments;
        }
    }

    /// <summary>
    /// Applies global driver settings (timeouts, log file, additional capabilities) to the Appium capabilities dictionary.
    /// </summary>
    private static void ApplySettingsToCapabilities(Dictionary<string, object> appiumOptions, DesktopMcpSettings? settings)
    {
        if (settings == null) return;

        if (settings.WaitForAppLaunch.HasValue)
        {
            // NovaWindows auto-detects units: values ≤120 are seconds, >120 are ms.
            // To keep the setting documented as seconds across both drivers, convert
            // explicitly to ms for NovaWindows so values >120s aren't misread as ms.
            var raw = settings.WaitForAppLaunch.Value;
            appiumOptions["ms:waitForAppLaunch"] =
                string.Equals(settings.DriverType, "NovaWindows", StringComparison.OrdinalIgnoreCase)
                    ? raw * 1000
                    : raw;
        }

        ApplyIdleTimeout(appiumOptions, settings);

        if (!string.IsNullOrEmpty(settings.LogFile))
        {
            // "true" → boolean (driver picks default %LOCALAPPDATA% path). Anything else → path string.
            appiumOptions["logFile"] = settings.LogFile.Equals("true", StringComparison.OrdinalIgnoreCase)
                ? true
                : settings.LogFile;
        }

        if (settings.AdditionalCapabilities != null)
        {
            foreach (var kvp in settings.AdditionalCapabilities)
            {
                appiumOptions[kvp.Key] = kvp.Value;
            }
        }
    }

    /// <summary>
    /// Applies the configured driver idle timeout (Appium "newCommandTimeout" capability) to the options dictionary.
    /// Called for every session creation — fresh start, attach-to-window, and re-attach — so idle timeout stays consistent.
    /// NewCommandTimeoutMinutes is converted to seconds (Appium expects seconds).
    /// </summary>
    private static void ApplyIdleTimeout(Dictionary<string, object> appiumOptions, DesktopMcpSettings? settings)
    {
        if (settings?.NewCommandTimeoutMinutes.HasValue == true)
        {
            appiumOptions["newCommandTimeout"] = settings.NewCommandTimeoutMinutes.Value * 60;
        }
    }

    /// <summary>
    /// Kills existing instances of the application before starting a new session.
    /// Supports both executable paths and App User Model IDs (UWP/MSIX).
    /// </summary>
    private void KillExistingAppInstances(string appPath)
    {
        try
        {
            // Extract process name from executable path (e.g., "C:\...\calc.exe" -> "calc")
            var processName = Path.GetFileNameWithoutExtension(appPath);

            if (string.IsNullOrEmpty(processName))
            {
                _logger.LogWarning("Could not extract process name from '{AppPath}', skipping kill", appPath);
                return;
            }

            var processes = Process.GetProcessesByName(processName);
            if (processes.Length == 0)
            {
                _logger.LogDebug("No existing instances of '{ProcessName}' found", processName);
                return;
            }

            foreach (var process in processes)
            {
                try
                {
                    _logger.LogInformation("Killing existing instance of '{ProcessName}' (PID: {Pid})", processName, process.Id);
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to kill process '{ProcessName}' (PID: {Pid})", processName, process.Id);
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while attempting to kill existing app instances for '{AppPath}'", appPath);
        }
    }

    /// <summary>
    /// Re-attaches an existing session to a new window by title.
    /// Used when the original window (e.g. splash screen) has closed and a new main window has appeared.
    /// Finds and verifies the target window first, then attaches a new driver to it, and only then disposes the stale driver and
    /// swaps it in. When the window is not found or its title is ambiguous (<see cref="AmbiguousWindowException"/>), or the new driver
    /// cannot be created, the current driver is untouched: the session stays alive on the same window and keeps answering.
    /// Retries finding the window (15 x 2 s by default: the main window may not appear immediately after splash closes).
    /// The whole find-and-attach runs under a hard time budget (<paramref name="timeBudget"/>, else
    /// <see cref="DesktopMcpSettings.ReattachTimeoutSeconds"/>, else <see cref="DefaultReattachBudget"/>): every driver call in it is
    /// abandoned when the budget runs out, and the call fails with <see cref="ReattachTimeoutException"/> (also when the retries are
    /// used up without finding the window). The session entry is only touched here, after the work has succeeded within the budget.
    /// When the window found is the one the session is already attached to, nothing is re-created or ended (ending a session attached to a window
    /// closes that window on WinAppDriver): the call returns <c>false</c> and the live driver keeps answering. It returns <c>true</c> when the
    /// session was moved to another window.
    /// </summary>
    public bool ReattachSession(string sessionId, string windowTitle, string driverType = "WinAppDriver", string? serverUrl = null, DesktopMcpSettings? settings = null, int retryCount = 15, int retryDelayMs = 2000, TimeSpan? timeBudget = null)
    {
        serverUrl ??= DefaultServerUrl;

        if (!_sessions.TryGetValue(sessionId, out var staleEntry))
        {
            throw new InvalidOperationException($"Session {sessionId} not found");
        }

        var budget = timeBudget ?? (settings?.ReattachTimeoutSeconds is > 0 and var seconds ? TimeSpan.FromSeconds(seconds) : DefaultReattachBudget);

        try
        {
            // Find and verify the target before touching the current driver: a not-found or ambiguous title throws from here.
            // A driver call can block for minutes (e.g. the XPath over the whole desktop tree), so it runs on a worker the caller
            // stops waiting for when the budget is spent; the worker only ever works on its own Root and window sessions.
            var cancel = new CancellationTokenSource();
            var work = Task.Run(() => FindWindowAndAttach(staleEntry.Driver, serverUrl, driverType, windowTitle, settings, retryCount, retryDelayMs, budget, cancel.Token));

            if (Task.WhenAny(work, Task.Delay(budget)).GetAwaiter().GetResult() != work)
            {
                cancel.Cancel();

                // Whatever the worker still produces is not wanted: a window session it creates late is ended, a failure is observed.
                work.ContinueWith(
                    t =>
                    {
                        if (t.Status == TaskStatus.RanToCompletion)
                        {
                            if (t.Result is { } abandoned)
                            {
                                QuitQuietly(abandoned);
                            }
                        }
                        else
                        {
                            _ = t.Exception;
                        }
                    },
                    TaskScheduler.Default);

                throw new ReattachTimeoutException(windowTitle, budget);
            }

            // (if this fails, the current driver is still the live one)
            var newDriver = work.GetAwaiter().GetResult();

            if (newDriver is null)
            {
                // The window is the one this session is attached to: keep the live driver, end nothing.
                staleEntry.LastActivityUtc = DateTime.UtcNow;
                _logger.LogInformation("Session {SessionId} is already attached to window '{WindowTitle}'; nothing to re-attach", sessionId, windowTitle);
                return false;
            }

            // Only now dispose the stale driver (ignore errors — its window is usually already gone)
            var staleDriver = staleEntry.Driver;
            try { staleDriver.Quit(); }
            catch (Exception ex) { _logger.LogDebug(ex, "Expected error disposing stale driver for session {SessionId}", sessionId); }

            // Replace the driver in the session map and reset activity
            staleEntry.Driver = newDriver;
            staleEntry.LastActivityUtc = DateTime.UtcNow;

            _logger.LogInformation("Re-attached session {SessionId} to window '{WindowTitle}'", sessionId, windowTitle);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to re-attach session {SessionId} to window '{WindowTitle}'", sessionId, windowTitle);
            throw;
        }
    }

    /// <summary>
    /// The worker of <see cref="ReattachSession"/>: finds the window, then creates a new driver on it. Stops at the next step once <paramref name="token"/> is cancelled.
    /// Returns <c>null</c>, creating nothing, when the window found is the one <paramref name="current"/> is attached to.
    /// </summary>
    private AppiumDriver? FindWindowAndAttach(AppiumDriver current, string serverUrl, string driverType, string windowTitle, DesktopMcpSettings? settings, int retryCount, int retryDelayMs, TimeSpan budget, CancellationToken token)
    {
        var (windowHandle, rootDriver) = FindWindowByTitle(
            serverUrl, driverType, windowTitle, retryCount, retryDelayMs, token,
            () => new ReattachTimeoutException(windowTitle, budget, $"Window containing '{windowTitle}' not found after {retryCount} attempts ({retryCount * retryDelayMs / 1000}s)"));
        rootDriver.Quit();
        token.ThrowIfCancellationRequested();

        if (IsAttachedTo(current, windowHandle))
        {
            return null;
        }

        // Create a new session attached to the found window
        var windowOptions = new Dictionary<string, object> { { "appTopLevelWindow", windowHandle } };
        ApplyIdleTimeout(windowOptions, settings);
        var newDriver = CreateDriver(serverUrl, driverType, windowOptions, settings?.CreateSessionTimeout);

        if (token.IsCancellationRequested)
        {
            QuitQuietly(newDriver);
            token.ThrowIfCancellationRequested();
        }

        _logger.LogInformation("Found window for '{WindowTitle}' (handle: {Handle})", windowTitle, windowHandle);
        return newDriver;
    }

    // The first element of a window session's page source is its top-level window; UI Automation gives such a window the runtime id
    // "42.<HWND in decimal>" (every desktop page source recorded in tests/fixtures/snapshots).
    private static readonly System.Text.RegularExpressions.Regex RootRuntimeId = new(
        "^\\s*(?:<\\?xml[^>]*\\?>\\s*)?<[A-Za-z][\\w.-]*(?:\\s+[\\w:.-]+=(?:\"[^\"]*\"|'[^']*'))*?\\s+RuntimeId=\"42\\.(\\d+)\"",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// True only when <paramref name="driver"/> is positively the session of the window <paramref name="windowHandleHex"/> (the hex handle
    /// <see cref="FindWindowByTitle"/> returns): its page source's top-level window has the runtime id 42.&lt;that handle&gt;. When that cannot be
    /// read (the window is gone, or its page source is not of that shape) the answer is false and the caller re-attaches as before.
    /// </summary>
    private bool IsAttachedTo(AppiumDriver driver, string windowHandleHex)
    {
        try
        {
            var match = RootRuntimeId.Match(driver.PageSource ?? string.Empty);
            return match.Success
                && long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) == Convert.ToInt64(windowHandleHex, 16);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not tell which window the current session is attached to");
            return false;
        }
    }

    private void QuitQuietly(AppiumDriver driver)
    {
        try { driver.Quit(); }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not end an abandoned driver session"); }
    }

    /// <summary>
    /// Finds a top-level window by title using a Root session and retry logic. An exact title match wins; only when no window has
    /// exactly that title does it fall back to "contains", and then the match must be unique: several windows containing the title
    /// (and none equal to it), or several windows with exactly that title, fail at once with <see cref="AmbiguousWindowException"/> listing their titles, never a guess.
    /// Uses XPath instead of By.Name() because NovaWindows driver does not support CSS selectors.
    /// Returns the window handle already converted to the hex string WinAppDriver's <c>appTopLevelWindow</c>
    /// capability expects (see <see cref="ToAppTopLevelWindowHex"/>), and the root driver (caller must Quit it).
    /// </summary>
    private (string windowHandle, AppiumDriver rootDriver) FindWindowByTitle(string serverUrl, string driverType, string windowTitle, int retryCount = 10, int retryDelayMs = 2000, CancellationToken token = default, Func<Exception>? onRetriesExhausted = null)
    {
        var rootOptions = new Dictionary<string, object> { { "app", "Root" } };
        var rootDriver = CreateDriver(serverUrl, driverType, rootOptions);

        var literal = ToXPathLiteral(windowTitle);
        var exactXPath = $"//Window[@Name={literal}]";
        var containsXPath = $"//Window[contains(@Name, {literal})]";

        try
        {
            for (int attempt = 1; attempt <= retryCount; attempt++)
            {
                token.ThrowIfCancellationRequested();
                _logger.LogDebug("Finding window with title '{WindowTitle}' (attempt {Attempt}/{Max})", windowTitle, attempt, retryCount);
                var exact = FindWindows(rootDriver, exactXPath);
                var matches = exact.Count > 0 ? exact : FindWindows(rootDriver, containsXPath);
                token.ThrowIfCancellationRequested();

                if (matches.Count > 1)
                {
                    // Several windows contain the title and none equals it, or several have exactly that title: either way it is a guess.
                    throw new AmbiguousWindowException(windowTitle, matches.Select(w => w.GetAttribute("Name") ?? string.Empty).ToList(), exact.Count > 1);
                }

                if (matches.Count > 0)
                {
                    var window = matches[0];
                    var nativeWindowHandle = window.GetAttribute("NativeWindowHandle");
                    var actualName = window.GetAttribute("Name");
                    var windowHandle = ToAppTopLevelWindowHex(nativeWindowHandle);
                    _logger.LogInformation(
                        "Found window '{ActualName}' (nativeHandle: {NativeHandle}, appTopLevelWindow: {Handle}) matching '{WindowTitle}' ({Match})",
                        actualName, nativeWindowHandle, windowHandle, windowTitle, exact.Count > 0 ? "exact" : "contains");
                    return (windowHandle, rootDriver);
                }

                if (attempt < retryCount)
                {
                    _logger.LogDebug("Window '{WindowTitle}' not found yet, retrying in {Delay}ms...", windowTitle, retryDelayMs);
                    if (token.WaitHandle.WaitOne(retryDelayMs))
                    {
                        token.ThrowIfCancellationRequested();
                    }
                }
            }
        }
        catch
        {
            QuitQuietly(rootDriver);
            throw;
        }

        rootDriver.Quit();
        throw onRetriesExhausted?.Invoke() ?? new InvalidOperationException($"Window containing '{windowTitle}' not found after {retryCount} attempts ({retryCount * retryDelayMs / 1000}s)");
    }

    // The windows an XPath finds under the Root session; none is an empty list whether the driver answers [] or "no such element".
    private static IReadOnlyList<AppiumElement> FindWindows(AppiumDriver rootDriver, string xpath)
    {
        try
        {
            return rootDriver.FindElements(By.XPath(xpath));
        }
        catch (NoSuchElementException)
        {
            return Array.Empty<AppiumElement>();
        }
    }

    /// <summary>
    /// An XPath 1.0 string literal for <paramref name="value"/>: quoted with ' or ", and a <c>concat()</c> of both when it holds both.
    /// Public for unit testing.
    /// </summary>
    public static string ToXPathLiteral(string value)
    {
        if (!value.Contains('\''))
        {
            return $"'{value}'";
        }

        if (!value.Contains('"'))
        {
            return $"\"{value}\"";
        }

        return "concat('" + value.Replace("'", "', \"'\", '") + "')";
    }

    /// <summary>
    /// Converts the decimal <c>NativeWindowHandle</c> UI Automation reports into the lowercase hex HWND
    /// string WinAppDriver's <c>appTopLevelWindow</c> capability requires — passing the decimal value
    /// through directly makes the driver report "Cannot find active window specified by capabilities:
    /// appTopLevelWindow" even though the window exists. Public (like <see cref="AttachExistingSessionExecutor.IsNewSessionCommand"/>):
    /// exposed for unit testing without a live driver.
    /// </summary>
    public static string ToAppTopLevelWindowHex(string nativeWindowHandle)
    {
        var handle = long.Parse(nativeWindowHandle, CultureInfo.InvariantCulture);
        return handle.ToString("x", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Mounts onto an EXISTING driver-server session by id (attach-by-id) WITHOUT sending a
    /// NewSession handshake, via <see cref="AttachExistingSessionExecutor"/>. Registers the bound
    /// driver in the in-process store so the rest of this single CLI invocation can act on it through
    /// <see cref="GetDriver"/>. The server session outlives the process (kept alive by the driver's
    /// newCommandTimeout), so a later invocation can mount again — no daemon.
    /// </summary>
    public AppiumDriver MountExisting(
        string sessionId, string serverUrl, string driverType, TimeSpan? commandTimeout = null, string? capsJson = null)
    {
        if (_sessions.TryGetValue(sessionId, out var existing))
        {
            existing.LastActivityUtc = DateTime.UtcNow;
            return existing.Driver;
        }

        var timeout = commandTimeout ?? TimeSpan.FromMinutes(10);
        // Replay cached caps from the original session when available; harmless when absent.
        var caps = DeserializeCaps(capsJson);
        var executor = new AttachExistingSessionExecutor(new Uri(serverUrl), sessionId, timeout, caps);

        var isNovaWindows = driverType.Equals("NovaWindows", StringComparison.OrdinalIgnoreCase);
        var options = new AppiumOptions { PlatformName = "Windows" };
        options.AutomationName = isNovaWindows ? "NovaWindows" : "Windows";

        // NewSession is intercepted by the executor, so these capabilities are never transmitted — the
        // driver simply binds to the supplied sessionId. WindowsDriver exposes no (ICommandExecutor,
        // ICapabilities) constructor (constructors are never inherited), so we bind through
        // AttachedWindowsDriver, which adds only a public forwarding constructor onto the shared
        // AppiumDriver base — no reflection required.
        AppiumDriver driver = new AttachedWindowsDriver(executor, options.ToCapabilities());
        TryAddSession(sessionId, driver);
        _logger.LogInformation("Mounted existing session {SessionId} at {ServerUrl} ({DriverType})",
            sessionId, serverUrl, driverType);
        return driver;
    }

    /// <summary>
    /// Deserializes the cached capabilities JSON persisted at session creation into a bag
    /// the attach executor can replay. Returns null on null/blank/malformed input so mounting degrades
    /// to the verified empty-caps behavior rather than failing.
    /// </summary>
    private static IReadOnlyDictionary<string, object>? DeserializeCaps(string? capsJson)
    {
        if (string.IsNullOrWhiteSpace(capsJson))
        {
            return null;
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(capsJson);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets a driver for an existing session. Also resets the session's last-activity timestamp
    /// so the watchdog treats this call as fresh activity.
    /// </summary>
    public AppiumDriver GetDriver(string sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var entry))
        {
            throw new InvalidOperationException($"Session {sessionId} not found");
        }
        entry.LastActivityUtc = DateTime.UtcNow;
        return entry.Driver;
    }

    /// <summary>
    /// Closes a specific session
    /// </summary>
    public void CloseSession(string sessionId)
    {
        if (_sessions.TryRemove(sessionId, out var entry))
        {
            try
            {
                entry.Driver.Quit();
                _logger.LogInformation("Closed session {SessionId}", sessionId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error closing session {SessionId}", sessionId);
            }
        }
    }

    /// <summary>
    /// Closes all active sessions
    /// </summary>
    public void CloseAllSessions()
    {
        foreach (var sessionId in _sessions.Keys.ToList())
        {
            CloseSession(sessionId);
        }
    }

    /// <summary>
    /// Gets all active session IDs
    /// </summary>
    public IEnumerable<string> GetActiveSessions() => _sessions.Keys;

    /// <summary>
    /// Checks if a session exists
    /// </summary>
    public bool SessionExists(string sessionId) => _sessions.ContainsKey(sessionId);

    private bool TryAddSession(string sessionId, AppiumDriver driver)
    {
        var entry = new SessionEntry { Driver = driver, LastActivityUtc = DateTime.UtcNow };
        return _sessions.TryAdd(sessionId, entry);
    }

    private void WatchdogTick(object? state)
    {
        try
        {
            var timeout = TimeSpan.FromMinutes(_settings.SessionTimeoutMinutes);
            var now = DateTime.UtcNow;
            foreach (var (sessionId, entry) in _sessions)
            {
                var idle = now - entry.LastActivityUtc;
                if (idle > timeout)
                {
                    _logger.LogInformation("Session {SessionId} idle for {IdleMinutes:F1}m (> {TimeoutMinutes}m), closing via watchdog",
                        sessionId, idle.TotalMinutes, _settings.SessionTimeoutMinutes);
                    CloseSession(sessionId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Watchdog tick failed");
        }
    }

    public void Dispose()
    {
        _watchdogTimer?.Dispose();
        CloseAllSessions();
    }
}

using System.Diagnostics;
using System.Text.Json;
using Bellatrix.Execution;
using Bellatrix.Execution.SessionMounting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>reattach-session</c> has a hard overall time budget: a driver call that blocks (the fake server holds its element lookups, like
/// WinAppDriver walking a huge UI tree) cannot keep the verb running past it. On expiry the error is <c>reattach_timeout</c> (exit 1)
/// and the session is exactly as it was: same driver, same stored record, and the next verb still answers. Over real HTTP against the
/// fake server; no desktop, no driver.
/// </summary>
public class DesktopReattachTimeBudgetTests : IDisposable
{
    private const string Foo = "<Root><Window Name=\"Foo\" NativeWindowHandle=\"255\" /></Root>";

    private readonly FakeAppiumServer _server = new() { EvaluateXPath = true, TrackSessions = true, PageSource = Foo, Title = "Splash" };
    private readonly ManualResetEventSlim _gate = new(false);
    private readonly TempRepo _repo = new();

    public DesktopReattachTimeBudgetTests()
    {
        _server.HoldElementLookups = _gate;
    }

    public void Dispose()
    {
        _gate.Set(); // never leave the fake server blocked
        _server.Dispose();
        _repo.Dispose();
        _gate.Dispose();
    }

    private static DesktopSessionManager Manager(DesktopMcpSettings settings) => new(NullLogger<DesktopSessionManager>.Instance, settings);

    private void StartSession(DesktopSessionManager manager, DesktopMcpSettings settings)
        => manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", _server.BaseUrl, settings);

    private static void WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < until)
        {
            Thread.Sleep(20);
        }

        Assert.True(condition(), "the abandoned work did not finish after the driver answered");
    }

    [Fact]
    public void TheDefaultBudget_IsThirtySeconds()
        => Assert.Equal(TimeSpan.FromSeconds(30), DesktopSessionManager.DefaultReattachBudget);

    [Fact]
    public void ReattachSession_WhenADriverCallBlocks_GivesUpWithinTheBudget_AndLeavesTheSessionUntouched()
    {
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = Manager(settings);
        StartSession(manager, settings);
        var before = manager.GetDriver("s1");
        var sessionBefore = before.SessionId.ToString();
        var budget = TimeSpan.FromMilliseconds(400);

        var clock = Stopwatch.StartNew();
        var ex = Record.Exception(() => manager.ReattachSession("s1", "Foo", "WinAppDriver", _server.BaseUrl, settings, timeBudget: budget));
        clock.Stop();

        var timeout = Assert.IsType<ReattachTimeoutException>(ex);
        Assert.Equal("Foo", timeout.WindowTitle);
        Assert.Equal(budget, timeout.Budget);
        Assert.Contains("'Foo'", timeout.Message);
        Assert.True(clock.Elapsed >= budget && clock.Elapsed < TimeSpan.FromSeconds(10), $"returned after {clock.Elapsed}, budget {budget}");

        // The driver answers again: the abandoned worker finishes, ends its own Root session and creates nothing for the window.
        _gate.Set();
        WaitFor(() => _server.DeletedSessions.Count >= 1);
        Assert.Same(before, manager.GetDriver("s1"));
        Assert.Equal(sessionBefore, manager.GetDriver("s1").SessionId.ToString());
        Assert.Equal("Splash", manager.GetDriver("s1").Title);
        Assert.DoesNotContain(sessionBefore, _server.DeletedSessions);
        Assert.Equal(2, _server.NewSessionRequestCount); // the session itself and the throwaway Root session, never one for the window
    }

    [Fact]
    public void ReattachSession_TheBudgetComesFromTheSetting_WhenTheCallerGivesNone()
    {
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0, ReattachTimeoutSeconds = 1 };
        var manager = Manager(settings);
        StartSession(manager, settings);

        var ex = Record.Exception(() => manager.ReattachSession("s1", "Foo", "WinAppDriver", _server.BaseUrl, settings));

        Assert.Equal(TimeSpan.FromSeconds(1), Assert.IsType<ReattachTimeoutException>(ex).Budget);
        _gate.Set();
        WaitFor(() => _server.DeletedSessions.Count >= 1);
    }

    [Fact]
    public void ReattachSession_WhenTheWindowIsFoundInTime_IsNotAffectedByTheBudget()
    {
        _gate.Set();
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = Manager(settings);
        StartSession(manager, settings);
        var sessionBefore = manager.GetDriver("s1").SessionId.ToString();

        manager.ReattachSession("s1", "Foo", "WinAppDriver", _server.BaseUrl, settings, timeBudget: TimeSpan.FromSeconds(20));

        Assert.NotEqual(sessionBefore, manager.GetDriver("s1").SessionId.ToString());
        Assert.Contains(sessionBefore, _server.DeletedSessions);
    }

    [Fact]
    public void ReattachSession_WhenTheRetriesAreUsedUp_IsAReattachTimeout_AndTheSessionIsUntouched()
    {
        _gate.Set();
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = Manager(settings);
        StartSession(manager, settings);
        var before = manager.GetDriver("s1");

        var ex = Record.Exception(() => manager.ReattachSession("s1", "Missing", "WinAppDriver", _server.BaseUrl, settings, retryCount: 3, retryDelayMs: 1));

        var timeout = Assert.IsType<ReattachTimeoutException>(ex);
        Assert.Contains("not found after 3 attempts", timeout.Message);
        Assert.Same(before, manager.GetDriver("s1"));
        Assert.Equal("Splash", manager.GetDriver("s1").Title);
    }

    [Fact]
    public void Cli_ReattachSession_WhenTheDriverBlocks_FailsWithReattachTimeout_AndTheNextVerbStillAnswers()
    {
        var store = new SessionStore(Path.Combine(_repo.Root, ".bellatrix", "sessions.db"), "desktop");
        // The session as start-session stored it: a live server session on the main window.
        var started = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, new DesktopMcpSettings { SessionTimeoutMinutes = 0 });
        var realId = started.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", _server.BaseUrl, new DesktopMcpSettings { SessionTimeoutMinutes = 0 });
        var serverSessionId = started.GetDriver(realId).SessionId.ToString();
        var activity = DateTime.UtcNow;
        store.Upsert(new SessionRecord
        {
            LogicalName = "d1",
            SessionId = serverSessionId,
            DriverType = "WinAppDriver",
            ServerUrl = _server.BaseUrl,
            LastActivityUtc = activity,
            LastWindowTitle = "Splash",
        });

        var env = new Dictionary<string, string?>
        {
            ["McpSettings__ServerUrl"] = _server.BaseUrl,
            ["McpSettings__ReattachTimeoutSeconds"] = "1",
        };
        var previous = env.ToDictionary(kv => kv.Key, kv => Environment.GetEnvironmentVariable(kv.Key));
        foreach (var (key, value) in env) Environment.SetEnvironmentVariable(key, value);
        try
        {
            var clock = Stopwatch.StartNew();
            var run = Run("desktop", "reattach-session", "--session", "d1", "--window-title", "Foo");
            clock.Stop();

            Assert.Equal(1, run.Exit);
            var error = Json(run).GetProperty("error");
            Assert.Equal("reattach_timeout", error.GetProperty("code").GetString());
            Assert.Equal("Foo", error.GetProperty("details").GetProperty("windowTitle").GetString());
            Assert.Equal(1, error.GetProperty("details").GetProperty("budgetSeconds").GetDouble());
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");

            var record = store.TryGet("d1")!;
            Assert.Equal(serverSessionId, record.SessionId);
            Assert.Equal("Splash", record.LastWindowTitle);

            _gate.Set();
            var next = Run("desktop", "get-title", "--session", "d1");
            Assert.Equal(0, next.Exit);
            Assert.Equal("Splash", Json(next).GetProperty("title").GetString());
        }
        finally
        {
            _gate.Set();
            foreach (var (key, value) in previous) Environment.SetEnvironmentVariable(key, value);
        }
    }

    private static JsonElement Json((int Exit, string Output) run) => JsonDocument.Parse(run.Output).RootElement.Clone();

    private (int Exit, string Output) Run(params string[] args)
    {
        var originalCwd = Directory.GetCurrentDirectory();
        var originalOut = Console.Out;
        var captured = new StringWriter();
        try
        {
            Directory.SetCurrentDirectory(_repo.Root);
            Console.SetOut(captured);
            var exit = CliRunner.Run(args);
            return (exit, captured.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Directory.SetCurrentDirectory(originalCwd);
        }
    }
}

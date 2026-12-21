using System.Text.Json;
using Bellatrix.Execution;
using Bellatrix.Execution.SessionMounting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>reattach-session</c> to the window the session is already attached to changes nothing: no session is ended (ending one attached to a
/// window closes that window on WinAppDriver) and none is created. The window is "the same" only when the session's own page source says so:
/// its top-level window has the runtime id 42.&lt;HWND&gt;, the handle the title lookup found. Anything else is the re-attach of before.
/// Over real HTTP against the fake server; no desktop, no driver.
/// </summary>
public class DesktopReattachSameWindowTests : IDisposable
{
    // One page source serves the Root session (the title lookup) and the live session alike, as in the other reattach tests.
    private const string FooHandle255 = "<Window Name=\"Foo\" NativeWindowHandle=\"255\" RuntimeId=\"42.255\" />";
    private const string FooHandle255ButSessionOn100 = "<Window Name=\"Foo\" NativeWindowHandle=\"255\" RuntimeId=\"42.100\" />";

    private readonly TempRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    private static DesktopMcpSettings Settings() => new() { SessionTimeoutMinutes = 0 };

    private static DesktopSessionManager Started(FakeAppiumServer server, DesktopMcpSettings settings)
    {
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings);
        return manager;
    }

    [Fact]
    public void ReattachSession_ToTheWindowItIsAttachedTo_EndsAndCreatesNothing()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, TrackSessions = true, PageSource = FooHandle255, Title = "Foo" };
        var settings = Settings();
        var manager = Started(server, settings);
        var before = manager.GetDriver("s1");
        var sessionBefore = before.SessionId.ToString();

        var moved = manager.ReattachSession("s1", "Foo", "WinAppDriver", server.BaseUrl, settings, retryCount: 1, retryDelayMs: 1);

        Assert.False(moved);
        Assert.Same(before, manager.GetDriver("s1"));
        Assert.Equal(sessionBefore, manager.GetDriver("s1").SessionId.ToString());
        Assert.DoesNotContain(sessionBefore, server.DeletedSessions); // only the throwaway Root session was ended
        Assert.Single(server.DeletedSessions);
        Assert.Equal(2, server.NewSessionRequestCount); // the session itself and the Root session; none for the window
        Assert.Equal("Foo", manager.GetDriver("s1").Title); // still answers
    }

    [Fact]
    public void ReattachSession_ToAnotherWindow_StillReplacesTheDriver()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, TrackSessions = true, PageSource = FooHandle255ButSessionOn100, Title = "Foo" };
        var settings = Settings();
        var manager = Started(server, settings);
        var sessionBefore = manager.GetDriver("s1").SessionId.ToString();

        var moved = manager.ReattachSession("s1", "Foo", "WinAppDriver", server.BaseUrl, settings, retryCount: 1, retryDelayMs: 1);

        Assert.True(moved);
        Assert.NotEqual(sessionBefore, manager.GetDriver("s1").SessionId.ToString());
        Assert.Contains(sessionBefore, server.DeletedSessions);
    }

    [Fact]
    public void ReattachSession_ATitleThatOnlyContains_IsTheSameWindowWhenItIsTheOneAttachedTo()
    {
        const string source = "<Window Name=\"Foo Settings\" NativeWindowHandle=\"256\" RuntimeId=\"42.256\" />";
        using var server = new FakeAppiumServer { EvaluateXPath = true, TrackSessions = true, PageSource = source, Title = "Foo Settings" };
        var settings = Settings();
        var manager = Started(server, settings);
        var sessionBefore = manager.GetDriver("s1").SessionId.ToString();

        var moved = manager.ReattachSession("s1", "Settings", "WinAppDriver", server.BaseUrl, settings, retryCount: 1, retryDelayMs: 1);

        Assert.False(moved);
        Assert.DoesNotContain(sessionBefore, server.DeletedSessions);
    }

    [Theory]
    [InlineData("<Window Name=\"Foo\" NativeWindowHandle=\"255\" />")]                                     // no runtime id
    [InlineData("<Window Name=\"Foo\" NativeWindowHandle=\"255\" RuntimeId=\"7.255\" />")]                   // not a window handle id
    [InlineData("<Root><Window Name=\"Foo\" NativeWindowHandle=\"255\" RuntimeId=\"42.255\" /></Root>")]    // the first element is not the window
    public void ReattachSession_WhenTheSessionsWindowCannotBeRead_ReattachesAsBefore(string source)
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, TrackSessions = true, PageSource = source, Title = "Foo" };
        var settings = Settings();
        var manager = Started(server, settings);
        var sessionBefore = manager.GetDriver("s1").SessionId.ToString();

        var moved = manager.ReattachSession("s1", "Foo", "WinAppDriver", server.BaseUrl, settings, retryCount: 1, retryDelayMs: 1);

        Assert.True(moved);
        Assert.Contains(sessionBefore, server.DeletedSessions);
    }

    [Theory]
    [InlineData(FooHandle255, false, "Foo")]
    [InlineData(FooHandle255ButSessionOn100, true, "Foo")]
    public void Cli_ReattachSession_ReportsWhetherTheSessionMoved(string source, bool expectedReattached, string expectedTitle)
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, TrackSessions = true, PageSource = source, Title = "Foo" };
        var settings = Settings();
        var started = Started(server, settings);
        var serverSessionId = started.GetDriver("s1").SessionId.ToString();
        var store = new SessionStore(Path.Combine(_repo.Root, ".bellatrix", "sessions.db"), "desktop");
        store.Upsert(new SessionRecord
        {
            LogicalName = "d1",
            SessionId = serverSessionId,
            DriverType = "WinAppDriver",
            ServerUrl = server.BaseUrl,
            LastActivityUtc = DateTime.UtcNow,
            LastWindowTitle = "Splash",
        });

        var previous = Environment.GetEnvironmentVariable("McpSettings__ServerUrl");
        Environment.SetEnvironmentVariable("McpSettings__ServerUrl", server.BaseUrl);
        try
        {
            var run = Run("desktop", "reattach-session", "--session", "d1", "--window-title", "Foo");

            Assert.Equal(0, run.Exit);
            var json = JsonDocument.Parse(run.Output).RootElement;
            Assert.True(json.GetProperty("success").GetBoolean());
            Assert.Equal(expectedReattached, json.GetProperty("reattached").GetBoolean());
            Assert.Equal("Foo", json.GetProperty("windowTitle").GetString());

            var record = store.TryGet("d1")!;
            if (expectedReattached)
            {
                Assert.NotEqual(serverSessionId, record.SessionId);
                Assert.Equal(expectedTitle, record.LastWindowTitle);
            }
            else
            {
                Assert.Equal(serverSessionId, record.SessionId); // the same server session
                Assert.Equal(serverSessionId, json.GetProperty("sessionId").GetString());
                Assert.Equal("Splash", record.LastWindowTitle); // the stored title is only updated when the session moved
                Assert.DoesNotContain(serverSessionId, server.DeletedSessions);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("McpSettings__ServerUrl", previous);
        }
    }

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

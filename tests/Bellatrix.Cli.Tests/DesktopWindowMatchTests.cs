using Bellatrix.Execution;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// How attach-window and reattach-session pick a window by title, over real HTTP against the fake server evaluating the XPath on a
/// page source: an exact title wins, "contains" is the fallback only when it is unambiguous, and several windows that merely contain
/// the title (none equal to it) fail with <see cref="AmbiguousWindowException"/> naming them. The new-session bodies stay as pinned
/// in <see cref="DesktopNewSessionWireTests"/>; the last one carries the handle of the window that was chosen.
/// </summary>
public class DesktopWindowMatchTests
{
    private const string FooFirst = "<Root><Window Name=\"Foo\" NativeWindowHandle=\"255\" /><Window Name=\"Foo Settings\" NativeWindowHandle=\"256\" /></Root>";
    private const string SettingsFirst = "<Root><Window Name=\"Foo Settings\" NativeWindowHandle=\"256\" /><Window Name=\"Foo\" NativeWindowHandle=\"255\" /></Root>";

    private static DesktopSessionManager Manager() => new(NullLogger<DesktopSessionManager>.Instance, new DesktopMcpSettings { SessionTimeoutMinutes = 0 });

    private static string AttachedHandle(FakeAppiumServer server)
    {
        var last = server.LastNewSessionBody!;
        var marker = "\"appTopLevelWindow\":\"";
        var start = last.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return last[start..last.IndexOf('"', start)];
    }

    [Theory]
    [InlineData(FooFirst)]
    [InlineData(SettingsFirst)]
    public void AttachToWindow_AnExactTitleWins_WhateverTheOrderOfTheWindows(string pageSource)
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = pageSource };

        Manager().AttachToWindow("Foo", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal("ff", AttachedHandle(server)); // 255 = "Foo", not 256 = "Foo Settings"
    }

    [Fact]
    public void AttachToWindow_TheLongerExactTitle_ChoosesItsOwnWindow()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = FooFirst };

        Manager().AttachToWindow("Foo Settings", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal("100", AttachedHandle(server));
    }

    [Fact]
    public void AttachToWindow_WithNoExactTitle_AUniqueContainsMatchStillWorks()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = FooFirst };

        Manager().AttachToWindow("Settings", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal("100", AttachedHandle(server));
    }

    [Fact]
    public void AttachToWindow_SeveralContainsMatchesAndNoExactOne_IsAmbiguous_AtOnce_AndListsTheTitles()
    {
        using var server = new FakeAppiumServer
        {
            EvaluateXPath = true,
            PageSource = "<Root><Window Name=\"Foo One\" NativeWindowHandle=\"1\" /><Window Name=\"Foo Two\" NativeWindowHandle=\"2\" /><Window Name=\"Bar\" NativeWindowHandle=\"3\" /></Root>",
        };

        // A retry delay of a minute: ambiguity is not "not there yet", so nothing may wait.
        var ex = Assert.Throws<AmbiguousWindowException>(() =>
            Manager().AttachToWindow("Foo", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 3, retryDelayMs: 60_000));

        Assert.Equal(new[] { "Foo One", "Foo Two" }, ex.Candidates);
        Assert.Contains("'Foo One', 'Foo Two'", ex.Message);
        Assert.Equal(1, server.NewSessionRequestCount); // only the Root session: no window session was created
    }

    private const string Twins = "<Root><Window Name=\"Twin\" NativeWindowHandle=\"1\" /><Window Name=\"Twin\" NativeWindowHandle=\"2\" /><Window Name=\"Twin Settings\" NativeWindowHandle=\"3\" /></Root>";

    [Fact]
    public void AttachToWindow_SeveralWindowsWithExactlyTheTitle_IsAmbiguous_AtOnce_NotTheFirstOne()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = Twins };

        var ex = Assert.Throws<AmbiguousWindowException>(() =>
            Manager().AttachToWindow("Twin", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 3, retryDelayMs: 60_000));

        Assert.Equal(new[] { "Twin", "Twin" }, ex.Candidates); // the exact matches only, not "Twin Settings"
        Assert.Contains("2 windows have exactly the title 'Twin'", ex.Message);
        Assert.Equal(1, server.NewSessionRequestCount); // only the Root session: no window session was created
    }

    [Fact]
    public void ReattachSession_SeveralWindowsWithExactlyTheTitle_IsAmbiguous()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = Twins };
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings);

        var ex = Assert.Throws<AmbiguousWindowException>(() => manager.ReattachSession("s1", "Twin", "WinAppDriver", server.BaseUrl, settings));

        Assert.Equal(2, ex.Candidates.Count);
    }

    [Fact]
    public void AttachToWindow_ASingleExactTitle_StillWinsOverALongerOneThatContainsIt()
    {
        using var server = new FakeAppiumServer
        {
            EvaluateXPath = true,
            PageSource = "<Root><Window Name=\"Twin Settings\" NativeWindowHandle=\"3\" /><Window Name=\"Twin\" NativeWindowHandle=\"1\" /></Root>",
        };

        Manager().AttachToWindow("Twin", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal("1", AttachedHandle(server));
    }

    [Fact]
    public void AttachToWindow_ANoMatchAtAll_StillRetriesAndThenFails_AsBefore()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = FooFirst };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            Manager().AttachToWindow("Missing", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 2, retryDelayMs: 1));

        Assert.IsNotType<AmbiguousWindowException>(ex);
        Assert.Contains("Window containing 'Missing' not found after 2 attempts", ex.Message);
    }

    [Fact]
    public void AttachToWindow_ATitleWithAQuote_IsMatchedExactly()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = "<Root><Window Name=\"O'Brien\" NativeWindowHandle=\"255\" /></Root>" };

        Manager().AttachToWindow("O'Brien", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal("ff", AttachedHandle(server));
    }

    [Theory]
    [InlineData("WinAppDriver")]
    [InlineData("NovaWindows")]
    public void AttachToWindow_ExactMatchWins_ForBothDrivers(string driverType)
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = SettingsFirst };

        Manager().AttachToWindow("Foo", driverType, null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Contains("\"appTopLevelWindow\":\"ff\"", server.LastNewSessionBody);
    }

    [Theory]
    [InlineData(FooFirst, "Foo", "ff")]
    [InlineData(SettingsFirst, "Foo", "ff")]
    [InlineData(FooFirst, "Foo Settings", "100")]
    public void ReattachSession_AnExactTitleWins(string pageSource, string title, string expectedHandle)
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = pageSource };
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings);

        manager.ReattachSession("s1", title, "WinAppDriver", server.BaseUrl, settings);

        Assert.Equal(expectedHandle, AttachedHandle(server));
    }

    [Fact]
    public void ReattachSession_SeveralContainsMatchesAndNoExactOne_IsAmbiguous()
    {
        using var server = new FakeAppiumServer
        {
            EvaluateXPath = true,
            PageSource = "<Root><Window Name=\"Foo One\" NativeWindowHandle=\"1\" /><Window Name=\"Foo Two\" NativeWindowHandle=\"2\" /></Root>",
        };
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings);

        var ex = Assert.Throws<AmbiguousWindowException>(() => manager.ReattachSession("s1", "Foo", "WinAppDriver", server.BaseUrl, settings));

        Assert.Equal(new[] { "Foo One", "Foo Two" }, ex.Candidates);
    }

    // A failed reattach leaves the session as it was: same driver, same window, still answering.
    [Theory]
    [InlineData("Twin", true)]   // two windows with exactly this title
    [InlineData("Missing", false)] // no window with this title (after the retries)
    public void ReattachSession_WhenTheTargetIsAmbiguousOrNotFound_TheCurrentSessionStaysAlive(string title, bool ambiguous)
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, TrackSessions = true, PageSource = Twins, Title = "Splash" };
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings);
        var before = manager.GetDriver("s1");
        var sessionBefore = before.SessionId.ToString();

        var ex = Record.Exception(() => manager.ReattachSession("s1", title, "WinAppDriver", server.BaseUrl, settings, retryCount: 2, retryDelayMs: 1));

        if (ambiguous)
        {
            Assert.IsType<AmbiguousWindowException>(ex);
        }
        else
        {
            Assert.IsType<ReattachTimeoutException>(ex); // the retries are the time budget: reattach_timeout
            Assert.Contains("not found after 2 attempts", ex.Message);
        }

        Assert.Same(before, manager.GetDriver("s1"));
        Assert.Equal(sessionBefore, manager.GetDriver("s1").SessionId.ToString());
        Assert.Equal("Splash", manager.GetDriver("s1").Title); // still answers
        Assert.DoesNotContain(sessionBefore, server.DeletedSessions); // only the throwaway Root session was ended
        Assert.Single(server.DeletedSessions);
    }

    [Fact]
    public void ReattachSession_WhenTheWindowIsFound_ReplacesTheDriverAndEndsTheStaleSession()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, TrackSessions = true, PageSource = FooFirst, Title = "Foo" };
        var settings = new DesktopMcpSettings { SessionTimeoutMinutes = 0 };
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings);
        var sessionBefore = manager.GetDriver("s1").SessionId.ToString();

        manager.ReattachSession("s1", "Foo", "WinAppDriver", server.BaseUrl, settings, retryCount: 1, retryDelayMs: 1);

        Assert.NotEqual(sessionBefore, manager.GetDriver("s1").SessionId.ToString());
        Assert.Contains(sessionBefore, server.DeletedSessions);
        Assert.Equal("ff", AttachedHandle(server));
        Assert.Equal("Foo", manager.GetDriver("s1").Title);
    }

    [Theory]
    [InlineData("Foo", "'Foo'")]
    [InlineData("O'Brien", "\"O'Brien\"")]
    [InlineData("say \"hi\"", "'say \"hi\"'")]
    [InlineData("it's \"x\"", "concat('it', \"'\", 's \"x\"')")]
    public void ToXPathLiteral_QuotesWhateverTheTitleHolds(string title, string expected)
        => Assert.Equal(expected, DesktopSessionManager.ToXPathLiteral(title));
}

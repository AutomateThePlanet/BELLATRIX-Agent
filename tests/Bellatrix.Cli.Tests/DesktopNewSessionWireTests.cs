using Bellatrix.Execution;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The exact new-session requests the desktop manager sends, on the wire. WinAppDriver 1.2 reads only the legacy
/// <c>{"desiredCapabilities": {...}}</c> body; every W3C <c>capabilities</c> shape (nested, flat, prefixed or not) gets "Bad
/// capabilities. Specify either app or appTopLevelWindow" (measured in the Desktop E2E job). NovaWindows takes the W3C request with
/// the keys under "appium:options", and its requests must not change.
/// </summary>
public class DesktopNewSessionWireTests
{
    private const string Window = "<Root><Window Name=\"Target Window\" NativeWindowHandle=\"255\" /></Root>";

    private static DesktopMcpSettings Settings(string driverType) => new() { SessionTimeoutMinutes = 0, DriverType = driverType };

    private static DesktopSessionManager Manager(DesktopMcpSettings settings) => new(NullLogger<DesktopSessionManager>.Instance, settings);

    [Fact]
    public void WinAppDriver_StartSession_SendsTheLegacyDesiredCapabilities()
    {
        using var server = new FakeAppiumServer();
        var settings = Settings("WinAppDriver");
        settings.NewCommandTimeoutMinutes = 10;
        settings.WaitForAppLaunch = 5;

        Manager(settings).StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe", Arguments = "-v", WorkingDirectory = "C:\\w" },
            "WinAppDriver", "s1", server.BaseUrl, settings);

        Assert.Equal(
            "{\"desiredCapabilities\":{\"platformName\":\"Windows\",\"app\":\"C:\\\\x.exe\",\"appWorkingDir\":\"C:\\\\w\",\"appArguments\":\"-v\",\"ms:waitForAppLaunch\":5,\"newCommandTimeout\":600}}",
            server.LastNewSessionBody);
    }

    [Fact]
    public void NovaWindows_StartSession_StaysNestedUnderAppiumOptions()
    {
        using var server = new FakeAppiumServer();
        var settings = Settings("NovaWindows");
        settings.NewCommandTimeoutMinutes = 10;
        settings.WaitForAppLaunch = 5;

        Manager(settings).StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe", Arguments = "-v", WorkingDirectory = "C:\\w" },
            "NovaWindows", "s1", server.BaseUrl, settings);

        Assert.Equal(
            "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:options\":{\"app\":\"C:\\\\x.exe\",\"appWorkingDir\":\"C:\\\\w\",\"appArguments\":\"-v\",\"ms:waitForAppLaunch\":5000,\"newCommandTimeout\":600,\"automationName\":\"NovaWindows\"}}]}}",
            server.LastNewSessionBody);
    }

    [Fact]
    public void WinAppDriver_AttachToWindow_SendsTheRootSessionAndTheWindowSessionAsDesiredCapabilities()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = Window };

        Manager(Settings("WinAppDriver")).AttachToWindow("Target", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal(new[]
        {
            "{\"desiredCapabilities\":{\"platformName\":\"Windows\",\"app\":\"Root\"}}",
            "{\"desiredCapabilities\":{\"platformName\":\"Windows\",\"appTopLevelWindow\":\"ff\"}}",
        }, server.NewSessionBodies);
    }

    [Fact]
    public void NovaWindows_AttachToWindow_StaysNested()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = Window };

        Manager(Settings("NovaWindows")).AttachToWindow("Target", "NovaWindows", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal(new[]
        {
            "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:options\":{\"app\":\"Root\",\"automationName\":\"NovaWindows\"}}]}}",
            "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:options\":{\"appTopLevelWindow\":\"ff\",\"automationName\":\"NovaWindows\"}}]}}",
        }, server.NewSessionBodies);
    }

    [Theory]
    [InlineData("WinAppDriver", "{\"desiredCapabilities\":{\"platformName\":\"Windows\",\"appTopLevelWindow\":\"ff\"}}")]
    [InlineData("NovaWindows", "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:options\":{\"appTopLevelWindow\":\"ff\",\"automationName\":\"NovaWindows\"}}]}}")]
    public void ReattachSession_SendsTheWindowSessionInTheDriversShape(string driverType, string expectedLastBody)
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = Window };
        var settings = Settings(driverType);
        var manager = Manager(settings);
        manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, driverType, "s1", server.BaseUrl, settings);

        manager.ReattachSession("s1", "Target", driverType, server.BaseUrl, settings);

        Assert.Equal(expectedLastBody, server.LastNewSessionBody);
    }

    [Fact]
    public void WinAppDriver_StartSession_ReadsTheSessionIdOfALegacyAnswer_AndBindsTheDriverToIt()
    {
        using var server = new FakeAppiumServer { NewSessionResponse = "{\"sessionId\":\"EDF21F42\",\"status\":0,\"value\":{\"app\":\"C:\\\\x.exe\",\"platformName\":\"Windows\"}}" };
        var settings = Settings("WinAppDriver");
        var manager = Manager(settings);

        var id = manager.StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings);

        Assert.Equal("s1", id);
        Assert.Equal("EDF21F42", manager.GetDriver("s1").SessionId.ToString());
    }

    [Fact]
    public void WinAppDriver_StartSession_RefusedCapabilities_SurfaceWinAppDriversOwnMessage()
    {
        using var server = new FakeAppiumServer
        {
            NewSessionStatus = 400,
            NewSessionResponse = "{\"status\":100,\"value\":{\"error\":\"invalid argument\",\"message\":\"Bad capabilities. Specify either app or appTopLevelWindow to create a session\"}}",
        };
        var settings = Settings("WinAppDriver");

        var ex = Assert.Throws<OpenQA.Selenium.WebDriverException>(() =>
            Manager(settings).StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe" }, "WinAppDriver", "s1", server.BaseUrl, settings));

        Assert.Contains("Bad capabilities", ex.Message);
    }
}

using Bellatrix.Execution;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The exact new-session requests the desktop manager sends, on the wire. WinAppDriver 1.2 reads its capabilities flat
/// ("appium:app", "appium:appTopLevelWindow"); it answers "Bad capabilities. Specify either app or appTopLevelWindow" to the
/// same keys nested under "appium:options". NovaWindows takes them nested and its requests must not change.
/// </summary>
public class DesktopNewSessionWireTests
{
    private const string Window = "<Root><Window Name=\"Target Window\" NativeWindowHandle=\"255\" /></Root>";

    private static DesktopMcpSettings Settings(string driverType) => new() { SessionTimeoutMinutes = 0, DriverType = driverType };

    private static DesktopSessionManager Manager(DesktopMcpSettings settings) => new(NullLogger<DesktopSessionManager>.Instance, settings);

    [Fact]
    public void WinAppDriver_StartSession_SendsTheCapabilitiesFlat()
    {
        using var server = new FakeAppiumServer();
        var settings = Settings("WinAppDriver");
        settings.NewCommandTimeoutMinutes = 10;
        settings.WaitForAppLaunch = 5;

        Manager(settings).StartSession(new DesktopAppDefinition { Name = "a", Path = "C:\\x.exe", Arguments = "-v", WorkingDirectory = "C:\\w" },
            "WinAppDriver", "s1", server.BaseUrl, settings);

        Assert.Equal(
            "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:app\":\"C:\\\\x.exe\",\"appium:automationName\":\"Windows\",\"appium:appWorkingDir\":\"C:\\\\w\",\"appium:appArguments\":\"-v\",\"ms:waitForAppLaunch\":5,\"appium:newCommandTimeout\":600}]}}",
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
    public void WinAppDriver_AttachToWindow_SendsTheRootSessionAndTheWindowSessionFlat()
    {
        using var server = new FakeAppiumServer { EvaluateXPath = true, PageSource = Window };

        Manager(Settings("WinAppDriver")).AttachToWindow("Target", "WinAppDriver", null, server.BaseUrl, settings: null, retryCount: 1, retryDelayMs: 1);

        Assert.Equal(new[]
        {
            "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:app\":\"Root\",\"appium:automationName\":\"Windows\"}]}}",
            "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:automationName\":\"Windows\",\"appium:appTopLevelWindow\":\"ff\"}]}}",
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
    [InlineData("WinAppDriver", "{\"capabilities\":{\"firstMatch\":[{\"platformName\":\"Windows\",\"appium:automationName\":\"Windows\",\"appium:appTopLevelWindow\":\"ff\"}]}}")]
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
}

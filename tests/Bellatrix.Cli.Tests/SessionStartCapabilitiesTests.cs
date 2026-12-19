using System.Text.Json;
using Bellatrix.Execution;
using Bellatrix.Execution.Mobile;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The capabilities a fresh session sends to the Appium / WinAppDriver server, checked on the wire with
/// <see cref="FakeAppiumServer"/>. Appium.WebDriver 9 throws for some capabilities that older versions accepted (an
/// `AddAdditionalAppiumOption("deviceName", ...)` is rejected: the property must be used), and that only shows when a
/// session is really started, so these tests start one against the fake server. No emulator, device or driver needed.
/// </summary>
public class SessionStartCapabilitiesTests
{
    /// <summary>Selenium 4.55 sends the capabilities as <c>capabilities.firstMatch[0]</c>.</summary>
    private static JsonElement SentCapabilities(FakeAppiumServer server)
    {
        Assert.Equal(1, server.NewSessionRequestCount);
        var body = server.LastNewSessionBody;
        Assert.False(string.IsNullOrEmpty(body), "no NewSession body was captured");
        using var doc = JsonDocument.Parse(body!);
        if (!doc.RootElement.TryGetProperty("capabilities", out var capabilities)
            || !capabilities.TryGetProperty("firstMatch", out var firstMatch)
            || firstMatch.GetArrayLength() != 1)
        {
            throw new Xunit.Sdk.XunitException("NewSession body has no capabilities.firstMatch[0]: " + body);
        }

        return firstMatch[0].Clone();
    }

    [Theory]
    [InlineData("android", "Android", "Android Emulator", "UiAutomator2")]
    [InlineData("ios", "iOS", "iPhone Simulator", "XCUITest")]
    public void MobileStartSession_SendsPlatformDeviceAppAndAutomationName(string platform, string platformName, string deviceName, string automationName)
    {
        using var server = new FakeAppiumServer();
        var manager = new MobileSessionManager(NullLogger<MobileSessionManager>.Instance);

        manager.StartSession(platform, "/apps/ApiDemos-debug.apk", sessionId: "s1", appiumUrl: server.BaseUrl);

        var caps = SentCapabilities(server);
        Assert.Equal(platformName, caps.GetProperty("platformName").GetString());
        Assert.Equal(deviceName, caps.GetProperty("appium:deviceName").GetString());
        Assert.Equal("/apps/ApiDemos-debug.apk", caps.GetProperty("appium:app").GetString());
        Assert.Equal(automationName, caps.GetProperty("appium:automationName").GetString());
    }

    [Fact]
    public void MobileStartSession_AUserDeviceNameAndExtraCapabilities_AreSent()
    {
        using var server = new FakeAppiumServer();
        var manager = new MobileSessionManager(NullLogger<MobileSessionManager>.Instance);

        manager.StartSession("android", "/apps/a.apk", deviceName: "Pixel_6", sessionId: "s1", appiumUrl: server.BaseUrl,
            additionalCapabilities: new Dictionary<string, object>
            {
                ["platformVersion"] = "14",
                ["appium:noReset"] = true,
                ["udid"] = "emulator-5554",
            });

        var caps = SentCapabilities(server);
        Assert.Equal("Pixel_6", caps.GetProperty("appium:deviceName").GetString());
        Assert.Equal("14", caps.GetProperty("appium:platformVersion").GetString());
        Assert.True(caps.GetProperty("appium:noReset").GetBoolean());
        Assert.Equal("emulator-5554", caps.GetProperty("appium:udid").GetString());
    }

    // NovaWindows takes the capabilities nested; WinAppDriver 1.2 takes them flat (see DesktopNewSessionWireTests).
    [Theory]
    [InlineData("NovaWindows", "NovaWindows")]
    public void DesktopStartSession_SendsTheAppUnderAppiumOptions_AndTheAutomationName(string driverType, string automationName)
    {
        using var server = new FakeAppiumServer();
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, new DesktopMcpSettings { SessionTimeoutMinutes = 0 });
        var app = new DesktopAppDefinition { Name = "ad-hoc", Path = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" };

        manager.StartSession(app, driverType, "s1", server.BaseUrl);

        var caps = SentCapabilities(server);
        Assert.Equal("Windows", caps.GetProperty("platformName").GetString());
        var options = caps.GetProperty("appium:options");
        Assert.Equal(automationName, options.GetProperty("automationName").GetString());
        Assert.Equal(app.Path, options.GetProperty("app").GetString());
    }

    // The CS0618 fix must not change the request: Appium's replacement type WincoreDriver adds a top-level
    // "appium:automationName": "Wincore", which neither WinAppDriver nor NovaWindows was sent before.
    [Theory]
    [InlineData("NovaWindows")]
    public void DesktopStartSession_SendsOnlyPlatformNameAndAppiumOptions(string driverType)
    {
        using var server = new FakeAppiumServer();
        var manager = new DesktopSessionManager(NullLogger<DesktopSessionManager>.Instance, new DesktopMcpSettings { SessionTimeoutMinutes = 0 });
        var app = new DesktopAppDefinition { Name = "ad-hoc", Path = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" };

        manager.StartSession(app, driverType, "s1", server.BaseUrl);

        var caps = SentCapabilities(server);
        Assert.Equal(new[] { "platformName", "appium:options" }, caps.EnumerateObject().Select(p => p.Name));
    }
}

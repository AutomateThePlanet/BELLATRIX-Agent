using Bellatrix.Execution.Mobile;
using Microsoft.Extensions.Logging.Abstractions;
using OpenQA.Selenium.Appium.Android;
using OpenQA.Selenium.Appium.iOS;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// Attach-by-id for mobile sessions (`MobileSessionManager.MountExisting`). Appium.WebDriver 9 removed the
/// `(ICommandExecutor, ICapabilities)` constructor the mount used to find by reflection; it now binds through the public
/// `(ICommandExecutor, DriverOptions)` constructor of AndroidDriver / IOSDriver. No emulator, device or Appium server is
/// needed: <see cref="FakeAppiumServer"/> stands in for the server over real HTTP.
/// </summary>
public class MobileSessionManagerMountExistingTests
{
    [Fact]
    public void MountExisting_Android_BindsAnAndroidDriver_ToTheSuppliedSessionId_WithoutANewSession()
    {
        using var server = new FakeAppiumServer();
        var manager = new MobileSessionManager(NullLogger<MobileSessionManager>.Instance);

        var driver = manager.MountExisting("existing-android", server.BaseUrl, TimeSpan.FromSeconds(5), MobileSessionManager.BuildCapsJson("android"));

        Assert.IsType<AndroidDriver>(driver);
        Assert.Equal("existing-android", driver.SessionId.ToString());
        Assert.Equal(0, server.NewSessionRequestCount);
        Assert.Same(driver, manager.GetDriver("existing-android"));
    }

    [Fact]
    public void MountExisting_IOS_BindsAnIOSDriver_ToTheSuppliedSessionId_WithoutANewSession()
    {
        using var server = new FakeAppiumServer();
        var manager = new MobileSessionManager(NullLogger<MobileSessionManager>.Instance);

        var driver = manager.MountExisting("existing-ios", server.BaseUrl, TimeSpan.FromSeconds(5), MobileSessionManager.BuildCapsJson("ios"));

        Assert.IsType<IOSDriver>(driver);
        Assert.Equal("existing-ios", driver.SessionId.ToString());
        Assert.Equal(0, server.NewSessionRequestCount);
    }

    [Fact]
    public void MountExisting_WithoutCachedCaps_DefaultsToAndroid_AndReturnsTheCachedDriverTheSecondTime()
    {
        var manager = new MobileSessionManager(NullLogger<MobileSessionManager>.Instance);

        var first = manager.MountExisting("existing-default", "http://127.0.0.1:1", TimeSpan.FromSeconds(2));
        var second = manager.MountExisting("existing-default", "http://127.0.0.1:1", TimeSpan.FromSeconds(2));

        Assert.IsType<AndroidDriver>(first);
        Assert.Same(first, second);
    }
}

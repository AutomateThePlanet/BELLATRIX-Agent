using OpenQA.Selenium;
using OpenQA.Selenium.Appium;

namespace Bellatrix.Execution.SessionMounting;

/// <summary>
/// The driver a desktop session is created with. It adds nothing but a public constructor onto the shared
/// <see cref="AppiumDriver"/> base, so the new-session request carries exactly the capabilities
/// <c>DesktopSessionManager</c> built. The obsolete <c>WindowsDriver</c> did the same; its replacement
/// <c>WincoreDriver</c> also puts <c>appium:automationName: "Wincore"</c> at the top level of the request, which is not what
/// WinAppDriver or NovaWindows were sent before.
/// </summary>
internal sealed class WindowsSessionDriver : AppiumDriver
{
    public WindowsSessionDriver(Uri remoteAddress, DriverOptions driverOptions, TimeSpan commandTimeout)
        : base(remoteAddress, driverOptions.ToCapabilities(), commandTimeout)
    {
    }
}

using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using OpenQA.Selenium;
using OpenQA.Selenium.Appium;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>
/// The live half of the desktop locator checks: looks an XPath up the way the element verbs will (<c>FindElements</c>) and,
/// for a single match, reads the element's identity attributes (<c>AutomationId</c>, <c>Name</c>, <c>ClassName</c>,
/// <c>RuntimeId</c>) so the caller can compare them with the saved record.
/// </summary>
public sealed class DesktopLocatorProbe : ILocatorProbe
{
    private readonly AppiumDriver _driver;

    /// <summary>Creates a probe over a live driver.</summary>
    public DesktopLocatorProbe(AppiumDriver driver) => _driver = driver;

    /// <inheritdoc />
    public ProbeResult Probe(IReadOnlyList<string> hostPath, string kind, string value)
    {
        if (kind != LocatorKinds.XPath || hostPath.Count > 0)
        {
            return new ProbeResult { Error = "Desktop locators are XPath only and have no shadow path." };
        }

        try
        {
            var found = _driver.FindElements(By.XPath(value));
            if (found.Count != 1)
            {
                return new ProbeResult { Matches = found.Count };
            }

            var record = new RawElementRecord { Visible = true };
            foreach (var name in DesktopPageSourceParser.KeptAttributes)
            {
                var attribute = ReadAttribute(found[0], name);
                if (!string.IsNullOrEmpty(attribute))
                {
                    record.Attrs[name] = attribute;
                }
            }

            return new ProbeResult { Matches = 1, Only = record };
        }
        catch (Exception ex) when (ex is WebDriverException or InvalidOperationException or ArgumentException)
        {
            return new ProbeResult { Error = ex.Message };
        }
    }

    // A driver may not know an attribute (NovaWindows and WinAppDriver differ); that is "absent", not a failed probe.
    private static string? ReadAttribute(IWebElement element, string name)
    {
        try
        {
            return element.GetAttribute(name);
        }
        catch (Exception ex) when (ex is WebDriverException or NotImplementedException or NotSupportedException)
        {
            return null;
        }
    }
}

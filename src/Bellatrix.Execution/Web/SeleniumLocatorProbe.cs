using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using OpenQA.Selenium;

namespace Bellatrix.Execution.Web;

/// <summary>
/// The live half of the locator checks: looks a selector up through <see cref="ElementResolver"/> (so it sees exactly what
/// the element verbs will see) and, for a single match, asks the in-page collector (single-element mode) what the
/// element is, so the caller can compare it with the saved record.
/// </summary>
public sealed class SeleniumLocatorProbe : ILocatorProbe
{
    private readonly IWebDriver _driver;

    /// <summary>Creates a probe over a live driver.</summary>
    public SeleniumLocatorProbe(IWebDriver driver) => _driver = driver;

    /// <inheritdoc />
    public ProbeResult Probe(IReadOnlyList<string> hostPath, string kind, string value)
    {
        try
        {
            var found = ElementResolver.FindAll(_driver, value, kind, hostPath);
            if (found.Count != 1)
            {
                return new ProbeResult { Matches = found.Count };
            }

            var json = (string?)((IJavaScriptExecutor)_driver).ExecuteScript(SnapshotLinesCollector.Script, found[0]);
            return new ProbeResult { Matches = 1, Only = string.IsNullOrEmpty(json) ? null : RawElementRecord.ParseOne(json) };
        }
        catch (Exception ex) when (ex is WebDriverException or InvalidOperationException or ArgumentException)
        {
            return new ProbeResult { Error = ex.Message };
        }
    }
}

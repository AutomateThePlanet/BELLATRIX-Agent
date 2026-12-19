using System.Xml.Linq;
using System.Xml.XPath;
using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// A recorded UIA page source (<c>*.page-source.xml</c>) that answers XPath lookups like the driver's XML does: real XML,
/// case-sensitive tags and attributes. The replay half of the desktop locator tests: no window, no driver.
/// </summary>
internal sealed class RecordedWindow
{
    private readonly XDocument _doc;

    public RecordedWindow(string pageSourceXml) => _doc = XDocument.Parse(pageSourceXml);

    public static RecordedWindow Load(string path) => new(File.ReadAllText(path));

    /// <summary>The elements the XPath selects, in document order. Throws <see cref="XPathException"/> for an invalid XPath.</summary>
    public IReadOnlyList<XElement> Select(string xpath) => _doc.XPathSelectElements(xpath).ToList();

    /// <summary>An element's identity attributes as the live probe would read them (non-empty only).</summary>
    public static RawElementRecord RecordOf(XElement element)
    {
        var record = new RawElementRecord { Tag = element.Name.LocalName, Visible = true };
        foreach (var name in new[] { "AutomationId", "Name", "ClassName", "RuntimeId" })
        {
            if ((string?)element.Attribute(name) is { Length: > 0 } value)
            {
                record.Attrs[name] = value;
            }
        }

        return record;
    }
}

/// <summary>An <see cref="ILocatorProbe"/> over a <see cref="RecordedWindow"/>: what the live probe reads, from a recording.</summary>
internal sealed class FixtureLocatorProbe : ILocatorProbe
{
    private readonly RecordedWindow _window;

    public FixtureLocatorProbe(RecordedWindow window) => _window = window;

    public ProbeResult Probe(IReadOnlyList<string> hostPath, string kind, string value)
    {
        if (kind != LocatorKinds.XPath || hostPath.Count > 0)
        {
            return new ProbeResult { Error = "desktop locators are XPath only" };
        }

        try
        {
            var found = _window.Select(value);
            return found.Count == 1
                ? new ProbeResult { Matches = 1, Only = RecordedWindow.RecordOf(found[0]) }
                : new ProbeResult { Matches = found.Count };
        }
        catch (XPathException ex)
        {
            return new ProbeResult { Error = ex.Message };
        }
    }
}

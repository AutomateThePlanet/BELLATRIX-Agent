using Bellatrix.Execution.Snapshots.Lines;
using HtmlAgilityPack;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>
/// Turns a WinAppDriver / NovaWindows page source (UIA tree as XML) into the raw element records the desktop lines are
/// formatted from. Pure (no driver), so recorded page sources go through exactly the production parsing.
/// </summary>
public static class DesktopPageSourceParser
{
    /// <summary>The UIA attributes kept on a record, by name (the others are state or geometry and are not collected).</summary>
    public static readonly IReadOnlyList<string> KeptAttributes = new[] { "AutomationId", "Name", "ClassName", "RuntimeId" };

    /// <summary>
    /// One record per XML element in document order: <c>Tag</c> is the UIA ControlType exactly as the driver spells it
    /// (the driver's XPath is case-sensitive), <c>Parent</c> the index of the enclosing element, <c>Attrs</c> the non-empty
    /// <see cref="KeptAttributes"/>, and <c>Visible</c> false only for <c>IsOffscreen="True"</c>.
    /// </summary>
    public static IReadOnlyList<RawElementRecord> Parse(string sourceXml)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(sourceXml);

        var records = new List<RawElementRecord>();
        var indexOf = new Dictionary<HtmlNode, int>();
        foreach (var node in doc.DocumentNode.Descendants().Where(n => n.NodeType == HtmlNodeType.Element))
        {
            var parent = -1;
            for (var p = node.ParentNode; p is not null; p = p.ParentNode)
            {
                if (indexOf.TryGetValue(p, out var parentIndex))
                {
                    parent = parentIndex;
                    break;
                }
            }

            var record = new RawElementRecord
            {
                // OriginalName: HtmlAgilityPack lowercases Name ("ListItem" -> "listitem") and UIA XPath is case-sensitive.
                Tag = node.OriginalName,
                Parent = parent,
                Visible = !string.Equals(node.GetAttributeValue("IsOffscreen", ""), "True", StringComparison.OrdinalIgnoreCase),
            };
            foreach (var name in KeptAttributes)
            {
                var value = node.GetAttributeValue(name, string.Empty);
                if (!string.IsNullOrEmpty(value))
                {
                    record.Attrs[name] = HtmlEntity.DeEntitize(value);
                }
            }

            indexOf[node] = records.Count;
            records.Add(record);
        }

        return records;
    }
}

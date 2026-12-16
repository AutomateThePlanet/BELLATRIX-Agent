using System.Reflection;

namespace Bellatrix.Execution.Snapshots.Lines;

/// <summary>
/// The in-page half of "lines v1": a script that walks <c>document.body</c> in document order (entering open shadow
/// roots) and returns the raw element records as a JSON string. Run it with
/// <c>IJavaScriptExecutor.ExecuteScript(SnapshotLinesCollector.Script)</c>, then
/// <see cref="RawElementRecord.ParseArray"/> and <see cref="SnapshotLinesFormatter.Format"/>.
/// </summary>
public static class SnapshotLinesCollector
{
    private const string ResourceName = "Bellatrix.Execution.Snapshots.Lines.snapshot-lines-collector.js";

    /// <summary>The collector script (an embedded resource), usable as an <c>ExecuteScript</c> body.</summary>
    public static string Script { get; } = Load();

    private static string Load()
    {
        using var stream = typeof(SnapshotLinesCollector).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

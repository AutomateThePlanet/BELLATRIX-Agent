using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots.Desktop;

/// <summary>A loaded desktop snapshot: its records, the window title it was captured at (null when unknown) and the formatter option it used.</summary>
public sealed record DesktopSnapshot(IReadOnlyList<RawElementRecord> Records, string? Window, bool IncludeBrittle);

/// <summary>
/// Persists a desktop snapshot as the same file pair the web uses, under <c>.bellatrix/snapshots/</c>:
/// <c>&lt;session&gt;-&lt;ticks&gt;.lines.txt</c> (the "lines v1" text agents read) and <c>.records.json</c> (every raw UIA
/// record, with the printed line's <c>ref</c> on the ones that have a line). The records file says
/// <c>"domain":"desktop"</c> and keeps the window title in <c>window</c> (where the web keeps <c>url</c>), so a locator
/// refuses a pair of the other domain. Keeps the newest N pairs per session; old desktop <c>.json</c> snapshots, other
/// sessions and mobile files are never touched.
/// </summary>
public sealed class DesktopSnapshotStore
{
    /// <summary>How many snapshot pairs are kept per session unless told otherwise.</summary>
    public const int DefaultKeep = WebSnapshotStore.DefaultKeep;

    private const string LinesExtension = ".lines.txt";
    private const string RecordsExtension = ".records.json";
    private const int FormatVersion = 1;

    private readonly string _dir;
    private readonly WebSnapshotStore _files;

    /// <summary>Creates a store over <paramref name="dir"/> (default: <c>.bellatrix/snapshots</c> in the current directory).</summary>
    public DesktopSnapshotStore(string? dir = null)
    {
        _dir = dir ?? SnapshotStore.DefaultDir;
        _files = new WebSnapshotStore(_dir);
    }

    /// <summary>Formats records with the default options (what a snapshot prints). The only way lines are produced, so refs agree everywhere.</summary>
    public static SnapshotLinesResult Format(IReadOnlyList<RawElementRecord> records, int? maxLines = null, bool includeBrittle = false)
        => DesktopLinesFormatter.Format(records, new SnapshotLinesOptions { MaxLines = maxLines, IncludeBrittle = includeBrittle });

    /// <summary><c>interactive</c> (count) and <c>topControlTypes</c> (most frequent control types among the lines).</summary>
    public static Dictionary<string, object> BuildSummary(SnapshotLinesResult result)
        => new()
        {
            ["interactive"] = result.Entries.Count(e => e.IsInteractive),
            ["topControlTypes"] = result.Entries
                .GroupBy(e => e.Tag)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .Take(6)
                .ToDictionary(g => g.Key, g => (object)g.Count()),
        };

    /// <summary>
    /// Formats and saves the pair (returning its reference, which has the same shape as the web one, and the formatted
    /// result), then deletes the older pairs of the same session beyond <paramref name="keep"/>.
    /// <paramref name="maxLines"/> caps the lines file only; the records file and queries always cover the whole window.
    /// </summary>
    public (WebSnapshotReference Reference, SnapshotLinesResult Result) Save(
        string sessionId, IReadOnlyList<RawElementRecord> records, int? maxLines = null, int keep = DefaultKeep,
        string? window = null, bool includeBrittle = false)
    {
        if (keep < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(keep), "keep must be at least 1.");
        }

        var result = Format(records, maxLines, includeBrittle);
        foreach (var record in records)
        {
            record.Ref = null;
        }

        foreach (var entry in result.Entries)
        {
            records[entry.RecordIndex].Ref = entry.Ref;
        }

        Directory.CreateDirectory(_dir);
        var prefix = WebSnapshotStore.Sanitize(sessionId);
        var ticks = DateTime.UtcNow.Ticks;
        while (File.Exists(Path.Combine(_dir, $"{prefix}-{ticks}{LinesExtension}")))
        {
            ticks++;
        }

        var basePath = Path.Combine(_dir, $"{prefix}-{ticks}");
        var text = result.Text.Length > 0 ? result.Text + "\n" : string.Empty;
        File.WriteAllText(basePath + RecordsExtension, SerializeRecords(records, window, includeBrittle), new UTF8Encoding(false));
        File.WriteAllText(basePath + LinesExtension, text, new UTF8Encoding(false));

        _files.DeleteOlder(prefix, keep);

        var reference = new WebSnapshotReference
        {
            Path = basePath + LinesExtension,
            SessionId = sessionId,
            LineCount = result.Lines.Count,
            TotalLines = result.TotalLines,
            ApproxTokens = result.ApproxTokens,
            Truncated = result.Truncated,
            Summary = BuildSummary(result),
        };
        return (reference, result);
    }

    /// <summary>
    /// Loads a saved snapshot from either file of the pair. Throws <see cref="InvalidDataException"/> when the records
    /// file is not a desktop one (a web pair, or an old JSON snapshot).
    /// </summary>
    public DesktopSnapshot LoadSnapshot(string path)
    {
        var recordsPath = RecordsPathOf(path);
        using var doc = JsonDocument.Parse(File.ReadAllText(recordsPath));
        if (!doc.RootElement.TryGetProperty("records", out var records)
            || !doc.RootElement.TryGetProperty("domain", out var domain)
            || domain.ValueKind != JsonValueKind.String || domain.GetString() != "desktop")
        {
            throw new InvalidDataException($"'{recordsPath}' is not a desktop snapshot records file.");
        }

        var window = doc.RootElement.TryGetProperty("window", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() : null;
        var brittle = doc.RootElement.TryGetProperty("includeBrittle", out var b) && b.ValueKind == JsonValueKind.True;
        return new DesktopSnapshot(RawElementRecord.ParseArray(records.GetRawText()), window, brittle);
    }

    /// <summary>The <c>.lines.txt</c> path of the newest pair saved for a session, or null when it has none.</summary>
    public string? Newest(string sessionId) => _files.Newest(sessionId);

    /// <summary>The <c>.lines.txt</c> path for a path to either file of a pair.</summary>
    public static string LinesPathOf(string path) => WebSnapshotStore.LinesPathOf(path);

    /// <summary>The <c>.records.json</c> path for a path to either file of a pair.</summary>
    public static string RecordsPathOf(string path)
    {
        try
        {
            return WebSnapshotStore.RecordsPathOf(path);
        }
        catch (ArgumentException)
        {
            throw new InvalidDataException($"'{path}' is not a desktop snapshot file (expected {LinesExtension} or {RecordsExtension}).");
        }
    }

    // One record per line, empty parts left out, so the file stays small and diffable.
    private static string SerializeRecords(IReadOnlyList<RawElementRecord> records, string? window, bool includeBrittle)
    {
        var json = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var sb = new StringBuilder();
        sb.Append("{\"version\":").Append(FormatVersion)
          .Append(",\"domain\":\"desktop\"")
          .Append(",\"capturedAtUtc\":\"").Append(DateTime.UtcNow.ToString("O")).Append('"');
        if (window is not null)
        {
            sb.Append(",\"window\":").Append(JsonSerializer.Serialize(window, json));
        }

        if (includeBrittle)
        {
            sb.Append(",\"includeBrittle\":true");
        }

        sb.Append(",\"records\":[");
        for (var i = 0; i < records.Count; i++)
        {
            var r = records[i];
            var node = new Dictionary<string, object?> { ["tag"] = r.Tag, ["parent"] = r.Parent };
            if (r.Ref is not null) node["ref"] = r.Ref;
            if (r.Attrs.Count > 0) node["attrs"] = r.Attrs;
            node["visible"] = r.Visible;
            sb.Append(i == 0 ? "\n  " : ",\n  ").Append(JsonSerializer.Serialize(node, json));
        }

        return sb.Append("\n]}\n").ToString();
    }
}

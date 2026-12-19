using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Bellatrix.Execution.Snapshots.Lines;

namespace Bellatrix.Execution.Snapshots;

/// <summary>
/// The compact reference <c>bellatrix web snapshot</c> returns instead of the page: where the lines file is and how big
/// the snapshot is. JSON keys are the command's output contract.
/// </summary>
public sealed class WebSnapshotReference
{
    /// <summary>The <c>.lines.txt</c> file (what the locator specialist reads); its sibling <c>.records.json</c> has the same base name.</summary>
    [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;

    /// <summary>The session the snapshot was taken in.</summary>
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = string.Empty;

    /// <summary>Lines in the file.</summary>
    [JsonPropertyName("lineCount")] public int LineCount { get; set; }

    /// <summary>Lines the page produced; larger than <see cref="LineCount"/> when the file was capped.</summary>
    [JsonPropertyName("totalLines")] public int TotalLines { get; set; }

    /// <summary>Approximate tokens of the file (characters / 4).</summary>
    [JsonPropertyName("approxTokens")] public int ApproxTokens { get; set; }

    /// <summary>True when <c>--max-lines</c> cut the file short.</summary>
    [JsonPropertyName("truncated")] public bool Truncated { get; set; }

    /// <summary><c>interactive</c> (count) and <c>topTags</c> (most frequent tags among the lines).</summary>
    [JsonPropertyName("summary")] public Dictionary<string, object> Summary { get; set; } = new();
}

/// <summary>A loaded snapshot: its records, the page URL it was captured at (null when unknown) and the formatter option it used.</summary>
public sealed record WebSnapshot(IReadOnlyList<RawElementRecord> Records, string? Url, bool IncludeBrittle);

/// <summary>
/// Persists a web snapshot as a pair of files with one base name under <c>.bellatrix/snapshots/</c>:
/// <c>&lt;base&gt;.lines.txt</c> (the "lines v1" text agents read) and <c>&lt;base&gt;.records.json</c> (every raw
/// record, with the printed line's <c>ref</c> on the ones that have a line; for building locators later, never
/// printed by default). Keeps the newest N pairs per session. Web only: desktop and mobile use <see cref="SnapshotStore"/>.
/// </summary>
public sealed class WebSnapshotStore
{
    /// <summary>How many snapshot pairs are kept per session unless told otherwise.</summary>
    public const int DefaultKeep = 20;

    private const string LinesExtension = ".lines.txt";
    private const string RecordsExtension = ".records.json";
    private const int FormatVersion = 1;

    private readonly string _dir;

    /// <summary>Creates a store over <paramref name="dir"/> (default: <c>.bellatrix/snapshots</c> in the current directory).</summary>
    public WebSnapshotStore(string? dir = null) => _dir = dir ?? SnapshotStore.DefaultDir;

    /// <summary>Formats records with the default options (what a snapshot prints). The only way lines are produced, so refs agree everywhere.</summary>
    public static SnapshotLinesResult Format(IReadOnlyList<RawElementRecord> records, int? maxLines = null, bool includeBrittle = false)
        => SnapshotLinesFormatter.Format(records, new SnapshotLinesOptions { MaxLines = maxLines, IncludeBrittle = includeBrittle });

    /// <summary>The reference for an already formatted snapshot (used when nothing is saved too).</summary>
    public static Dictionary<string, object> BuildSummary(SnapshotLinesResult result)
        => new()
        {
            ["interactive"] = result.Entries.Count(e => e.IsInteractive),
            ["topTags"] = result.Entries
                .GroupBy(e => e.Tag)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .Take(6)
                .ToDictionary(g => g.Key, g => (object)g.Count()),
        };

    /// <summary>
    /// Formats and saves the pair (returning its reference and the formatted result), then deletes the older pairs of the same session beyond <paramref name="keep"/>.
    /// <paramref name="maxLines"/> caps the lines file only; the records file and queries always cover the whole page.
    /// </summary>
    public (WebSnapshotReference Reference, SnapshotLinesResult Result) Save(
        string sessionId, IReadOnlyList<RawElementRecord> records, int? maxLines = null, int keep = DefaultKeep,
        string? url = null, bool includeBrittle = false)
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
        var prefix = Sanitize(sessionId);
        var ticks = DateTime.UtcNow.Ticks;
        while (File.Exists(System.IO.Path.Combine(_dir, $"{prefix}-{ticks}{LinesExtension}")))
        {
            ticks++;
        }

        var basePath = System.IO.Path.Combine(_dir, $"{prefix}-{ticks}");
        var text = result.Text.Length > 0 ? result.Text + "\n" : string.Empty;
        File.WriteAllText(basePath + RecordsExtension, SerializeRecords(records, url, includeBrittle), new UTF8Encoding(false));
        File.WriteAllText(basePath + LinesExtension, text, new UTF8Encoding(false));

        DeleteOlder(prefix, keep);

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

    /// <summary>Loads the records of a saved snapshot from either file of the pair.</summary>
    public IReadOnlyList<RawElementRecord> LoadRecords(string path) => LoadSnapshot(path).Records;

    /// <summary>
    /// Loads a saved snapshot from either file of the pair: the records, the page URL it was taken at (null for a pair
    /// saved without one) and whether it was formatted with the brittle option (which decides which lines have refs).
    /// </summary>
    public WebSnapshot LoadSnapshot(string path)
    {
        var recordsPath = RecordsPathOf(path);
        using var doc = JsonDocument.Parse(File.ReadAllText(recordsPath));
        if (!doc.RootElement.TryGetProperty("records", out var records))
        {
            throw new InvalidDataException($"'{recordsPath}' is not a web snapshot records file.");
        }

        if (doc.RootElement.TryGetProperty("domain", out var domain) && domain.ValueKind == JsonValueKind.String && domain.GetString() != "web")
        {
            throw new InvalidDataException($"'{recordsPath}' is a {domain.GetString()} snapshot records file, not a web one.");
        }

        var url = doc.RootElement.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        var brittle = doc.RootElement.TryGetProperty("includeBrittle", out var b) && b.ValueKind == JsonValueKind.True;
        return new WebSnapshot(RawElementRecord.ParseArray(records.GetRawText()), url, brittle);
    }

    /// <summary>The <c>.lines.txt</c> path of the newest pair saved for a session, or null when it has none.</summary>
    public string? Newest(string sessionId)
    {
        if (!Directory.Exists(_dir))
        {
            return null;
        }

        var pattern = new Regex("^" + Regex.Escape(Sanitize(sessionId)) + @"-(?<ticks>\d+)\.lines\.txt$", RegexOptions.CultureInvariant);
        return Directory.EnumerateFiles(_dir)
            .Select(f => (File: f, Match: pattern.Match(System.IO.Path.GetFileName(f))))
            .Where(x => x.Match.Success && File.Exists(RecordsPathOf(x.File)))
            .OrderByDescending(x => long.Parse(x.Match.Groups["ticks"].Value))
            .Select(x => x.File)
            .FirstOrDefault();
    }

    /// <summary>The <c>.lines.txt</c> path for a path to either file of a pair.</summary>
    public static string LinesPathOf(string path)
        => path.EndsWith(RecordsExtension, StringComparison.OrdinalIgnoreCase) ? path[..^RecordsExtension.Length] + LinesExtension : path;

    /// <summary>The <c>.records.json</c> path for a path to either file of a pair.</summary>
    public static string RecordsPathOf(string path)
    {
        if (path.EndsWith(RecordsExtension, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        if (path.EndsWith(LinesExtension, StringComparison.OrdinalIgnoreCase))
        {
            return path[..^LinesExtension.Length] + RecordsExtension;
        }

        throw new ArgumentException($"'{path}' is not a web snapshot file (expected {LinesExtension} or {RecordsExtension}).", nameof(path));
    }

    internal void DeleteOlder(string prefix, int keep)
    {
        var pattern = new Regex("^" + Regex.Escape(prefix) + @"-(?<ticks>\d+)(?:\.lines\.txt|\.records\.json)$", RegexOptions.CultureInvariant);
        var bases = new Dictionary<long, List<string>>();
        foreach (var file in Directory.EnumerateFiles(_dir))
        {
            var match = pattern.Match(System.IO.Path.GetFileName(file));
            if (match.Success && long.TryParse(match.Groups["ticks"].Value, out var ticks))
            {
                if (!bases.TryGetValue(ticks, out var list))
                {
                    bases[ticks] = list = new List<string>();
                }

                list.Add(file);
            }
        }

        foreach (var (_, files) in bases.OrderByDescending(b => b.Key).Skip(keep))
        {
            foreach (var file in files)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // best effort: a file another process holds is removed by the next save
                }
            }
        }
    }

    // One record per line, empty parts left out, so the file stays small and diffable.
    private static string SerializeRecords(IReadOnlyList<RawElementRecord> records, string? url, bool includeBrittle)
    {
        var json = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var sb = new StringBuilder();
        sb.Append("{\"version\":").Append(FormatVersion)
          .Append(",\"capturedAtUtc\":\"").Append(DateTime.UtcNow.ToString("O")).Append('"');
        if (url is not null)
        {
            sb.Append(",\"url\":").Append(JsonSerializer.Serialize(url, json));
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
            if (r.OwnText is not null) node["ownText"] = r.OwnText;
            if (r.TextContent is not null) node["textContent"] = r.TextContent;
            node["visible"] = r.Visible;
            if (r.HostChain.Count > 0) node["hostChain"] = r.HostChain;
            if (r.HostIds.Count > 0) node["hostIds"] = r.HostIds;
            sb.Append(i == 0 ? "\n  " : ",\n  ").Append(JsonSerializer.Serialize(node, json));
        }

        return sb.Append("\n]}\n").ToString();
    }

    internal static string Sanitize(string s)
        => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_'));
}

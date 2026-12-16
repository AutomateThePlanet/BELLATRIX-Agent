using System.Runtime.CompilerServices;
using System.Text.Json;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The web snapshot pair (<c>.lines.txt</c> + <c>.records.json</c>): saving, the reference, loading, retention.</summary>
public class WebSnapshotStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bellatrix-websnap-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void Save_WritesBothFilesWithOneBaseName_AndTheLinesFileHoldsTheGoldenLines()
    {
        var records = Records("react-hashed");

        var (reference, result) = new WebSnapshotStore(_dir).Save("sess-1", records);

        Assert.EndsWith(".lines.txt", reference.Path);
        var recordsPath = reference.Path[..^".lines.txt".Length] + ".records.json";
        Assert.True(File.Exists(recordsPath));
        Assert.StartsWith("sess-1-", Path.GetFileName(reference.Path));
        var golden = File.ReadAllText(Path.Combine(Dir(), "react-hashed.lines.txt")).Replace("\r\n", "\n");
        Assert.Equal(golden, File.ReadAllText(reference.Path));
        Assert.Equal(17, reference.LineCount);
        Assert.Equal(17, reference.TotalLines);
        Assert.False(reference.Truncated);
        Assert.Equal(result.ApproxTokens, reference.ApproxTokens);
        Assert.Equal((golden.TrimEnd('\n').Length + 3) / 4, reference.ApproxTokens);
        Assert.Equal(12, reference.Summary["interactive"]);
        var topTags = Assert.IsType<Dictionary<string, object>>(reference.Summary["topTags"]);
        Assert.Equal(new[] { "a", "button", "input", "label" }.Order(), topTags.Keys.Where(k => k is "a" or "button" or "input" or "label").Order());
        Assert.True(topTags.Count <= 6);
    }

    [Fact]
    public void Reference_SerializesWithTheDocumentedKeys()
    {
        var (reference, _) = new WebSnapshotStore(_dir).Save("s", Records("deep-wrappers"));

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(reference));
        Assert.Equal(
            new[] { "path", "sessionId", "lineCount", "totalLines", "approxTokens", "truncated", "summary" },
            doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void MaxLines_CapsTheLinesFileOnly_TheRecordsAndTheQueriesSeeTheWholePage()
    {
        var store = new WebSnapshotStore(_dir);

        var (reference, result) = store.Save("s", Records("react-hashed"), maxLines: 5);

        Assert.Equal(5, reference.LineCount);
        Assert.Equal(17, reference.TotalLines);
        Assert.True(reference.Truncated);
        Assert.Equal(5, File.ReadAllLines(reference.Path).Length);
        Assert.Equal(17, result.Entries.Count);
        var loaded = store.LoadRecords(reference.Path);
        Assert.Equal(17, loaded.Count(r => r.Ref is not null));
        Assert.Equal(17, WebSnapshotStore.Format(loaded).Entries.Count);
    }

    [Fact]
    public void RecordsFile_KeepsEveryRawRecord_WithRefsOnPrintedOnes_AndRoundTrips()
    {
        var original = Records("shadow-dom");
        var store = new WebSnapshotStore(_dir);

        var (reference, result) = store.Save("s", original);
        var loaded = store.LoadRecords(reference.Path);

        Assert.Equal(original.Count, loaded.Count);
        Assert.Equal(result.Entries.Count, loaded.Count(r => r.Ref is not null));
        foreach (var entry in result.Entries)
        {
            Assert.Equal(entry.Ref, loaded[entry.RecordIndex].Ref); // stored refs are the printed refs
        }

        for (var i = 0; i < original.Count; i++)
        {
            Assert.Equal(original[i].Tag, loaded[i].Tag);
            Assert.Equal(original[i].Parent, loaded[i].Parent);
            Assert.Equal(original[i].Attrs, loaded[i].Attrs);
            Assert.Equal(original[i].OwnText, loaded[i].OwnText);
            Assert.Equal(original[i].TextContent, loaded[i].TextContent);
            Assert.Equal(original[i].Visible, loaded[i].Visible);
            Assert.Equal(original[i].HostChain, loaded[i].HostChain);
            Assert.Equal(original[i].HostIds, loaded[i].HostIds);
        }

        Assert.Contains(loaded, r => r.HostChain.SequenceEqual(new[] { "app-shell", "user-card" }));
        Assert.Equal(result.Text, WebSnapshotStore.Format(loaded).Text); // formatting the saved records reproduces the lines
    }

    [Fact]
    public void Save_StoresTheUrlAndTheBrittleOption_AndLoadSnapshotReturnsThem()
    {
        var store = new WebSnapshotStore(_dir);
        var records = LocatorTargets();

        var plain = store.Save("s", records, url: "https://example.test/page?x=1#top").Reference.Path;
        var brittle = store.Save("s", records, url: "https://example.test/b", includeBrittle: true);

        var a = store.LoadSnapshot(plain);
        Assert.Equal("https://example.test/page?x=1#top", a.Url);
        Assert.False(a.IncludeBrittle);
        var b = store.LoadSnapshot(WebSnapshotStore.RecordsPathOf(brittle.Reference.Path));
        Assert.Equal("https://example.test/b", b.Url);
        Assert.True(b.IncludeBrittle);
        Assert.Contains(brittle.Result.Lines, l => l.Contains("~class=css-7lk2dd"));
        Assert.DoesNotContain(WebSnapshotStore.Format(a.Records).Lines, l => l.Contains("~class="));
        Assert.Equal(brittle.Result.Text, WebSnapshotStore.Format(b.Records, includeBrittle: b.IncludeBrittle).Text); // refs are rebuilt identically
    }

    [Fact]
    public void LoadSnapshot_OfAPairSavedWithoutAUrl_HasNone()
    {
        var store = new WebSnapshotStore(_dir);
        var path = store.Save("s", Records("deep-wrappers")).Reference.Path;

        Assert.Null(store.LoadSnapshot(path).Url);
    }

    [Fact]
    public void Newest_ReturnsTheLatestPairOfTheSession_OrNull()
    {
        var store = new WebSnapshotStore(_dir);
        Assert.Null(store.Newest("s")); // no directory yet

        store.Save("s", Records("deep-wrappers"));
        store.Save("other", Records("deep-wrappers"));
        var newest = store.Save("s", Records("deep-wrappers")).Reference.Path;

        Assert.Equal(newest, store.Newest("s"));
        Assert.NotNull(store.Newest("other"));
        Assert.Null(store.Newest("missing"));
    }

    [Fact]
    public void LoadRecords_AcceptsEitherFileOfThePair_AndRejectsOtherPaths()
    {
        var store = new WebSnapshotStore(_dir);
        var (reference, _) = store.Save("s", Records("angular-vue"));
        var recordsPath = WebSnapshotStore.RecordsPathOf(reference.Path);

        Assert.Equal(store.LoadRecords(reference.Path).Count, store.LoadRecords(recordsPath).Count);
        Assert.Equal(reference.Path, WebSnapshotStore.LinesPathOf(recordsPath));
        Assert.Throws<ArgumentException>(() => WebSnapshotStore.RecordsPathOf(Path.Combine(_dir, "old.json")));
    }

    [Fact]
    public void Retention_KeepsTheNewestPairsOfOneSession_AndTouchesNothingElse()
    {
        var store = new WebSnapshotStore(_dir);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "sess-a-1.json"), "[]");            // a desktop/mobile style snapshot of the same prefix
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "mine");
        File.WriteAllText(Path.Combine(_dir, "sess-a-2-extra.lines.txt"), "x");   // not <prefix>-<ticks>.<ext>
        var other = store.Save("sess-b", Records("deep-wrappers"), keep: 1).Reference.Path;

        var saved = Enumerable.Range(0, 5).Select(_ => store.Save("sess-a", Records("deep-wrappers"), keep: 3).Reference.Path).ToList();

        var left = Directory.GetFiles(_dir).Select(Path.GetFileName).Order().ToList();
        foreach (var kept in saved.Skip(2))
        {
            Assert.Contains(Path.GetFileName(kept), left);
            Assert.Contains(Path.GetFileName(WebSnapshotStore.RecordsPathOf(kept)), left);
        }

        foreach (var removed in saved.Take(2))
        {
            Assert.DoesNotContain(Path.GetFileName(removed), left);
            Assert.DoesNotContain(Path.GetFileName(WebSnapshotStore.RecordsPathOf(removed)), left);
        }

        Assert.Contains(Path.GetFileName(other), left);
        Assert.Contains("sess-a-1.json", left);
        Assert.Contains("notes.txt", left);
        Assert.Contains("sess-a-2-extra.lines.txt", left);
        Assert.Equal(3 * 2 + 2 + 3, left.Count); // 3 pairs of sess-a, 1 pair of sess-b, 3 foreign files
    }

    [Fact]
    public void Keep_MustBeAtLeastOne()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new WebSnapshotStore(_dir).Save("s", Records("deep-wrappers"), keep: 0));

    [Fact]
    public void AnEmptyPage_SavesAnEmptyLinesFile()
    {
        var (reference, _) = new WebSnapshotStore(_dir).Save("s", Array.Empty<RawElementRecord>());

        Assert.Equal(0, reference.LineCount);
        Assert.Equal(string.Empty, File.ReadAllText(reference.Path));
    }

    private static List<RawElementRecord> LocatorTargets() => Records("locator-targets");

    internal static List<RawElementRecord> Records(string fixture)
        => RawElementRecord.ParseArray(File.ReadAllText(Path.Combine(Dir(), fixture + ".records.json"))).ToList();

    internal static string Dir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshot-lines"));
}

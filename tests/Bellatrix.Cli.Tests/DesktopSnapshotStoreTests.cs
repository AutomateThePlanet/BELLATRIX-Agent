using System.Text.Json;
using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The desktop snapshot pair (<c>.lines.txt</c> + <c>.records.json</c>): saving, the reference, loading, retention, the domain guard.</summary>
public class DesktopSnapshotStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bellatrix-desktopsnap-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static List<RawElementRecord> Records()
        => DesktopPageSourceParser.Parse("""
            <Window ClassName="Frame" Name="Sample" RuntimeId="1.1" IsOffscreen="False">
            <Pane AutomationId="Toolbar" IsOffscreen="False" RuntimeId="1.2">
            <Button AutomationId="saveButton" Name="Save" ClassName="Button" IsOffscreen="False" RuntimeId="1.3" />
            <Edit Name="" AutomationId="1048593" IsOffscreen="False" RuntimeId="1.4" />
            </Pane>
            </Window>
            """).ToList();

    [Fact]
    public void Save_WritesBothFilesWithOneBaseName_AndTheReferenceHasTheWebShape()
    {
        var (reference, result) = new DesktopSnapshotStore(_dir).Save("sess-1", Records(), window: "Sample");

        Assert.EndsWith(".lines.txt", reference.Path);
        Assert.True(File.Exists(reference.Path[..^".lines.txt".Length] + ".records.json"));
        Assert.StartsWith("sess-1-", Path.GetFileName(reference.Path));
        Assert.Equal(
            "n1 Window Name=Sample ClassName=Frame\nn2 Pane AutomationId=Toolbar\nn3 Button AutomationId=saveButton Name=Save\nn4 Edit\n",
            File.ReadAllText(reference.Path));
        Assert.Equal(4, reference.LineCount);
        Assert.Equal(4, reference.TotalLines);
        Assert.False(reference.Truncated);
        Assert.Equal(result.ApproxTokens, reference.ApproxTokens);
        Assert.Equal(2, reference.Summary["interactive"]);
        var top = Assert.IsType<Dictionary<string, object>>(reference.Summary["topControlTypes"]);
        Assert.Equal(1, top["Button"]);
        Assert.False(reference.Summary.ContainsKey("topTags"));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(reference));
        Assert.Equal(new[] { "path", "sessionId", "lineCount", "totalLines", "approxTokens", "truncated", "summary" },
            doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void TheRecordsFile_SaysDesktop_KeepsTheWindow_AndTheRefsOfTheLines()
    {
        var store = new DesktopSnapshotStore(_dir);
        var (reference, _) = store.Save("s", Records(), window: "Sample");

        using var doc = JsonDocument.Parse(File.ReadAllText(reference.Path[..^".lines.txt".Length] + ".records.json"));
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("desktop", doc.RootElement.GetProperty("domain").GetString());
        Assert.Equal("Sample", doc.RootElement.GetProperty("window").GetString());
        Assert.False(doc.RootElement.TryGetProperty("url", out _));
        Assert.False(doc.RootElement.TryGetProperty("includeBrittle", out _));

        var loaded = store.LoadSnapshot(reference.Path);
        Assert.Equal("Sample", loaded.Window);
        Assert.False(loaded.IncludeBrittle);
        Assert.Equal(new int?[] { 1, 2, 3, 4 }, loaded.Records.Select(r => r.Ref));
        Assert.Equal("1.3", loaded.Records[2].Attr("RuntimeId"));
        Assert.Equal("1048593", loaded.Records[3].Attr("AutomationId")); // generated ids stay in the records
    }

    [Fact]
    public void LoadSnapshot_AcceptsEitherFileOfThePair()
    {
        var store = new DesktopSnapshotStore(_dir);
        var (reference, _) = store.Save("s", Records());

        var byRecords = store.LoadSnapshot(reference.Path[..^".lines.txt".Length] + ".records.json");

        Assert.Equal(4, byRecords.Records.Count);
        Assert.Null(byRecords.Window);
    }

    [Fact]
    public void IncludeBrittle_IsRemembered_SoTheRefsAreRebuiltTheSameWay()
    {
        var store = new DesktopSnapshotStore(_dir);
        var (reference, result) = store.Save("s", Records(), includeBrittle: true);

        var loaded = store.LoadSnapshot(reference.Path);

        Assert.True(loaded.IncludeBrittle);
        Assert.Contains("n4 Edit ~AutomationId=1048593", result.Lines);
        Assert.Equal(result.Lines, DesktopSnapshotStore.Format(loaded.Records, includeBrittle: loaded.IncludeBrittle).Lines);
    }

    [Fact]
    public void MaxLines_CapsTheLinesFileOnly_TheRecordsAndTheQueriesSeeTheWholeWindow()
    {
        var store = new DesktopSnapshotStore(_dir);

        var (reference, result) = store.Save("s", Records(), maxLines: 2);

        Assert.Equal(2, reference.LineCount);
        Assert.Equal(4, reference.TotalLines);
        Assert.True(reference.Truncated);
        Assert.Equal(2, File.ReadAllLines(reference.Path).Length);
        Assert.Equal(4, result.Entries.Count);
        Assert.Equal(4, store.LoadSnapshot(reference.Path).Records.Count(r => r.Ref is not null));
    }

    [Fact]
    public void Newest_ReturnsTheLatestPairOfTheSession_AndNullForAnUnknownOne()
    {
        var store = new DesktopSnapshotStore(_dir);
        Assert.Null(store.Newest("s"));
        store.Save("s", Records());
        var (second, _) = store.Save("s", Records());
        store.Save("other", Records());

        Assert.Equal(second.Path, store.Newest("s"));
        Assert.Null(store.Newest("missing"));
    }

    [Fact]
    public void Keep_DeletesOnlyOlderPairsOfTheSameSession_AndLeavesOldJsonAndOtherSessionsAlone()
    {
        Directory.CreateDirectory(_dir);
        var oldJson = Path.Combine(_dir, "s-1.json");
        File.WriteAllText(oldJson, "[]");
        var store = new DesktopSnapshotStore(_dir);
        store.Save("other", Records());
        var first = store.Save("s", Records(), keep: 2).Reference.Path;
        var second = store.Save("s", Records(), keep: 2).Reference.Path;
        var third = store.Save("s", Records(), keep: 2).Reference.Path;

        Assert.False(File.Exists(first));
        Assert.False(File.Exists(first[..^".lines.txt".Length] + ".records.json"));
        Assert.True(File.Exists(second));
        Assert.True(File.Exists(third));
        Assert.True(File.Exists(oldJson));
        Assert.NotNull(store.Newest("other"));
    }

    [Fact]
    public void Keep_BelowOne_IsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new DesktopSnapshotStore(_dir).Save("s", Records(), keep: 0));

    [Fact]
    public void LoadSnapshot_RefusesAWebPair_AnOldJsonSnapshot_AndAForeignFile()
    {
        Directory.CreateDirectory(_dir);
        var web = new WebSnapshotStore(_dir);
        var webRecords = new List<RawElementRecord> { new() { Tag = "button", Visible = true, Attrs = { ["id"] = "go" } } };
        var (webRef, _) = web.Save("w", webRecords, url: "https://example.test/");
        var store = new DesktopSnapshotStore(_dir);

        Assert.Throws<InvalidDataException>(() => store.LoadSnapshot(webRef.Path));
        var oldJson = Path.Combine(_dir, "old.json");
        File.WriteAllText(oldJson, "[]");
        Assert.Throws<InvalidDataException>(() => store.LoadSnapshot(oldJson));
    }

    [Fact]
    public void TheWebStore_RefusesADesktopPair()
    {
        var (reference, _) = new DesktopSnapshotStore(_dir).Save("s", Records());

        var ex = Assert.Throws<InvalidDataException>(() => new WebSnapshotStore(_dir).LoadSnapshot(reference.Path));
        Assert.Contains("desktop", ex.Message);
    }

    [Fact]
    public void TheWebStore_StillLoadsItsOwnPairs_WhichCarryNoDomain()
    {
        var web = new WebSnapshotStore(_dir);
        var (reference, _) = web.Save("w", new List<RawElementRecord> { new() { Tag = "button", Visible = true, Attrs = { ["id"] = "go" } } }, url: "https://example.test/");

        Assert.Equal("https://example.test/", web.LoadSnapshot(reference.Path).Url);
    }
}

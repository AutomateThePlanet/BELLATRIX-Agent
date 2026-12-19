using System.Runtime.CompilerServices;
using System.Text.Json;
using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// The desktop locator ladder on recorded windows (<c>tests/fixtures/snapshots/desktop-*.page-source.xml</c>) with no
/// window and no driver: the lines are goldens (<c>BELLATRIX_UPDATE_GOLDEN=1</c> regenerates, read the diff); every answer-key
/// target is resolved by the PRODUCTION resolver over a probe that evaluates the candidate XPath on the recorded XML, and the
/// candidates must equal the key, with and without <c>--allow-brittle</c>. The key is authored, not generated.
/// </summary>
public class DesktopLocatorFixtureTests
{
    public static readonly string[] Fixtures = { "desktop-calculator", "desktop-volatile", "desktop-wpf-sample", "desktop-winforms-sample", "desktop-sample-app" };

    public static TheoryData<string, string, bool> Goldens()
    {
        var data = new TheoryData<string, string, bool>();
        data.Add("desktop-volatile", "desktop-volatile.lines.txt", false);
        data.Add("desktop-volatile", "desktop-volatile.brittle.lines.txt", true);
        data.Add("desktop-wpf-sample", "desktop-wpf-sample.lines.txt", false);
        data.Add("desktop-wpf-sample", "desktop-wpf-sample.brittle.lines.txt", true);
        data.Add("desktop-winforms-sample", "desktop-winforms-sample.lines.txt", false);
        data.Add("desktop-winforms-sample", "desktop-winforms-sample.brittle.lines.txt", true);
        data.Add("desktop-sample-app", "desktop-sample-app.lines.txt", false);
        data.Add("desktop-sample-app", "desktop-sample-app.brittle.lines.txt", true);
        return data;
    }

    public static TheoryData<string, string> Targets()
    {
        var data = new TheoryData<string, string>();
        foreach (var fixture in Fixtures)
        {
            foreach (var target in Key(fixture).GetProperty("targets").EnumerateArray().Where(t => t.TryGetProperty("locator", out _)))
            {
                data.Add(fixture, target.GetProperty("id").GetString()!);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void RecordedWindow_FormatsToTheGoldenLines(string fixture, string golden, bool includeBrittle)
    {
        var records = Records(fixture);
        var actual = DesktopSnapshotStore.Format(records, includeBrittle: includeBrittle).Text;
        var path = Path.Combine(Dir(), golden);

        if (Environment.GetEnvironmentVariable("BELLATRIX_UPDATE_GOLDEN") == "1" || !File.Exists(path))
        {
            File.WriteAllText(path, actual + "\n");
            Assert.True(Environment.GetEnvironmentVariable("BELLATRIX_UPDATE_GOLDEN") == "1",
                $"Golden '{golden}' was written; review it and re-run.");
            return;
        }

        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n").TrimEnd('\n'), actual);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void Target_ResolvesToTheKeyedCandidates_WithAndWithoutAllowBrittle(string fixture, string targetId)
    {
        var key = Key(fixture);
        var target = key.GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("id").GetString() == targetId);
        var records = Records(fixture);
        var entry = DesktopSnapshotStore.Format(records, includeBrittle: false).Entries.Single(e => "n" + e.Ref == target.GetProperty("ref").GetString());
        Assert.Equal(target.GetProperty("line").GetString(), entry.Line);
        var record = records[entry.RecordIndex];
        var probe = new FixtureLocatorProbe(RecordedWindow.Load(Path.Combine(Dir(), key.GetProperty("source").GetString()!)));
        var expected = target.GetProperty("locator");

        foreach (var (mode, allowBrittle) in new[] { ("default", false), ("allowBrittle", true) })
        {
            if (!expected.TryGetProperty(mode, out var answer))
            {
                continue;
            }

            var result = DesktopLocatorResolver.Resolve(record, records, allowBrittle, probe);

            var actual = result.Candidates.Select(c => $"{c.Candidate.Value} | {c.Candidate.Signal} | {c.Candidate.Stability}").ToArray();
            var wanted = answer.GetProperty("candidates").EnumerateArray()
                .Select(c => $"{c.GetProperty("value").GetString()} | {c.GetProperty("signal").GetString()} | {c.GetProperty("stability").GetString()}").ToArray();
            Assert.True(wanted.SequenceEqual(actual), $"[{fixture}/{targetId}/{mode}]\nexpected:\n  {string.Join("\n  ", wanted)}\nactual:\n  {string.Join("\n  ", actual)}\nnote: {result.Note}");
            Assert.Equal(answer.GetProperty("lacked").GetBoolean(), result.Lacked);
            Assert.Equal(answer.GetProperty("rejected").GetInt32(), result.Rejected);
            if (answer.TryGetProperty("noteContains", out var contains))
            {
                Assert.Contains(contains.GetString()!, result.Note);
            }

            Assert.True(result.Note.Length <= 160);
        }
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void EveryKeyedCandidate_SelectsTheTargetAndOnlyTheTarget_OnTheRecordedWindow(string fixture, string targetId)
    {
        var key = Key(fixture);
        var window = RecordedWindow.Load(Path.Combine(Dir(), key.GetProperty("source").GetString()!));
        var records = Records(fixture);
        var target = key.GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("id").GetString() == targetId);
        var entry = DesktopSnapshotStore.Format(records).Entries.Single(e => "n" + e.Ref == target.GetProperty("ref").GetString());
        var record = records[entry.RecordIndex];

        foreach (var mode in new[] { "default", "allowBrittle" })
        {
            if (!target.GetProperty("locator").TryGetProperty(mode, out var answer))
            {
                continue;
            }

            foreach (var candidate in answer.GetProperty("candidates").EnumerateArray())
            {
                var found = window.Select(candidate.GetProperty("value").GetString()!);
                var single = Assert.Single(found);
                // Some recorded controls report an empty RuntimeId; the resolver then falls back to AutomationId + Name + ClassName.
                Assert.Equal(record.Attr("RuntimeId") ?? "", (string?)single.Attribute("RuntimeId") ?? "");
                Assert.Equal(record.Attr("AutomationId") ?? "", (string?)single.Attribute("AutomationId") ?? "");
                Assert.Equal(record.Attr("Name") ?? "", (string?)single.Attribute("Name") ?? "");
            }
        }
    }

    // The result display's Name is its value ("Display is 0"): it changes with every key press, so the locator
    // must lead with the AutomationId and only flag the Name.
    [Fact]
    public void CalculatorDisplay_ResolvesToTheAutomationIdRung_NotToTheDynamicName()
    {
        var records = Records("desktop-calculator");
        var window = RecordedWindow.Load(Path.Combine(Dir(), "desktop-calculator.page-source.xml"));
        var display = records.Single(r => r.Attr("AutomationId") == "CalculatorResults");

        var result = DesktopLocatorResolver.Resolve(display, records, false, new FixtureLocatorProbe(window));

        Assert.Equal("//*[@AutomationId='CalculatorResults']", result.Candidates[0].Candidate.Value);
        Assert.Equal("automation-id", result.Candidates[0].Candidate.Signal);
        Assert.Contains("Text contains digits and may be dynamic.", result.Note);
        Assert.DoesNotContain(result.Candidates.Take(1), c => c.Candidate.Signal == "name");
    }

    [Theory]
    [InlineData("desktop-calculator")]
    [InlineData("desktop-volatile")]
    [InlineData("desktop-wpf-sample")]
    [InlineData("desktop-winforms-sample")]
    [InlineData("desktop-sample-app")]
    public void NoLine_EverPrints_AGeneratedToken_ARuntimeId_OrAStateAttribute(string fixture)
    {
        var records = Records(fixture);
        var lines = DesktopSnapshotStore.Format(records).Text;

        foreach (var record in records)
        {
            foreach (var attribute in new[] { "AutomationId", "ClassName" })
            {
                if (record.Attr(attribute) is { } value && (attribute == "AutomationId"
                        ? DesktopVolatilityRules.IsGeneratedAutomationId(value)
                        : DesktopVolatilityRules.IsGeneratedClassName(value)))
                {
                    Assert.DoesNotContain(value, lines);
                }
            }

            if (record.Attr("RuntimeId") is { } runtimeId)
            {
                Assert.DoesNotContain(runtimeId, lines);
            }
        }

        Assert.DoesNotContain("IsEnabled", lines);
        Assert.DoesNotContain("IsOffscreen", lines);
    }

    private static IReadOnlyList<RawElementRecord> Records(string fixture)
        => DesktopPageSourceParser.Parse(File.ReadAllText(Path.Combine(Dir(), fixture + ".page-source.xml")));

    private static JsonElement Key(string fixture)
        => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir(), fixture + ".answers.json"))).RootElement.Clone();

    private static string Dir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshots"));
}

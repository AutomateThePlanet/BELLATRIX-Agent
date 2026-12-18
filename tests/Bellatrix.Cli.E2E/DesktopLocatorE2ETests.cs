using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// <c>desktop snapshot</c> / <c>find</c> / <c>locator --ref</c> against a real Windows window over WinAppDriver: the BELLATRIX
/// demo apps (WPF and WinForms, `Bellatrix.Desktop.DemoApps`), started by the driver from the paths in
/// <c>BELLATRIX_E2E_WPF_APP</c> / <c>BELLATRIX_E2E_WINFORMS_APP</c>. Every step is a separate CLI process, as an agent would run it.
/// What is checked: the snapshot pair is saved and holds no generated token or state; <c>find --max</c> is bounded; for a
/// spread of refs every returned candidate is a verified XPath that the window answers again for the same element, and a
/// ref with nothing trustworthy says <c>lacked</c> with a note. The page source, the pairs and a per-ref result file go to
/// <c>BELLATRIX_E2E_ARTIFACTS</c> (default: the temp folder) so the recorded fixtures can be refreshed from a real run.
/// </summary>
public class DesktopLocatorE2ETests
{
    private static readonly string[] InteractiveTypes =
        { "Button", "Edit", "CheckBox", "ComboBox", "RadioButton", "Hyperlink", "MenuItem", "ListItem", "TabItem", "Slider", "Spinner", "SplitButton" };

    private static readonly Regex Line = new(@"^n(?<ref>\d+) (?<type>\S+)(?<rest>.*)$", RegexOptions.Compiled);
    private static readonly Regex Key = new("(?<k>AutomationId|Name|ClassName)=(?<v>\"(?:[^\"\\\\]|\\\\.)*\"|\\S+)", RegexOptions.Compiled);

    [E2EFact(Gates = "DESKTOP")]
    public void WpfSampleApp_Snapshot_Find_Locator() => Run("wpf", "BELLATRIX_E2E_WPF_APP");

    [E2EFact(Gates = "DESKTOP")]
    public void WinFormsSampleApp_Snapshot_Find_Locator() => Run("winforms", "BELLATRIX_E2E_WINFORMS_APP");

    private static void Run(string app, string exeVariable)
    {
        var exe = Environment.GetEnvironmentVariable(exeVariable);
        Skip.IfNot(!string.IsNullOrEmpty(exe) && File.Exists(exe), $"Sample app not found: set {exeVariable} to the .exe (scripts/desktop-e2e-ci.ps1 -Action Apps does).");

        using var cli = new CliProcess($"desktop-{app}");
        cli.Env["McpSettings__Apps__0__Name"] = app;
        cli.Env["McpSettings__Apps__0__Path"] = exe!;
        var artifacts = Path.Combine(Environment.GetEnvironmentVariable("BELLATRIX_E2E_ARTIFACTS") is { Length: > 0 } a ? a : Path.Combine(Path.GetTempPath(), "bellatrix-e2e-artifacts"), app);
        Directory.CreateDirectory(artifacts);

        var start = cli.Run("desktop", "start-session", "--app", app, "--session", "d", "--json");
        CliProcess.SkipIfUnreachable(start, "WinAppDriver");
        _ = start.Ok;
        Thread.Sleep(2000);

        // The raw tree is for the artifact only (a human flag); no agent step reads it.
        File.WriteAllText(Path.Combine(artifacts, $"{app}.page-source.xml"),
            cli.Run("desktop", "get-page-source", "--session", "d", "--allow-large", "--json").Ok.GetProperty("pageSource").GetString()!);

        var snap = cli.Run("desktop", "snapshot", "--session", "d", "--json").Ok;
        var path = Rooted(cli, snap.GetProperty("path").GetString()!);
        Assert.True(snap.GetProperty("lineCount").GetInt32() > 0, "the snapshot has no lines");
        Assert.True(File.Exists(path), $"snapshot lines missing: {path}");
        var records = path.Replace(".lines.txt", ".records.json");
        Assert.True(File.Exists(records), $"snapshot records missing: {records}");
        File.Copy(path, Path.Combine(artifacts, $"{app}.lines.txt"), true);
        File.Copy(records, Path.Combine(artifacts, $"{app}.records.json"), true);

        var lines = File.ReadAllLines(path);
        var text = string.Join('\n', lines);
        Assert.DoesNotContain("RuntimeId", text);
        Assert.DoesNotContain("IsOffscreen", text);
        Assert.DoesNotContain("IsEnabled", text);
        Assert.All(lines, l => Assert.Matches(Line, l));

        // The brittle view keeps the same refs for the same window state, plus the generated handles as ~tokens.
        var brittle = Rooted(cli, cli.Run("desktop", "snapshot", "--session", "d", "--include-brittle", "--json").Ok.GetProperty("path").GetString()!);
        File.Copy(brittle, Path.Combine(artifacts, $"{app}.brittle.lines.txt"), true);

        var narrow = cli.Run("desktop", "find", "--session", "d", "--snapshot", path, "--interactive-only", "--max", "3", "--json").Ok;
        Assert.True(narrow.GetProperty("count").GetInt32() <= 3);
        Assert.True(narrow.GetProperty("total").GetInt32() >= narrow.GetProperty("count").GetInt32());

        var results = new List<object>();
        var resolved = 0;
        foreach (var (refName, line) in Targets(lines))
        {
            var reply = cli.Run("desktop", "locator", "--session", "d", "--ref", refName, "--snapshot", path, "--json").Ok;
            Assert.Equal("desktop", reply.GetProperty("domain").GetString());
            var candidates = reply.GetProperty("candidates").EnumerateArray().ToList();
            Assert.True(candidates.Count <= 3, $"{refName}: more than 3 candidates");

            if (reply.GetProperty("lacked").GetBoolean())
            {
                Assert.Empty(candidates);
                Assert.False(string.IsNullOrWhiteSpace(reply.GetProperty("note").GetString()), $"{refName}: lacked without a note");
                var retry = cli.Run("desktop", "locator", "--session", "d", "--ref", refName, "--snapshot", path, "--allow-brittle", "--json").Ok;
                results.Add(new { @ref = refName, line, lacked = true, note = reply.GetProperty("note").GetString(), brittle = retry.GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("value").GetString()).ToArray() });
                continue;
            }

            Assert.NotEmpty(candidates);
            foreach (var candidate in candidates)
            {
                var value = candidate.GetProperty("value").GetString()!;
                Assert.Equal("xpath", candidate.GetProperty("kind").GetString());
                Assert.Equal("stable", candidate.GetProperty("stability").GetString());
                Assert.StartsWith("//", value);
                Assert.DoesNotMatch(@"\[\d+\]|position\(\)|last\(\)", value);
                Assert.True(candidate.GetProperty("checks").GetProperty("unique").GetBoolean() && candidate.GetProperty("checks").GetProperty("onTarget").GetBoolean());

                // The window answers the same XPath again, independently of the verb that proved it, with the line's own identity.
                foreach (var (attribute, expected) in Identity(line))
                {
                    var actual = cli.Run("desktop", "get-attribute", "--session", "d", "--locator", value, "--attribute", attribute, "--json").Ok.GetProperty("value").GetString();
                    Assert.True(expected == actual, $"{refName} {value}: {attribute} was '{actual}', the line says '{expected}'");
                }
            }

            resolved++;
            results.Add(new { @ref = refName, line, lacked = false, candidates = candidates.Select(c => new { value = c.GetProperty("value").GetString(), signal = c.GetProperty("signal").GetString() }).ToArray(), note = reply.TryGetProperty("note", out var n) ? n.GetString() : null });
        }

        File.WriteAllText(Path.Combine(artifacts, $"{app}.locator-results.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        Assert.True(resolved >= 1, $"no ref of {lines.Length} lines resolved; see {artifacts}");

        _ = cli.Run("desktop", "close-session", "--session", "d", "--json").Ok;
        Assert.Null(cli.Store("desktop").TryGet("d"));
    }

    private static string Rooted(CliProcess cli, string path) => Path.IsPathRooted(path) ? path : Path.Combine(cli.WorkDir, path);

    /// <summary>Up to 8 lines that carry an AutomationId and up to 6 interactive lines that do not: the ladder's first rung and its fallbacks.</summary>
    private static IEnumerable<(string Ref, string Line)> Targets(string[] lines)
    {
        var parsed = lines.Select(l => (Match: Line.Match(l), Text: l)).Where(x => x.Match.Success).ToList();
        var withId = parsed.Where(x => x.Text.Contains("AutomationId=", StringComparison.Ordinal)).Take(8);
        var withoutId = parsed.Where(x => !x.Text.Contains("AutomationId=", StringComparison.Ordinal) && InteractiveTypes.Contains(x.Match.Groups["type"].Value)).Take(6);
        return withId.Concat(withoutId).Select(x => ("n" + x.Match.Groups["ref"].Value, x.Text));
    }

    /// <summary>The printed AutomationId and Name of a line (a Name cut at 80 characters is not compared).</summary>
    private static IEnumerable<(string Attribute, string Expected)> Identity(string line)
    {
        foreach (Match m in Key.Matches(line))
        {
            var key = m.Groups["k"].Value;
            if (key == "ClassName")
            {
                continue;
            }

            var raw = m.Groups["v"].Value;
            var value = raw.StartsWith('"') ? Regex.Unescape(raw[1..^1]) : raw;
            if (value.EndsWith("...", StringComparison.Ordinal))
            {
                continue;
            }

            yield return (key, value);
        }
    }
}

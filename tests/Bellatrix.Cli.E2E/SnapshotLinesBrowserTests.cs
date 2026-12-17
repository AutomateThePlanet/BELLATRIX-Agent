using System.Runtime.CompilerServices;
using System.Text.Json;
using Bellatrix.Execution.Snapshots.Lines;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using WebDriverManager;
using WebDriverManager.DriverConfigs.Impl;
using WebDriverManager.Helpers;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// The in-page collector of the "lines v1" snapshot format against real pages: headless Chrome loads each fixture
/// page of <c>tests/fixtures/snapshot-lines/</c>, the collector runs, the formatter formats, and the result must equal
/// the golden <c>.txt</c> that the unit tests also check against the recorded raw records. Skipped unless
/// <c>BELLATRIX_E2E=1</c> and <c>BELLATRIX_E2E_WEB=1</c> (CI sets them only in its <c>browser-tests</c> job). With <c>BELLATRIX_UPDATE_GOLDEN=1</c> it
/// re-records the <c>.records.json</c> files (then run the unit tests with the same variable to regenerate the
/// <c>.txt</c> goldens from them).
/// </summary>
public class SnapshotLinesBrowserTests
{
    private static readonly string[] Fixtures =
        { "react-hashed", "angular-vue", "shadow-dom", "deep-wrappers", "no-stable-signal", "locator-targets" };

    [E2EFact(Gates = "WEB")]
    public void Collector_ThenFormatter_ReproducesTheGoldenLines_ForEveryFixturePage()
    {
        using var driver = StartHeadlessChrome();
        var update = Environment.GetEnvironmentVariable("BELLATRIX_UPDATE_GOLDEN") == "1";
        var failures = new List<string>();

        foreach (var fixture in Fixtures)
        {
            var page = Path.Combine(Dir(), fixture + ".html");
            driver.Navigate().GoToUrl(new Uri(page).AbsoluteUri);

            var json = (string)((IJavaScriptExecutor)driver).ExecuteScript(SnapshotLinesCollector.Script)!;
            var records = RawElementRecord.ParseArray(json);
            Assert.NotEmpty(records);

            if (update)
            {
                File.WriteAllText(Path.Combine(Dir(), fixture + ".records.json"), OneRecordPerLine(json));
            }

            var variants = new List<(string Golden, SnapshotLinesOptions Options)> { (fixture + ".lines.txt", new()) };
            if (fixture is "no-stable-signal" or "locator-targets")
            {
                variants.Add((fixture + ".brittle.lines.txt", new SnapshotLinesOptions { IncludeBrittle = true }));
            }

            foreach (var (golden, options) in variants)
            {
                var actual = SnapshotLinesFormatter.Format(records, options).Text;
                var path = Path.Combine(Dir(), golden);
                if (!File.Exists(path))
                {
                    if (!update)
                    {
                        failures.Add($"{golden}: golden file is missing");
                    }

                    continue;
                }

                var expected = File.ReadAllText(path).Replace("\r\n", "\n").TrimEnd('\n');
                if (!update && expected != actual)
                {
                    failures.Add($"{golden}:\n--- expected\n{expected}\n--- actual\n{actual}");
                }
            }

            // Behaviour that must hold on a real browser, not only on recorded records.
            if (fixture == "shadow-dom")
            {
                var text = SnapshotLinesFormatter.Format(records).Text;
                Assert.DoesNotContain("SECRET-IN-CLOSED-ROOT", text);
                Assert.Contains("[S:app-shell>user-card] ", text);
            }

            if (fixture == "deep-wrappers")
            {
                // text-transform: uppercase must not reach the printed text.
                var text = SnapshotLinesFormatter.Format(records).Text;
                Assert.Contains("button data-testid=shout {Sign in}", text);
                Assert.DoesNotContain("SIGN IN", text);
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n\n", failures));
    }

    private static IWebDriver StartHeadlessChrome()
    {
        try
        {
            // Same driver setup as the CLI: the chromedriver that matches the installed Chrome.
            new DriverManager().SetUpDriver(new ChromeConfig(), VersionResolveStrategy.MatchingBrowser);
            var options = new ChromeOptions();
            options.AddArguments("--headless=new", "--no-sandbox", "--disable-dev-shm-usage", "--disable-gpu",
                "--window-size=1280,900");
            return new ChromeDriver(ChromeDriverService.CreateDefaultService(), options);
        }
        catch (Exception ex)
        {
            Skip.If(true, $"headless Chrome could not be started: {ex.Message}");
            throw;
        }
    }

    private static string OneRecordPerLine(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return "[\n" + string.Join(",\n", doc.RootElement.EnumerateArray().Select(e => "  " + e.GetRawText())) + "\n]\n";
    }

    private static string Dir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshot-lines"));
}

using System.Runtime.CompilerServices;

namespace Bellatrix.Cli.E2E;

/// <summary>
/// The built <c>bellatrix</c> CLI (<c>BELLATRIX_E2E_EXE</c>) driving headless Chrome over the local page
/// <c>tests/fixtures/web-errors/error-targets.html</c>: a failure the browser driver answered keeps its own error code
/// (<c>element_not_interactable</c>, <c>invalid_selector</c>, <c>element_not_found</c>) and is never <c>driver_unreachable</c>.
/// Local file only (no network but the driver download), so CI runs it in the <c>browser-tests</c> job. Skipped unless
/// <c>BELLATRIX_E2E=1</c> and <c>BELLATRIX_E2E_WEB=1</c>.
/// </summary>
public class WebErrorCodesBrowserTests
{
    [E2EFact(Gates = "WEB")]
    public void AnsweredFailures_KeepTheirOwnCode_NeverDriverUnreachable()
    {
        using var cli = new CliProcess("web-error-codes");
        var start = cli.Run("web", "start-session", "--browser", "chrome", "--headless", "--session", "e1", "--json");
        CliProcess.SkipIfUnreachable(start, "chromedriver");
        _ = start.Ok;
        _ = cli.Run("web", "navigate", "--session", "e1", "--url", new Uri(Path.Combine(Dir(), "error-targets.html")).AbsoluteUri, "--json").Ok;

        _ = cli.Run("web", "click", "--session", "e1", "--locator", "#visible-button", "--json").Ok;

        var hidden = cli.Run("web", "click", "--session", "e1", "--locator", "#hidden-button", "--json");
        Assert.True(hidden.ExitCode != 0 && hidden.ErrorCode == "element_not_interactable", $"a hidden button: expected element_not_interactable, got exit {hidden.ExitCode}: {hidden.Stdout}");

        var invalid = cli.Run("web", "click", "--session", "e1", "--strategy", "css", "--locator", "div[", "--json");
        Assert.True(invalid.ExitCode != 0 && invalid.ErrorCode == "invalid_selector", $"a malformed selector: expected invalid_selector, got exit {invalid.ExitCode}: {invalid.Stdout}");

        var missing = cli.Run("web", "click", "--session", "e1", "--locator", "#no-such-button", "--json");
        Assert.True(missing.ExitCode != 0 && missing.ErrorCode == "element_not_found", $"a missing element: expected element_not_found, got exit {missing.ExitCode}: {missing.Stdout}");
    }

    private static string Dir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "web-errors"));
}

namespace Bellatrix.Cli.E2E;

/// <summary>Mobile over Appium 3 (uiautomator2) on 4723: an Android emulator with ApiDemos.</summary>
public class MobileE2ETests
{
    [E2EFact(Gates = "MOBILE")]
    public void Android_ApiDemos_Start_Snapshot_Find_Click_GetText_Close()
    {
        using var cli = new CliProcess("mobile-android");
        var apk = Environment.GetEnvironmentVariable("BELLATRIX_E2E_APK") is { Length: > 0 } a ? a : "ApiDemos-debug.apk";
        Skip.IfNot(File.Exists(apk), $"APK not found: {apk} (set BELLATRIX_E2E_APK)");

        var start = cli.Run("mobile", "start-session", "--platform", "android", "--app", apk, "--session", "m1", "--json");
        CliProcess.SkipIfUnreachable(start, "Appium");
        Assert.False(string.IsNullOrEmpty(start.Ok.GetProperty("sessionId").GetString()));

        var snap = cli.Run("mobile", "snapshot", "--session", "m1", "--json").Ok;
        Assert.True(snap.GetProperty("elementCount").GetInt32() > 0);
        var path = snap.GetProperty("path").GetString()!;

        var found = cli.Run("mobile", "find", "--session", "m1", "--snapshot", path, "--text", "Views", "--json").Ok;
        // On a miss, say what was on screen (the saved snapshot) instead of a bare "Expected: True".
        Assert.True(found.GetProperty("count").GetInt32() >= 1,
            $"find --text Views returned {found.GetRawText()}; saved snapshot (first 3000 chars): {Head(File.ReadAllText(path), 3000)}");

        _ = cli.Run("mobile", "click", "--session", "m1", "--locator", "Views", "--json").Ok;

        var text = cli.Run("mobile", "get-text", "--session", "m1", "--locator", "//android.widget.TextView[@text='Animation']", "--json").Ok;
        Assert.Equal("Animation", text.GetProperty("text").GetString());

        // is-visible / is-enabled answer for an element that exists; a missing element is element_not_found in every element verb, never false.
        const string missing = "//android.widget.TextView[@text='No Such Label']";
        Assert.True(cli.Run("mobile", "is-visible", "--session", "m1", "--locator", "//android.widget.TextView[@text='Animation']", "--json").Ok.GetProperty("visible").GetBoolean());
        foreach (var verb in new[] { "click", "get-text", "is-visible", "is-enabled" })
        {
            var miss = cli.Run("mobile", verb, "--session", "m1", "--locator", missing, "--json");
            Assert.True(miss.ExitCode != 0 && miss.ErrorCode == "element_not_found", $"{verb}: expected element_not_found, got exit {miss.ExitCode}: {miss.Stdout}");
        }

        // A locator the driver cannot parse is the driver's answer, not "element not found": no "Element not found with ..." label, never unreachable.
        var invalid = cli.Run("mobile", "click", "--session", "m1", "--locator", "//[", "--json");
        Assert.True(invalid.ExitCode != 0 && invalid.ErrorCode is "invalid_selector" or "driver_error",
            $"a malformed XPath: expected invalid_selector (or driver_error), got exit {invalid.ExitCode}: {invalid.Stdout}");
        Assert.DoesNotContain("Element not found", invalid.Stdout);

        _ = cli.Run("mobile", "close-session", "--session", "m1", "--json").Ok;
        Assert.Null(cli.Store("mobile").TryGet("m1"));
    }

    private static string Head(string text, int max) => text.Length <= max ? text : text[..max];
}

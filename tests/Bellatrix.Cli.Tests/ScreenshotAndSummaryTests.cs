using System.Runtime.CompilerServices;
using System.Text.Json;
using Bellatrix.Execution.Snapshots;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>take-screenshot</c> saves a file and returns <c>{path, width, height}</c> unless <c>--inline</c> asks
/// for base64, and the web snapshot summary counts the interactive lines.
/// </summary>
public class ScreenshotAndSummaryTests
{
    [Fact]
    public void Web_TakeScreenshot_SavesUnderBellatrixScreenshots_AndReturnsSize()
    {
        using var server = new FakeSeleniumServer();
        using var repo = new TempRepo();
        Assert.Equal(0, Run(repo.Root, "web", "start-session", "--browser", "chrome", "--remote-url", server.BaseUrl, "--session", "w1").Exit);

        var shot = Run(repo.Root, "web", "take-screenshot", "--session", "w1");
        Assert.Equal(0, shot.Exit);
        using var doc = JsonDocument.Parse(shot.Output);
        var path = doc.RootElement.GetProperty("path").GetString()!;
        Assert.StartsWith(Path.Combine(repo.Root, ".bellatrix", "screenshots"), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".png", path);
        Assert.True(File.Exists(path));
        Assert.Equal(1280, doc.RootElement.GetProperty("width").GetInt32());
        Assert.Equal(720, doc.RootElement.GetProperty("height").GetInt32());
        Assert.False(doc.RootElement.TryGetProperty("screenshot", out _)); // no base64 by default

        Run(repo.Root, "web", "close-session", "--session", "w1");
    }

    [Fact]
    public void Web_TakeScreenshot_OutAndInline()
    {
        using var server = new FakeSeleniumServer();
        using var repo = new TempRepo();
        Assert.Equal(0, Run(repo.Root, "web", "start-session", "--browser", "chrome", "--remote-url", server.BaseUrl, "--session", "w1").Exit);

        var target = Path.Combine(repo.Root, "shots", "step1.png");
        var withOut = Run(repo.Root, "web", "take-screenshot", "--session", "w1", "--out", target);
        Assert.Equal(0, withOut.Exit);
        using (var doc = JsonDocument.Parse(withOut.Output))
        {
            Assert.Equal(target, doc.RootElement.GetProperty("path").GetString());
            Assert.Equal(1280, doc.RootElement.GetProperty("width").GetInt32());
        }

        Assert.True(File.Exists(target)); // the missing parent folder was created

        var inline = Run(repo.Root, "web", "take-screenshot", "--session", "w1", "--inline", "--allow-large");
        Assert.Equal(0, inline.Exit);
        using (var doc = JsonDocument.Parse(inline.Output))
        {
            var bytes = Convert.FromBase64String(doc.RootElement.GetProperty("screenshot").GetString()!);
            Assert.Equal((1280, 720), ScreenshotStore.PngSize(bytes));
            Assert.False(doc.RootElement.TryGetProperty("path", out _));
        }

        Assert.False(Directory.Exists(Path.Combine(repo.Root, ".bellatrix", "screenshots"))); // nothing saved by default dir

        Run(repo.Root, "web", "close-session", "--session", "w1");
    }

    [Fact]
    public void PngSize_ReadsIhdr_AndRejectsNonPng()
    {
        Assert.Equal((3, 2), ScreenshotStore.PngSize(FakeSeleniumServer.PngHeader(3, 2)));
        Assert.Equal((0, 0), ScreenshotStore.PngSize(new byte[] { 1, 2, 3 }));
        Assert.Equal((0, 0), ScreenshotStore.PngSize(new byte[40]));
    }

    [Fact]
    public void WebSnapshotSummary_CountsInteractiveLines_SameAsFindInteractiveOnly()
    {
        var recorded = new WebSnapshotStore().LoadRecords(Path.Combine(FixtureDir(), "web-demo-shop.records.json"));
        var dir = Path.Combine(Path.GetTempPath(), $"bellatrix-summary-{Guid.NewGuid():N}");
        try
        {
            var (reference, _) = new WebSnapshotStore(dir).Save("w1", recorded);

            Assert.Equal(46, reference.Summary["interactive"]); // links, inputs, selects, options, labels, buttons of the shop page
            Assert.Equal(139, reference.LineCount);

            var find = Run(Directory.GetCurrentDirectory(), "web", "find", "--snapshot", reference.Path, "--interactive-only", "--max", "100");
            Assert.Equal(0, find.Exit);
            using var doc = JsonDocument.Parse(find.Output);
            Assert.Equal(46, doc.RootElement.GetProperty("count").GetInt32());
            Assert.Equal(46, doc.RootElement.GetProperty("total").GetInt32());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static string FixtureDir([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "fixtures", "snapshots"));

    private static (int Exit, string Output) Run(string cwd, params string[] args)
    {
        var originalCwd = Directory.GetCurrentDirectory();
        var originalOut = Console.Out;
        var captured = new StringWriter();
        try
        {
            Directory.SetCurrentDirectory(cwd);
            Console.SetOut(captured);
            var exit = CliRunner.Run(args);
            return (exit, captured.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Directory.SetCurrentDirectory(originalCwd);
        }
    }
}

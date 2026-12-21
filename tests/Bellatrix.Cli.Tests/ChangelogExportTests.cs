using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// <c>scripts/changelog-json.ps1</c> (used by <c>scripts/export-website-data.ps1</c>): CHANGELOG.md becomes the website's
/// <c>agent-changelog.json</c>. A version with <c>website:</c> comments is generated, one without is kept as the website file has it, and
/// only a released version (tag) is added. Windows PowerShell runs the real script; no website repository is needed.
/// </summary>
public class ChangelogExportTests
{
    private static string RepoRoot([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    private const string Script = """
        $ErrorActionPreference = 'Stop'
        $u = New-Object Text.UTF8Encoding($false)
        . (Join-Path $env:CL_SCRIPTS 'matrix-json.ps1')
        . (Join-Path $env:CL_SCRIPTS 'changelog-json.ps1')
        $md = [IO.File]::ReadAllText($env:CL_MD, $u)
        $existing = $null
        if ($env:CL_EXISTING) { $existing = [IO.File]::ReadAllText($env:CL_EXISTING, $u) | ConvertFrom-Json }
        $tags = @()
        if ($env:CL_TAGS) { $tags = $env:CL_TAGS -split ',' }
        $result = ConvertTo-AgentChangelog -Markdown $md -Existing $existing -Tags $tags
        [IO.File]::WriteAllText($env:CL_OUT, (ConvertTo-MatrixJson $result), $u)
        """;

    private static JsonElement Generate(string markdown, string? existingJson = null, params string[] tags)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bellatrix-changelog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var mdPath = Path.Combine(dir, "CHANGELOG.md");
            var outPath = Path.Combine(dir, "out.json");
            File.WriteAllText(mdPath, markdown);
            var psi = new ProcessStartInfo("powershell.exe")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", Script })
            {
                psi.ArgumentList.Add(a);
            }

            psi.Environment["CL_SCRIPTS"] = Path.Combine(RepoRoot(), "scripts");
            psi.Environment["CL_MD"] = mdPath;
            psi.Environment["CL_OUT"] = outPath;
            psi.Environment["CL_TAGS"] = string.Join(',', tags);
            if (existingJson is not null)
            {
                var existingPath = Path.Combine(dir, "existing.json");
                File.WriteAllText(existingPath, existingJson);
                psi.Environment["CL_EXISTING"] = existingPath;
            }

            using var process = Process.Start(psi)!;
            var stderr = process.StandardError.ReadToEndAsync();
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, "changelog-json.ps1 failed: " + stderr.Result);
            return JsonDocument.Parse(File.ReadAllText(outPath)).RootElement.Clone();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static List<string> Items(JsonElement release, string group)
        => release.GetProperty("groups").EnumerateArray()
            .Single(g => g.GetProperty("type").GetString() == group)
            .GetProperty("items").EnumerateArray().Select(i => i.GetString()!).ToList();

    [Fact]
    public void TheRealChangelog_GivesTheCuratedEntryOf330()
    {
        var generated = Generate(File.ReadAllText(Path.Combine(RepoRoot(), "CHANGELOG.md")), null, "v3.3.0");

        var release = generated.GetProperty("releases").EnumerateArray().Single(); // the other versions have no marker and no tag here
        Assert.Equal("3.3.0", release.GetProperty("version").GetString());
        Assert.Equal("2026-12-20", release.GetProperty("date").GetString());
        Assert.Equal("https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases/tag/v3.3.0", release.GetProperty("release").GetString());
        Assert.StartsWith("Needs the .NET 10 SDK.", release.GetProperty("summary").GetString());
        Assert.Equal(
            new[] { "Added", "Changed", "Changed (breaking)", "Fixed", "Known issues" },
            release.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("type").GetString()));
        Assert.Equal(11, Items(release, "Added").Count);
        Assert.Equal(6, Items(release, "Changed").Count);
        Assert.Equal(2, Items(release, "Changed (breaking)").Count);
        Assert.Equal(3, Items(release, "Fixed").Count);
        Assert.Single(Items(release, "Known issues"));

        var all = release.GetProperty("groups").EnumerateArray().SelectMany(g => g.GetProperty("items").EnumerateArray().Select(i => i.GetString()!)).ToList();
        Assert.All(all, item =>
        {
            Assert.DoesNotContain("website:", item);
            Assert.DoesNotContain("<!--", item);
            Assert.DoesNotContain("&#45;", item);
            Assert.DoesNotContain("\n", item);
            Assert.DoesNotContain("](docs/", item); // never a link relative to the repository
        });
        Assert.Contains(all, item => item.Contains("`--shadow-path"));
        Assert.Contains("`--adopt`", release.GetProperty("summary").GetString());
    }

    private const string Synthetic = """
        # Changelog

        ## [Unreleased]

        ### Added
        - Not released yet.

        ## [2.0.0] - 2026-02-02

        <!-- website:summary: Two things -&#45; with a flag `-&#45;x`. -->

        ### Added
        - Shown as written, wrapped
          over two lines, with a [guide](docs/guide.md) and an [outside link](https://example.org/a).
        - Repository tooling. <!-- website:skip -->
        - Long internal wording. <!-- website:text: Worded for the website, `-&#45;flag` and <angle> kept. -->

        ### Fixed
        - Only skipped bullets. <!-- website:skip -->

        ## [1.1.0] - 2026-01-11

        ### Added
        - Not generated: the website file already has this version.

        ## [1.0.0] - 2026-01-01

        ### Added
        - Not released as far as the tags know.

        ## [0.9.0] - 2025-12-12

        ### Fixed
        - Released (tag), no markers: generated as written.
        """;

    private const string ExistingFile = """
        {
          "$comment": "old",
          "changelog": "old",
          "releases": [
            { "version": "1.1.0", "date": "2026-01-11", "release": "https://example.org/r/1.1.0", "summary": "kept as it is", "groups": [ { "type": "Added", "items": [ "curated" ] } ] }
          ]
        }
        """;

    [Fact]
    public void AVersionWithMarkers_IsGenerated_AVersionWithout_IsKeptOrAddedOnlyOnceReleased()
    {
        var generated = Generate(Synthetic, ExistingFile, "v0.9.0");
        var releases = generated.GetProperty("releases").EnumerateArray().ToList();

        // [Unreleased] and the unreleased, unmarked 1.0.0 are left out; the order of CHANGELOG.md is kept.
        Assert.Equal(new[] { "2.0.0", "1.1.0", "0.9.0" }, releases.Select(r => r.GetProperty("version").GetString()));

        var generatedRelease = releases[0];
        Assert.Equal("Two things -- with a flag `--x`.", generatedRelease.GetProperty("summary").GetString());
        Assert.False(generatedRelease.TryGetProperty("release", out _)); // no tag v2.0.0, none in the file
        var added = Items(generatedRelease, "Added");
        Assert.Equal(2, added.Count);
        Assert.Equal(
            "Shown as written, wrapped over two lines, with a [guide](https://github.com/AutomateThePlanet/BELLATRIX-Agent/blob/main/docs/guide.md) and an [outside link](https://example.org/a).",
            added[0]);
        Assert.Equal("Worded for the website, `--flag` and <angle> kept.", added[1]);
        Assert.DoesNotContain(generatedRelease.GetProperty("groups").EnumerateArray(), g => g.GetProperty("type").GetString() == "Fixed"); // every bullet skipped: no empty group

        var kept = releases[1];
        Assert.Equal("kept as it is", kept.GetProperty("summary").GetString());
        Assert.Equal(new[] { "curated" }, Items(kept, "Added"));

        var tagged = releases[2];
        Assert.Equal("https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases/tag/v0.9.0", tagged.GetProperty("release").GetString());
        Assert.False(tagged.TryGetProperty("summary", out _));
        Assert.Equal(new[] { "Released (tag), no markers: generated as written." }, Items(tagged, "Fixed"));
    }

    [Fact]
    public void AGeneratedVersion_KeepsTheReleaseUrlOfTheExistingFile()
    {
        var existing = """{ "releases": [ { "version": "2.0.0", "date": "2026-02-02", "release": "https://example.org/r/2.0.0", "groups": [] } ] }""";

        var generated = Generate(Synthetic, existing, "v2.0.0");

        var release = generated.GetProperty("releases").EnumerateArray().First();
        Assert.Equal("https://example.org/r/2.0.0", release.GetProperty("release").GetString());
        Assert.Equal("Two things -- with a flag `--x`.", release.GetProperty("summary").GetString()); // generated, not copied
    }

    [Fact]
    public void ExportWebsiteData_WritesTheChangelogWithTheScript()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "export-website-data.ps1"));

        Assert.Contains("changelog-json.ps1", text);
        Assert.Contains("agent-changelog.json", text);
        Assert.Contains("ConvertTo-AgentChangelog", text);
    }
}

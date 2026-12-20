using System.Diagnostics;
using Bellatrix.Cli.Scaffolding;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>
/// A tag pin is resolved to its commit with <c>git rev-parse &lt;ref&gt;^{commit}</c> in the framework clone: annotated and
/// lightweight tags, loose and packed refs. The clones here are real git repositories made in a temp directory.
/// </summary>
public class FrameworkTagPinTests
{
    private const string Tag = "4.7.1.0";

    internal static string Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // A fixed identity, built at runtime; the machine's git configuration (signing, templates) is not used.
        var email = "tester" + "@" + "example.invalid";
        foreach (var argument in new[] { "-c", "user.name=Tester", "-c", "user.email=" + email, "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false" }.Concat(args))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', args)} failed: {error}");
        return output.Trim();
    }

    /// <summary>A project whose BELLATRIX-Java submodule is a real clone with two commits; HEAD is the second.</summary>
    private static (TempRepo Repo, string Clone, string FirstCommit, string HeadCommit) JavaProjectWithClone()
    {
        var repo = new TempRepo();
        repo.Write(".gitmodules", "[submodule \"BELLATRIX-Java\"]\n\tpath = lib/BELLATRIX-Java\n\turl = https://github.com/" + "AutomateThePlanet/" + "BELLATRIX-Java" + ".git\n");
        repo.Write("Tests/pom.xml", "<project><dependencies><dependency><groupId>solutions.bellatrix</groupId><artifactId>bellatrix.web</artifactId><version>1.0</version></dependency></dependencies></project>");
        var clone = repo.Path("lib/BELLATRIX-Java");
        Directory.CreateDirectory(clone);
        Git(clone, "init", "-q");
        repo.Write("lib/BELLATRIX-Java/a.txt", "one");
        Git(clone, "add", "a.txt");
        Git(clone, "commit", "-q", "-m", "first");
        var first = Git(clone, "rev-parse", "HEAD");
        repo.Write("lib/BELLATRIX-Java/a.txt", "two");
        Git(clone, "commit", "-q", "-a", "-m", "second");
        return (repo, clone, first, Git(clone, "rev-parse", "HEAD"));
    }

    private static string StatusOfTheProject(TempRepo repo)
    {
        var row = Assert.Single(FrameworkDetector.Rows(repo.Root, "java", null));
        Assert.Equal(FrameworkPins.RefFor("java"), row.templatePin);
        return row.status;
    }

    [Theory]
    [InlineData(true, false)] // annotated, loose: the ref file holds the tag object, not the commit
    [InlineData(true, true)] // annotated, packed (peeled line)
    [InlineData(false, false)] // lightweight, loose
    [InlineData(false, true)] // lightweight, packed
    public void ATagAtTheCheckedOutCommit_IsAMatch(bool annotated, bool packed)
    {
        var (repo, clone, _, head) = JavaProjectWithClone();
        using (repo)
        {
            if (annotated)
            {
                Git(clone, "tag", "-a", Tag, "-m", "release");
            }
            else
            {
                Git(clone, "tag", Tag);
            }

            if (packed)
            {
                Git(clone, "pack-refs", "--all");
            }

            Assert.Equal(head, GitCommitResolver.Resolve(clone, Tag)); // annotated tags are peeled to the commit
            Assert.Equal("match", StatusOfTheProject(repo));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATagAtAnotherCommit_IsDifferent(bool annotated)
    {
        var (repo, clone, first, _) = JavaProjectWithClone();
        using (repo)
        {
            if (annotated)
            {
                Git(clone, "tag", "-a", Tag, "-m", "release", first);
            }
            else
            {
                Git(clone, "tag", Tag, first);
            }

            Assert.Equal(first, GitCommitResolver.Resolve(clone, Tag));
            Assert.Equal("differs", StatusOfTheProject(repo));
        }
    }

    [Fact]
    public void ATagThatTheCloneDoesNotHave_IsUnknown_NotDifferent()
    {
        var (repo, clone, _, _) = JavaProjectWithClone();
        using (repo)
        {
            Assert.Null(GitCommitResolver.Resolve(clone, Tag));
            Assert.Equal("unknown", StatusOfTheProject(repo));
        }
    }

    [Fact]
    public void ACommitPin_IsComparedWithoutGit()
    {
        var (repo, clone, first, head) = JavaProjectWithClone();
        using (repo)
        {
            var detection = FrameworkDetector.Detect(repo.Root, "java", "Tests/pom.xml");
            Assert.Equal(head, detection.Sha);
            Assert.Equal(clone, detection.CloneDir);

            string? Missing(string dir, string reference) => GitCommitResolver.ResolveWith("no-such-git-" + Guid.NewGuid().ToString("N"), dir, reference);

            Assert.Equal("match", FrameworkDetector.Status(detection, head, Missing));
            Assert.Equal("differs", FrameworkDetector.Status(detection, first, Missing));
        }
    }

    [Fact]
    public void GitMissing_IsUnknown_EvenForATagTheFilesCouldName()
    {
        var (repo, clone, _, _) = JavaProjectWithClone();
        using (repo)
        {
            Git(clone, "tag", Tag);
            var detection = FrameworkDetector.Detect(repo.Root, "java", "Tests/pom.xml");
            Assert.Contains(Tag, detection.Tags); // the loose ref file names it ...

            string? NoGit(string dir, string reference) => GitCommitResolver.ResolveWith("no-such-git-" + Guid.NewGuid().ToString("N"), dir, reference);

            Assert.Null(NoGit(clone, Tag));
            Assert.Equal("unknown", FrameworkDetector.Status(detection, Tag, NoGit)); // ... but the status is only claimed with git
        }
    }

    [Theory]
    [InlineData("--upload-pack=x")]
    [InlineData("")]
    [InlineData("a b")]
    public void AnUnsafeRef_IsNotPassedToGit(string reference)
    {
        var (repo, clone, _, _) = JavaProjectWithClone();
        using (repo)
        {
            Assert.Null(GitCommitResolver.Resolve(clone, reference));
        }
    }
}

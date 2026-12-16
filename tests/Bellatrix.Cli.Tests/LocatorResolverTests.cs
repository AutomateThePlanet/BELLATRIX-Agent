using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using Xunit;
using static Bellatrix.Cli.Tests.LocatorCandidateBuilderTests;

namespace Bellatrix.Cli.Tests;

/// <summary>The live checks, run against a scripted probe: ordering, the cap of three, rejection reasons, notes, shadow paths.</summary>
public class LocatorResolverTests
{
    /// <summary>A scripted page: selector text (with the host path) to what a lookup finds; unknown selectors match nothing.</summary>
    private sealed class FakeProbe : ILocatorProbe
    {
        public Dictionary<string, ProbeResult> Script { get; } = new();

        public List<string> Calls { get; } = new();

        public ProbeResult Probe(IReadOnlyList<string> hostPath, string kind, string value)
        {
            var key = Key(hostPath, value);
            Calls.Add(key);
            return Script.TryGetValue(key, out var result) ? result : new ProbeResult { Matches = 0 };
        }

        public static string Key(IEnumerable<string> hostPath, string value) => string.Join(">", hostPath) + "|" + value;

        public FakeProbe Unique(string value, RawElementRecord only, params string[] hostPath)
        {
            Script[Key(hostPath, value)] = new ProbeResult { Matches = 1, Only = only };
            return this;
        }
    }

    private static RawElementRecord Button(params (string, string)[] attrs) => Rec("button", "Go", attrs: attrs);

    [Fact]
    public void ReturnsTheFirstThreePassingCandidates_InLadderOrder_AndStopsTrying()
    {
        var target = Button(("data-testid", "go"), ("id", "main-go"), ("aria-label", "Go"), ("name", "go"));
        var probe = new FakeProbe()
            .Unique("[data-testid='go']", target).Unique("#main-go", target).Unique("button[aria-label='Go']", target).Unique("button[name='go']", target);

        var result = LocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.Equal(new[] { "[data-testid='go']", "#main-go", "button[aria-label='Go']" }, result.Candidates.Select(c => c.Candidate.Value));
        Assert.False(result.Lacked);
        Assert.Equal(0, result.Rejected);
        Assert.DoesNotContain(probe.Calls, c => c.Contains("name='go'")); // not tried once three passed
        Assert.All(result.Candidates, c => Assert.Equal(1, c.Matches));
    }

    [Fact]
    public void ACandidateThatMatchesSeveralOrNone_IsRejected_AndTheNextIsTried()
    {
        var target = Button(("data-testid", "go"), ("id", "main-go"), ("name", "go"));
        var probe = new FakeProbe().Unique("#main-go", target);
        probe.Script[FakeProbe.Key(Array.Empty<string>(), "[data-testid='go']")] = new ProbeResult { Matches = 2 };

        var result = LocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.Equal(new[] { "#main-go" }, result.Candidates.Select(c => c.Candidate.Value));
        Assert.Equal(3, result.Rejected); // the test id matched twice; the name and the text matched nothing
        Assert.Contains("3 other candidate(s) failed a check", result.Note);
    }

    [Fact]
    public void AUniqueMatchThatIsAnotherElement_IsOffTarget_AndRejected()
    {
        var target = Button(("id", "main-go"));
        var other = Rec("button", "Stop", attrs: ("id", "main-go"));
        var probe = new FakeProbe().Unique("#main-go", other);

        var result = LocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.True(result.Lacked);
        Assert.Equal(2, result.Rejected); // the id found another element; the text found nothing
        Assert.Contains("1 matched another element", result.Note);
    }

    [Fact]
    public void ToggledStateClasses_DoNotMakeTheMatchOffTarget()
    {
        var target = Button(("id", "main-go"), ("class", "toggle"));
        var live = Button(("id", "main-go"), ("class", "toggle is-active"));
        var probe = new FakeProbe().Unique("#main-go", live);

        Assert.False(LocatorResolver.Resolve(target, new[] { target }, false, probe).Lacked);
    }

    [Fact]
    public void NothingToBuildOn_IsLacked_WithoutAGuess()
    {
        var target = Rec("div", "text");
        var result = LocatorResolver.Resolve(target, new[] { target }, false, new FakeProbe());

        Assert.True(result.Lacked);
        Assert.Empty(result.Candidates);
        Assert.Equal(0, result.Rejected);
        Assert.StartsWith("No stable signal", result.Note);
    }

    [Fact]
    public void BrittleCandidates_NeedTheFlag_AreMarked_AndFailOnlyNonVolatile()
    {
        var target = Rec("button", attrs: ("class", "css-7lk2dd"));
        var probe = new FakeProbe().Unique("button.css-7lk2dd", target);

        var without = LocatorResolver.Resolve(target, new[] { target }, false, probe);
        var with = LocatorResolver.Resolve(target, new[] { target }, true, probe);

        Assert.True(without.Lacked);
        Assert.Contains("--allow-brittle", without.Note);
        var only = Assert.Single(with.Candidates);
        Assert.Equal(("stable", "brittle"), ("stable", only.Candidate.Stability));
        Assert.False(only.Static.NonVolatile);
        Assert.True(only.Static.NonPositional && only.Static.NoState);
        Assert.StartsWith("Brittle", with.Note);
    }

    [Fact]
    public void ADigitInVisibleText_PassesNonVolatile_AndTheNoteSaysItMayBeDynamic()
    {
        var target = Rec("button", "Order 12345");
        var probe = new FakeProbe().Unique("//button[normalize-space()='Order 12345']", target);

        var result = LocatorResolver.Resolve(target, new[] { target }, false, probe);

        var only = Assert.Single(result.Candidates);
        Assert.True(only.Static.NonVolatile);
        Assert.Contains("digits", result.Note);
        Assert.Contains("dynamic", result.Note);
    }

    [Fact]
    public void AnAriaLabelWithAGeneratedHash_IsRejectedWithoutTouchingThePage()
    {
        var target = Rec("button", attrs: ("aria-label", "css-1x2y3z"));
        var probe = new FakeProbe().Unique("button[aria-label='css-1x2y3z']", target);

        var result = LocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.True(result.Lacked);
        Assert.Equal(1, result.Rejected);
        Assert.Empty(probe.Calls);
        Assert.Contains("1 failed static checks", result.Note);
    }

    [Fact]
    public void ALookupThatCannotRun_IsRejected()
    {
        var target = Button(("id", "main-go"));
        var probe = new FakeProbe();
        probe.Script[FakeProbe.Key(Array.Empty<string>(), "#main-go")] = new ProbeResult { Error = "invalid selector" };

        var result = LocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.True(result.Lacked);
        Assert.Contains("1 could not run", result.Note);
    }

    [Fact]
    public void ShadowTargets_ResolveEveryHostFirst_AndReturnTheShadowPath()
    {
        var records = WebSnapshotStoreTests.Records("shadow-dom");
        var target = records.Single(r => r.Attr("aria-label") == "Search users");
        var appShell = records.Single(r => r.Tag == "app-shell");
        var userCard = records.Single(r => r.Tag == "user-card");
        var probe = new FakeProbe()
            .Unique("app-shell", appShell)
            .Unique("[data-testid='card-1']", userCard, "app-shell")
            .Unique("input[aria-label='Search users']", target, "app-shell", "[data-testid='card-1']");

        var result = LocatorResolver.Resolve(target, records, false, probe);

        var first = result.Candidates[0];
        Assert.Equal(new[] { "app-shell", "[data-testid='card-1']" }, first.ShadowPath);
        Assert.Equal(("css", "input[aria-label='Search users']"), (first.Candidate.Kind, first.Candidate.Value));
    }

    [Fact]
    public void AHostThatIsNotUnique_OrNotTheExpectedElement_MakesTheTargetLacked()
    {
        var records = WebSnapshotStoreTests.Records("shadow-dom");
        var target = records.Single(r => r.Attr("aria-label") == "Search users");
        var probe = new FakeProbe();
        probe.Script[FakeProbe.Key(Array.Empty<string>(), "app-shell")] = new ProbeResult { Matches = 2 };

        var result = LocatorResolver.Resolve(target, records, false, probe);

        Assert.True(result.Lacked);
        Assert.Contains("<app-shell> cannot be addressed uniquely", result.Note);

        var wrongHost = new FakeProbe().Unique("app-shell", Rec("app-shell", attrs: ("id", "someone-else")));
        Assert.True(LocatorResolver.Resolve(target, records, false, wrongHost).Lacked);
    }

    [Fact]
    public void AHostFallsBackToTheNextSelector_WhenTheFirstIsNotUnique()
    {
        var records = WebSnapshotStoreTests.Records("shadow-dom");
        var target = records.Single(r => r.Attr("aria-label") == "Search users");
        var appShell = records.Single(r => r.Tag == "app-shell");
        var userCard = records.Single(r => r.Tag == "user-card");
        var probe = new FakeProbe().Unique("app-shell", appShell).Unique("user-card", userCard, "app-shell")
            .Unique("input[aria-label='Search users']", target, "app-shell", "user-card");
        probe.Script[FakeProbe.Key(new[] { "app-shell" }, "[data-testid='card-1']")] = new ProbeResult { Matches = 0 };

        var result = LocatorResolver.Resolve(target, records, false, probe);

        Assert.Equal(new[] { "app-shell", "user-card" }, result.Candidates[0].ShadowPath);
    }

    [Fact]
    public void TheNote_NeverExceeds160Characters()
    {
        var target = Rec("div", "x");
        var result = LocatorResolver.Resolve(target, new[] { target }, false, new FakeProbe());
        Assert.True(result.Note.Length <= LocatorResolver.MaxNoteLength);

        var many = Button(("data-testid", "a"), ("id", "b"), ("aria-label", "c"), ("name", "d"), ("class", "e f g"));
        var probe = new FakeProbe();
        foreach (var key in new[] { "[data-testid='a']", "#b", "button[aria-label='c']", "button[name='d']", "button.e", "button.f", "button.g", "button.e.f.g" })
        {
            probe.Unique(key, Rec("button", "Other"));
        }

        Assert.True(LocatorResolver.Resolve(many, new[] { many }, true, probe).Note.Length <= LocatorResolver.MaxNoteLength);
    }
}

using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using Xunit;
using static Bellatrix.Cli.Tests.DesktopLocatorCandidateBuilderTests;

namespace Bellatrix.Cli.Tests;

/// <summary>The desktop live checks, run against a scripted probe: ordering, the cap of three, rejection reasons, identity, notes.</summary>
public class DesktopLocatorResolverTests
{
    private sealed class ScriptedProbe : ILocatorProbe
    {
        public Dictionary<string, ProbeResult> Script { get; } = new();

        public List<string> Calls { get; } = new();

        public ProbeResult Probe(IReadOnlyList<string> hostPath, string kind, string value)
        {
            Assert.Empty(hostPath);
            Assert.Equal(LocatorKinds.XPath, kind);
            Calls.Add(value);
            return Script.TryGetValue(value, out var result) ? result : new ProbeResult { Matches = 0 };
        }

        public ScriptedProbe Unique(string xpath, RawElementRecord only)
        {
            Script[xpath] = new ProbeResult { Matches = 1, Only = only };
            return this;
        }
    }

    private static IEnumerable<string> Values(LocatorResult r) => r.Candidates.Select(c => c.Candidate.Value);

    [Fact]
    public void ReturnsTheFirstThreePassingCandidates_InLadderOrder_AndStopsTrying()
    {
        var pane = D("Pane", automationId: "Panel");
        var target = D("Button", automationId: "ok", name: "OK", className: "PrimaryButton", parent: 0, runtimeId: "1.2");
        var probe = new ScriptedProbe()
            .Unique("//*[@AutomationId='ok']", target).Unique("//Button[@Name='OK']", target)
            .Unique("//Button[@ClassName='PrimaryButton']", target).Unique("//Pane[@AutomationId='Panel']//Button[@Name='OK']", target);

        var result = DesktopLocatorResolver.Resolve(target, new[] { pane, target }, false, probe);

        Assert.Equal(new[] { "//*[@AutomationId='ok']", "//Button[@Name='OK']", "//Button[@ClassName='PrimaryButton']" }, Values(result));
        Assert.False(result.Lacked);
        Assert.Equal(0, result.Rejected);
        Assert.Equal(new[] { "automation-id", "name", "class" }, result.Candidates.Select(c => c.Candidate.Signal));
        Assert.DoesNotContain(probe.Calls, c => c.Contains("Pane")); // not tried once three passed
        Assert.All(result.Candidates, c => Assert.Equal(1, c.Matches));
    }

    [Fact]
    public void ACandidateThatMatchesSeveralOrNone_IsRejected_AndTheScopedFormIsTried()
    {
        var pane = D("Pane", automationId: "Panel");
        var target = D("Button", name: "OK", parent: 0, runtimeId: "1.2");
        var probe = new ScriptedProbe().Unique("//Pane[@AutomationId='Panel']//Button[@Name='OK']", target);
        probe.Script["//Button[@Name='OK']"] = new ProbeResult { Matches = 2 };

        var result = DesktopLocatorResolver.Resolve(target, new[] { pane, target }, false, probe);

        Assert.Equal(new[] { "//Pane[@AutomationId='Panel']//Button[@Name='OK']" }, Values(result));
        Assert.Equal(1, result.Rejected);
        Assert.Contains("1 other candidate(s) failed a check", result.Note);
    }

    [Fact]
    public void AUniqueMatchThatIsAnotherElement_IsOffTarget_ByRuntimeId()
    {
        var target = D("Button", automationId: "ok", runtimeId: "1.2");
        var other = D("Button", automationId: "ok", runtimeId: "1.9");
        var probe = new ScriptedProbe().Unique("//*[@AutomationId='ok']", other);

        var result = DesktopLocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.True(result.Lacked);
        Assert.Contains("1 matched another element", result.Note);
    }

    [Fact]
    public void AChangedName_DoesNotMakeTheTargetLookWrong_WhenTheRuntimeIdIsTheSame()
    {
        var target = D("Text", automationId: "CalculatorResults", name: "Display is 0", runtimeId: "42.1023");
        var live = D("Text", automationId: "CalculatorResults", name: "Display is 15", runtimeId: "42.1023");
        var probe = new ScriptedProbe().Unique("//*[@AutomationId='CalculatorResults']", live);

        var result = DesktopLocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.Equal(new[] { "//*[@AutomationId='CalculatorResults']" }, Values(result));
    }

    [Fact]
    public void WithoutARuntimeId_TheIdentityFallsBackToAutomationIdNameAndClassName()
    {
        var target = D("Button", automationId: "ok", name: "OK", className: "PrimaryButton");
        var same = D("Button", automationId: "ok", name: "OK", className: "PrimaryButton", runtimeId: "7.7"); // the saved side has none
        var renamed = D("Button", automationId: "ok", name: "Cancel", className: "PrimaryButton");

        Assert.True(DesktopElementIdentity.Matches(same, target));
        Assert.False(DesktopElementIdentity.Matches(renamed, target));
        Assert.True(DesktopElementIdentity.Matches(D("Edit", automationId: "ok", name: "OK", className: "PrimaryButton"), target)); // the tag is not compared
    }

    [Fact]
    public void TheRuntimeId_DecidesWhenBothSidesHaveOne_EvenIfTheAttributesDiffer()
    {
        Assert.True(DesktopElementIdentity.Matches(D("Text", name: "b", runtimeId: "1.1"), D("Text", name: "a", runtimeId: "1.1")));
        Assert.False(DesktopElementIdentity.Matches(D("Text", name: "a", runtimeId: "1.2"), D("Text", name: "a", runtimeId: "1.1")));
    }

    [Fact]
    public void AProbeError_CountsAsRejected_NotAsAGuess()
    {
        var target = D("Button", automationId: "ok");
        var probe = new ScriptedProbe();
        probe.Script["//*[@AutomationId='ok']"] = new ProbeResult { Error = "invalid selector" };

        var result = DesktopLocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.True(result.Lacked);
        Assert.Contains("1 could not run", result.Note);
    }

    [Fact]
    public void NothingToBuild_IsLacked_WithTheDesktopNote_AndNoProbeCalls()
    {
        var target = D("Edit");
        var probe = new ScriptedProbe();

        var result = DesktopLocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.True(result.Lacked);
        Assert.Empty(probe.Calls);
        Assert.Equal(0, result.Rejected);
        Assert.Contains("No stable signal on this element (no AutomationId, Name or readable ClassName", result.Note);
        Assert.DoesNotContain("test id", result.Note);
        Assert.DoesNotContain("allow-brittle", result.Note);
    }

    [Fact]
    public void AGeneratedHandleOnly_IsLacked_WithAHintToAllowBrittle_AndThenReturnedAsBrittle()
    {
        var target = D("Edit", automationId: "1048593", runtimeId: "3.4");
        var probe = new ScriptedProbe().Unique("//*[@AutomationId='1048593']", target);

        var strict = DesktopLocatorResolver.Resolve(target, new[] { target }, false, probe);
        var brittle = DesktopLocatorResolver.Resolve(target, new[] { target }, true, probe);

        Assert.True(strict.Lacked);
        Assert.Contains("Retry with --allow-brittle", strict.Note);
        var only = Assert.Single(brittle.Candidates);
        Assert.Equal("brittle", only.Candidate.Stability);
        Assert.False(only.Static.NonVolatile);
        Assert.Contains("Brittle: built on a generated token.", brittle.Note);
    }

    [Fact]
    public void ADynamicName_IsFlagged_ButTheAutomationIdRungComesFirst()
    {
        var target = D("Text", automationId: "CalculatorResults", name: "Display is 0", runtimeId: "42.1023");
        var probe = new ScriptedProbe()
            .Unique("//*[@AutomationId='CalculatorResults']", target).Unique("//Text[@Name='Display is 0']", target);

        var result = DesktopLocatorResolver.Resolve(target, new[] { target }, false, probe);

        Assert.Equal("automation-id", result.Candidates[0].Candidate.Signal);
        Assert.Contains("Text contains digits and may be dynamic.", result.Note);
    }

    [Fact]
    public void TheNote_IsAtMost160Characters()
    {
        var target = D("Edit", automationId: "1048593", className: "WindowsForms10.EDIT.app.0.141b42a_r6_ad1");

        var result = DesktopLocatorResolver.Resolve(target, new[] { target }, false, new ScriptedProbe());

        Assert.True(result.Note.Length <= LocatorResolver.MaxNoteLength);
    }
}

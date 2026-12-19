using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using Xunit;

namespace Bellatrix.Cli.Tests;

public class DesktopLocatorCandidateBuilderTests
{
    internal static RawElementRecord D(string tag, string? automationId = null, string? name = null, string? className = null, int parent = -1, string? runtimeId = null)
    {
        var record = new RawElementRecord { Tag = tag, Parent = parent, Visible = true };
        if (automationId is not null) record.Attrs["AutomationId"] = automationId;
        if (name is not null) record.Attrs["Name"] = name;
        if (className is not null) record.Attrs["ClassName"] = className;
        if (runtimeId is not null) record.Attrs["RuntimeId"] = runtimeId;
        return record;
    }

    private static IReadOnlyList<(string Value, string Signal, string Stability)> Plan(RawElementRecord target, IReadOnlyList<RawElementRecord> records, bool brittle = false)
        => DesktopLocatorCandidateBuilder.Build(target, records, brittle).Candidates.Select(c => (c.Value, c.Signal, c.Stability)).ToList();

    [Fact]
    public void TheLadder_IsAutomationId_ThenNameWithTheControlType_ThenClassName_ThenTheScopedForms()
    {
        var pane = D("Pane", automationId: "NumberPad");
        var target = D("Edit", automationId: "txtCustomer", name: "Customer", className: "TextBox", parent: 0);

        var plan = Plan(target, new[] { pane, target });

        Assert.Equal(new[]
        {
            ("//*[@AutomationId='txtCustomer']", "automation-id", "stable"),
            ("//Edit[@Name='Customer']", "name", "stable"),
            ("//Edit[@ClassName='TextBox']", "class", "stable"),
            ("//Pane[@AutomationId='NumberPad']//Edit[@Name='Customer']", "name", "stable"),
            ("//Pane[@AutomationId='NumberPad']//Edit[@ClassName='TextBox']", "class", "stable"),
        }, plan);
    }

    [Fact]
    public void AClassName_EqualToTheControlType_IsNoRung()
    {
        var plan = Plan(D("Button", name: "OK", className: "Button"), new[] { D("Button", name: "OK", className: "Button") });

        Assert.Equal(new[] { ("//Button[@Name='OK']", "name", "stable") }, plan);
    }

    [Fact]
    public void AnElementWithNoLeafSignal_IsReachedThroughTheNearestStableAncestor_ByControlType()
    {
        var group = D("Group", automationId: "Toolbar");
        var wrapper = D("Pane", automationId: "1048593", parent: 0);
        var target = D("Edit", parent: 1);

        var plan = Plan(target, new[] { group, wrapper, target });

        Assert.Equal(new[] { ("//Group[@AutomationId='Toolbar']//Edit", "control-type", "stable") }, plan); // the generated pane is skipped
    }

    [Fact]
    public void TheNearestStableAncestorIsTheAnchor()
    {
        var outer = D("Pane", automationId: "Outer");
        var inner = D("Group", automationId: "Inner", parent: 0);
        var target = D("Button", name: "Go", parent: 1);

        var plan = Plan(target, new[] { outer, inner, target });

        Assert.Equal(new[] { "//Button[@Name='Go']", "//Group[@AutomationId='Inner']//Button[@Name='Go']" }, plan.Select(p => p.Value));
    }

    [Fact]
    public void WithoutAnAnchorOrAnySignal_ThereIsNothing_NeverAPositionalGuess()
    {
        var target = D("Edit");

        Assert.Empty(Plan(target, new[] { D("Pane"), target }));
        Assert.Equal(0, DesktopLocatorCandidateBuilder.Build(target, new[] { target }, true).BrittleAvailable);
    }

    [Fact]
    public void GeneratedHandles_AreBrittleCandidates_OnlyOnRequest_AndAreCounted()
    {
        var target = D("Edit", automationId: "1048593", className: "WindowsForms10.EDIT.app.0.141b42a_r6_ad1");
        var records = new[] { target };

        Assert.Empty(Plan(target, records));
        Assert.Equal(2, DesktopLocatorCandidateBuilder.Build(target, records, false).BrittleAvailable);
        Assert.Equal(new[]
        {
            ("//*[@AutomationId='1048593']", "automation-id", "brittle"),
            ("//Edit[@ClassName='WindowsForms10.EDIT.app.0.141b42a_r6_ad1']", "class", "brittle"),
        }, Plan(target, records, brittle: true));
    }

    [Fact]
    public void BrittleCandidates_ComeAfterEveryStableOne()
    {
        var target = D("Edit", automationId: "1048593", name: "Customer");

        var plan = Plan(target, new[] { target }, brittle: true);

        Assert.Equal(new[] { "stable", "brittle" }, plan.Select(p => p.Stability));
        Assert.Equal("//Edit[@Name='Customer']", plan[0].Value);
    }

    [Fact]
    public void QuotesAreHandled_AndAnUnsafeValueSkipsItsRung()
    {
        Assert.Equal("//Button[@Name=\"Don't\"]", Plan(D("Button", name: "Don't"), new[] { D("Button", name: "Don't") }).Single().Value);
        Assert.Equal("//Button[@Name='Say \"hi\"']", Plan(D("Button", name: "Say \"hi\""), new[] { D("Button", name: "Say \"hi\"") }).Single().Value);
        Assert.Empty(Plan(D("Button", name: "both ' and \""), new[] { D("Button", name: "both ' and \"") }));
        Assert.Empty(Plan(D("Button", name: "two\nlines"), new[] { D("Button", name: "two\nlines") }));
    }

    [Fact]
    public void ALongName_IsNoRung()
    {
        var name = new string('x', DesktopLocatorCandidateBuilder.MaxNameLength + 1);

        Assert.Empty(Plan(D("Button", name: name), new[] { D("Button", name: name) }));
    }

    [Fact]
    public void EveryCandidate_IsXPath_AndStaticallyClean_AndNeverCarriesAnIndex()
    {
        var pane = D("Pane", automationId: "Panel");
        var target = D("Button", automationId: "ok", name: "OK", className: "PrimaryButton", parent: 0);

        var plan = DesktopLocatorCandidateBuilder.Build(target, new[] { pane, target }, true).Candidates;

        Assert.All(plan, c =>
        {
            Assert.Equal(LocatorKinds.XPath, c.Kind);
            var checks = DesktopCandidateChecks.Evaluate(c.Kind, c.Value);
            Assert.True(checks.NonPositional && checks.NoState && checks.NonVolatile, c.Value);
        });
        Assert.Equal(plan.Count, plan.Select(c => c.Value).Distinct().Count());
    }
}

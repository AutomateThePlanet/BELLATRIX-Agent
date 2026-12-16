using Bellatrix.Execution.Snapshots;
using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The candidate ladder, built from saved records only (no browser).</summary>
public class LocatorCandidateBuilderTests
{
    internal static RawElementRecord Rec(string tag, string? text = null, bool interactive = false, int parent = -1, string[]? host = null,
        string[]? hostIds = null, params (string Key, string Value)[] attrs)
    {
        var r = new RawElementRecord
        {
            Tag = tag,
            Parent = parent,
            Visible = true,
            OwnText = text,
            HostChain = host?.ToList() ?? new List<string>(),
            HostIds = hostIds?.ToList() ?? new List<string>(),
            Attrs = attrs.ToDictionary(a => a.Key, a => a.Value),
        };
        if (interactive || r.IsInteractive)
        {
            r.TextContent = text ?? string.Empty;
        }

        return r;
    }

    private static string[] Values(RawElementRecord target, bool brittle = false, params RawElementRecord[] others)
        => LocatorCandidateBuilder.Build(target, new[] { target }.Concat(others).ToList(), brittle).Candidates.Select(c => c.Value).ToArray();

    private static LocatorCandidate[] Build(RawElementRecord target, bool brittle = false, params RawElementRecord[] others)
        => LocatorCandidateBuilder.Build(target, new[] { target }.Concat(others).ToList(), brittle).Candidates.ToArray();

    [Fact]
    public void TestAttributes_AreTheFirstRung_InTheirOrder()
    {
        var all = Build(Rec("button", attrs: new[] { ("data-qa", "q"), ("data-testid", "login-submit"), ("data-test", "t"), ("id", "go") }));

        Assert.Equal(new[] { "[data-testid='login-submit']", "[data-test='t']", "[data-qa='q']", "#go" }, all.Select(c => c.Value));
        Assert.All(all.Take(3), c => Assert.Equal("data-testid", c.Signal));
        Assert.Equal("id", all[3].Signal);
    }

    [Fact]
    public void StaticId_IsACandidate_AGeneratedIdIsNot_AndOddIdsAreQuoted()
    {
        Assert.Equal(new[] { "#remember" }, Values(Rec("input", attrs: ("id", "remember"))));
        Assert.Equal(new[] { "[id='a b']" }, Values(Rec("input", attrs: ("id", "a b"))));
        Assert.Empty(Values(Rec("input", attrs: ("id", "input-48213"))));
        Assert.Empty(Values(Rec("input", attrs: ("id", ":r0:"))));
        Assert.Empty(Values(Rec("input", attrs: ("id", "it's"))));
    }

    [Fact]
    public void AriaLabel_UsesTheRole_WhenThereIsOne()
    {
        var withRole = Build(Rec("div", attrs: new[] { ("role", "button"), ("aria-label", "Open menu") }));
        var without = Build(Rec("button", attrs: ("aria-label", "Close dialog")));

        Assert.Equal(("[role='button'][aria-label='Open menu']", "role"), (withRole[0].Value, withRole[0].Signal));
        Assert.Equal(("button[aria-label='Close dialog']", "aria-label"), (without[0].Value, without[0].Signal));
    }

    [Fact]
    public void NameAndPlaceholder_AreScopedByTag()
    {
        var all = Build(Rec("input", attrs: new[] { ("name", "email"), ("placeholder", "you@example.com") }));

        Assert.Equal(new[] { ("input[name='email']", "name"), ("input[placeholder='you@example.com']", "placeholder") },
            all.Select(c => (c.Value, c.Signal)));
    }

    [Fact]
    public void Classes_ReadableTokensOnly_NeverGeneratedOrStateTokens()
    {
        var values = Values(Rec("button", "Go", attrs: ("class", "btn-primary css-1m3qz4e is-active Mui-focused nav-item")));

        Assert.Equal(new[] { "button.btn-primary", "button.nav-item", "button.btn-primary.nav-item" }, values.Where(v => v.StartsWith("button.")));
        Assert.DoesNotContain(values, v => v.Contains("css-1m3qz4e") || v.Contains("is-active") || v.Contains("Mui-focused"));
    }

    [Fact]
    public void Text_IsOnlyForInteractiveElements_UsesTheDomSpelling_AndQuotesSafely()
    {
        Assert.Equal(new[] { "//button[normalize-space()='Sign in']" }, Values(Rec("button", "Sign  in ")));
        Assert.Empty(Values(Rec("div", "Sign in")));                                   // not interactive
        Assert.Empty(Values(Rec("button", new string('x', 81))));                      // too long
        Assert.Equal(new[] { "//button[normalize-space()=\"Don't\"]" }, Values(Rec("button", "Don't")));
        Assert.Empty(Values(Rec("button", "It's \"both\"")));                          // both quote kinds
        Assert.Equal(new[] { "//a[normalize-space()='Home']" }, Values(Rec("a", "Home", attrs: ("href", "/"))));
    }

    [Fact]
    public void LabelRungs_AreXPath_AndOnlyForAControlWithoutAUsableId()
    {
        var label = Rec("label", "Email address", attrs: ("for", "input-48213"));
        var input = Rec("input", attrs: new[] { ("id", "input-48213"), ("type", "email") });
        var staticId = Rec("input", attrs: new[] { ("id", "email"), ("type", "email") });
        var wrapperLabel = Rec("label", "Subscribe to news");
        var wrapped = Rec("input", parent: 0, attrs: ("type", "checkbox"));

        var forLabel = Build(input, false, label);
        var wrapping = LocatorCandidateBuilder.Build(wrapped, new[] { wrapperLabel, wrapped }, false).Candidates;

        Assert.Equal(new[] { "//input[@id=//label[normalize-space()='Email address']/@for]" }, forLabel.Select(c => c.Value));
        Assert.Equal(("label", LocatorKinds.XPath), (forLabel[0].Signal, forLabel[0].Kind));
        Assert.Equal(new[] { "#email" }, Values(staticId, false, label)); // a static id wins; no label rung
        Assert.Equal(new[] { "//label[normalize-space()='Subscribe to news']//input" }, wrapping.Select(c => c.Value));
        Assert.Equal("label", wrapping[0].Signal);
    }

    [Fact]
    public void Ladder_OrdersCssBeforeXPath_AndStableBeforeBrittle()
    {
        var target = Rec("button", "Sign in", attrs: new[]
        {
            ("data-testid", "go"), ("id", "main-go"), ("aria-label", "Go"), ("name", "go"), ("placeholder", "p"),
            ("class", "btn css-7lk2dd"),
        });

        var plan = LocatorCandidateBuilder.Build(target, new[] { target }, allowBrittle: true);

        Assert.Equal(
            new[] { "data-testid", "id", "aria-label", "name", "placeholder", "class", "text", "class" },
            plan.Candidates.Select(c => c.Signal));
        Assert.Equal(new[] { "stable", "stable", "stable", "stable", "stable", "stable", "stable", "brittle" }, plan.Candidates.Select(c => c.Stability));
        Assert.Equal("button.css-7lk2dd", plan.Candidates[^1].Value);
    }

    [Fact]
    public void Brittle_IsBuiltOnlyOnRequest_ButCounted()
    {
        var target = Rec("button", attrs: new[] { ("class", "css-7lk2dd"), ("id", "x-48213") });

        var off = LocatorCandidateBuilder.Build(target, new[] { target }, allowBrittle: false);
        var on = LocatorCandidateBuilder.Build(target, new[] { target }, allowBrittle: true);

        Assert.Empty(off.Candidates);
        Assert.Equal(2, off.BrittleAvailable);
        Assert.Equal(new[] { "#x-48213", "button.css-7lk2dd" }, on.Candidates.Select(c => c.Value));
        Assert.All(on.Candidates, c => Assert.True(c.IsBrittle));
    }

    [Fact]
    public void ShadowTargets_GetCssOnly_NoXPathRungs()
    {
        var target = Rec("button", "Save", host: new[] { "app-shell" }, attrs: ("class", "primary-action"));

        var values = Values(target);

        Assert.Equal(new[] { "button.primary-action" }, values);
    }

    [Fact]
    public void NothingToBuildOn_GivesNoCandidates()
        => Assert.Empty(Values(Rec("div", "text only")));

    // ----- shadow host plans, on the recorded fixtures -----

    private static (RawElementRecord Target, IReadOnlyList<RawElementRecord> Records) Find(string fixture, Func<RawElementRecord, bool> pick)
    {
        var records = WebSnapshotStoreTests.Records(fixture);
        WebSnapshotStore.Format(records); // no-op for refs; the records are what matters
        return (records.Single(pick), records);
    }

    [Fact]
    public void HostPlan_PrefersIdThenTestIdThenTag()
    {
        var (target, records) = Find("shadow-dom", r => r.Attr("aria-label") == "Search users");

        var plan = LocatorCandidateBuilder.Build(target, records, false);

        Assert.Equal(2, plan.Hosts.Count);
        Assert.Equal(new[] { "app-shell" }, plan.Hosts[0].Selectors);
        Assert.Equal(new[] { "[data-testid='card-1']", "user-card" }, plan.Hosts[1].Selectors);
        Assert.All(plan.Hosts, h => Assert.NotNull(h.Record));
        Assert.Equal("user-card", plan.Hosts[1].Record!.Tag);
        Assert.Equal(new[] { "input[aria-label='Search users']", "input[placeholder='Search users']" }, plan.Candidates.Select(c => c.Value));
    }

    [Fact]
    public void HostPlan_ASlottedElement_UsesItsOwnRootChain()
    {
        var (target, records) = Find("shadow-dom", r => r.Attr("data-testid") == "slotted-edit");

        var plan = LocatorCandidateBuilder.Build(target, records, false);

        Assert.Single(plan.Hosts);
        Assert.Equal("app-shell", plan.Hosts[0].Tag);
        Assert.Equal(new[] { "[data-testid='slotted-edit']" }, plan.Candidates.Select(c => c.Value));
    }

    [Fact]
    public void HostPlan_StableHostId_IsTheFirstSelector_AGeneratedOneIsSkipped()
    {
        var (withId, records) = Find("locator-targets", r => r.Attr("aria-label") == "Shadow action");
        var (generated, _) = Find("locator-targets", r => r.Attr("data-testid") == "gen-host-button");

        var a = LocatorCandidateBuilder.Build(withId, records, false);
        var b = LocatorCandidateBuilder.Build(generated, records, false);

        Assert.Equal(new[] { "#basicShadowHost", "div" }, a.Hosts[0].Selectors);
        Assert.Equal(new[] { "gen-host" }, b.Hosts[0].Selectors);
        Assert.Equal("host-3f9a8c7d1e", b.Hosts[0].Id); // kept to verify identity, never used as a selector
    }
}

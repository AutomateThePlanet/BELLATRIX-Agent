using Bellatrix.Execution.Snapshots.Lines;
using Bellatrix.Execution.Snapshots.Locators;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The static checks on selector text: volatility, position, state, and the free-text rule.</summary>
public class CandidateChecksTests
{
    [Theory]
    [InlineData("css", "[data-testid='login-submit']", true, true, true)]
    [InlineData("css", "#remember", true, true, true)]
    [InlineData("css", "button.btn-primary", true, true, true)]
    [InlineData("css", "#input-48213", false, true, true)]
    [InlineData("css", "[id=':r0:']", false, true, true)]
    [InlineData("css", "[id='widget-3f9a8c7d1e']", false, true, true)]
    [InlineData("css", "[data-testid='row-3f9a8c7d1e']", false, true, true)]
    [InlineData("css", "button.css-7lk2dd", false, true, true)]
    [InlineData("css", "div.Header_nav__x7Fk2", false, true, true)]
    [InlineData("css", "li:nth-child(2)", true, false, true)]
    [InlineData("css", "li:first-child", true, false, true)]
    [InlineData("css", "ul > li:last-of-type", true, false, true)]
    [InlineData("xpath", "(//li)[2]", true, false, true)]
    [InlineData("xpath", "//ul/li[1]", true, false, true)]
    [InlineData("xpath", "//li[last()]", true, false, true)]
    [InlineData("xpath", "//li[position()=2]", true, false, true)]
    [InlineData("css", "button.is-active", true, true, false)]
    [InlineData("css", "button.Mui-selected", true, true, false)]
    [InlineData("css", "a.nav-link.active", true, true, false)]
    [InlineData("css", "input[value='x']", true, true, false)]
    [InlineData("css", "input:checked", true, true, false)]
    [InlineData("css", "[aria-selected='true']", true, true, false)]
    [InlineData("css", "button[disabled]", true, true, false)]
    [InlineData("xpath", "//input[@checked]", true, true, false)]
    public void Evaluate_ReportsEachCheck(string kind, string value, bool nonVolatile, bool nonPositional, bool noState)
    {
        var checks = CandidateChecks.Evaluate(kind, value);

        Assert.Equal((nonVolatile, nonPositional, noState), (checks.NonVolatile, checks.NonPositional, checks.NoState));
    }

    [Theory]
    [InlineData("xpath", "//button[normalize-space()='Page [2]']")]
    [InlineData("css", "button[aria-label='Page [2]']")]
    [InlineData("css", "button[aria-label='Add 1.5 liters #2']")]
    [InlineData("css", "button[aria-label='Show :nth-child(2)']")]
    public void QuotedText_IsNotMistakenForSelectorSyntax(string kind, string value)
    {
        var checks = CandidateChecks.Evaluate(kind, value);

        Assert.True(checks.NonPositional && checks.NoState);
    }

    [Theory]
    [InlineData("xpath", "//button[normalize-space()='Order 12345']")]
    [InlineData("css", "button[aria-label='Order 12345']")]
    [InlineData("css", "input[placeholder='Item-2024']")]
    [InlineData("xpath", "//a[normalize-space()='Version 3.2.0 deadbeef12']")]
    public void FreeText_WithNumbers_IsData_NotAGeneratedToken(string kind, string value)
    {
        var checks = CandidateChecks.Evaluate(kind, value);

        Assert.True(checks.NonVolatile);
        Assert.True(checks.FreeTextHasDigits);
    }

    [Theory]
    [InlineData("css", "button[aria-label='Save css-1x2y3z']")]
    [InlineData("css", "input[placeholder='sc-bdVaJa']")]
    [InlineData("xpath", "//button[normalize-space()='Button_root__3xK9a']")]
    [InlineData("xpath", "//span[normalize-space()='_ngcontent-ng-c123456']")]
    [InlineData("css", "button[aria-label='data-v-7ba5bd90']")]
    [InlineData("xpath", "//label[normalize-space()=':r0:']")]
    public void FreeText_WithAGeneratedHash_IsVolatile(string kind, string value)
        => Assert.False(CandidateChecks.Evaluate(kind, value).NonVolatile);

    [Theory]
    [InlineData("css-1x2y3z", true)]
    [InlineData("sc-bdVaJa", true)]
    [InlineData("Header_nav__x7Fk2", true)]
    [InlineData("btn--a1b2c3d", true)]
    [InlineData("Button__root___3xK9a", true)]
    [InlineData("_ngcontent-ng-c123456", true)]
    [InlineData("data-v-7ba5bd90", true)]
    [InlineData(":r0:", true)]
    [InlineData("12345", false)]
    [InlineData("Item-2024", false)]
    [InlineData("row-1287", false)]
    [InlineData("ui-id-3", false)]
    [InlineData("deadbeef12", false)]
    [InlineData("Sign", false)]
    public void IsGeneratedHash_AppliesOnlyTheHashRules(string token, bool expected)
        => Assert.Equal(expected, VolatilityRules.IsGeneratedHash(token));

    [Theory]
    [InlineData("is-active", true)]
    [InlineData("has-error", true)]
    [InlineData("active", true)]
    [InlineData("selected", true)]
    [InlineData("nav-link-active", true)]
    [InlineData("Mui-focused", true)]
    [InlineData("Mui-selected", true)]
    [InlineData("open", true)]
    [InlineData("btn-primary", false)]
    [InlineData("nav-item", false)]
    [InlineData("MuiButton-root", false)]
    [InlineData("primary-action", false)]
    public void IsStateClass_RecognisesStateTokens(string token, bool expected)
        => Assert.Equal(expected, CandidateChecks.IsStateClass(token));
}

using Bellatrix.Execution.Snapshots.Desktop;
using Bellatrix.Execution.Snapshots.Locators;
using Xunit;

namespace Bellatrix.Cli.Tests;

public class DesktopCandidateChecksTests
{
    private static CandidateStaticChecks Check(string xpath) => DesktopCandidateChecks.Evaluate(LocatorKinds.XPath, xpath);

    [Theory]
    [InlineData("//*[@AutomationId='num7Button']")]
    [InlineData("//Button[@Name='Seven']")]
    [InlineData("//Edit[@ClassName='TextBox']")]
    [InlineData("//Pane[@AutomationId='NumberPad']//Button[@Name='Seven']")]
    [InlineData("//Pane[@AutomationId='NumberPad']//Edit")]
    public void TheLadderForms_PassEveryStaticCheck(string xpath)
        => Assert.Equal(new CandidateStaticChecks(true, true, true, false), Check(xpath));

    [Theory]
    [InlineData("//*[@AutomationId='0b9f3c1e-4a5b-4c6d-8e7f-1a2b3c4d5e6f']")]
    [InlineData("//*[@AutomationId='1048593']")]
    [InlineData("//Edit[@ClassName='WindowsForms10.EDIT.app.0.141b42a_r6_ad1']")]
    [InlineData("//Window[@ClassName=\"HwndWrapper[App.exe;;3f9a8c7d-1e2b-4c5d-9e8f-0a1b2c3d4e5f]\"]")]
    [InlineData("//Pane[@AutomationId='row_12871']//Button[@Name='Seven']")]
    [InlineData("//Button[@Name='css-1m3qz4e']")]
    public void AGeneratedValue_AnywhereInTheXPath_IsVolatile(string xpath)
        => Assert.False(Check(xpath).NonVolatile);

    [Theory]
    [InlineData("(//Button)[2]")]
    [InlineData("//Button[2]")]
    [InlineData("//Pane//Button[position()=3]")]
    [InlineData("//Pane//Button[last()]")]
    public void APositionalPiece_IsRejected(string xpath)
        => Assert.False(Check(xpath).NonPositional);

    [Theory]
    [InlineData("//Button[@IsEnabled='True']")]
    [InlineData("//CheckBox[@ToggleState='1']")]
    [InlineData("//Edit[@Value.Value='x']")]
    [InlineData("//Edit[@HasKeyboardFocus='True']")]
    [InlineData("//ListItem[@IsSelected='True']")]
    [InlineData("//ComboBox[@ExpandCollapseState='Expanded']")]
    public void AStateAttribute_IsRejected(string xpath)
        => Assert.False(Check(xpath).NoState);

    [Fact]
    public void ALabelThatLooksLikeSyntax_IsNotMistakenForIt()
    {
        var checks = Check("//Button[@Name='Page [2] of position() last()']");

        Assert.True(checks.NonPositional);
        Assert.True(checks.NoState);
        Assert.True(checks.NonVolatile);
    }

    [Fact]
    public void DigitsInAName_AreFlaggedAsPossiblyDynamic_ButDigitsInAnAutomationIdAreNot()
    {
        Assert.True(Check("//Text[@Name='Display is 0']").FreeTextHasDigits);
        Assert.False(Check("//*[@AutomationId='num7Button']").FreeTextHasDigits);
        Assert.False(Check("//Button[@Name='Seven']").FreeTextHasDigits);
    }

    [Fact]
    public void ANameIsFreeText_OnlyAHashLikeOneIsVolatile_ANumberOrAWordIsNot()
    {
        Assert.True(Check("//Text[@Name='Item-2024']").NonVolatile);
        Assert.True(Check("//Text[@Name='12345']").NonVolatile);
        Assert.False(Check("//Text[@Name='sc-bdVaJa']").NonVolatile);
    }

    [Fact]
    public void ALiteralThatIsNotAnAttributeComparison_IsStillCheckedAsFreeText()
        => Assert.False(Check("//Button[normalize-space()='css-1m3qz4e']").NonVolatile);
}

using Bellatrix.Execution.Snapshots.Lines;
using Xunit;

namespace Bellatrix.Cli.Tests;

public class VolatilityRulesTests
{
    public static readonly TheoryData<string, string> GeneratedIds = new()
    {
        { ":r0:", "react-useid" },
        { ":R1a2:", "react-useid" },
        { "radix-:r1:", "react-useid" },
        { "headlessui-menu-button-:r3:", "react-useid" },
        { "«r0»", "react-useid" },
        { "_r_3_", "react-useid" },
        { "input-48213", "numeric-suffix" },
        { "mui-12345", "numeric-suffix" },
        { "ember1234", "numeric-suffix" },
        { "ext_gen1002", "numeric-suffix" },
        { "42", "numeric-id" },
        { "ui-id-3", "jquery-ui-counter" },
        { "__BVID__12", "bootstrap-vue-counter" },
        { "widget-3f9a8c7d1e", "hex-suffix" },
        { "panel-3F9A8C7D1E", "hex-suffix" },
        { "a1b2c3d4", "hex-suffix" },
        { "item-12345678", "hex-suffix" },
        { "0b9f3c1e-4a5b-4c6d-8e7f-1a2b3c4d5e6f", "hex-suffix" },
        { "data-v-7ba5bd90", "vue-scoped" },
        { "_ngcontent-ng-c1801260310", "angular-scope" },
        { "css-1m3qz4e", "emotion" },
    };

    public static readonly TheoryData<string, string> GeneratedClasses = new()
    {
        { "css-1m3qz4e", "emotion" },
        { "css-0", "emotion" },
        { "css-8atqhb", "emotion" },
        { "css-1x2y3z-Button", "emotion" },
        { "sc-bdVaJa", "styled-components" },
        { "sc-1a2b3c", "styled-components" },
        { "jsx-1234567890", "styled-jsx" },
        { "Button_root__3xK9a", "css-module" },
        { "Header_navigationItemLarge__x7Fk2", "css-module" },
        { "styles_card__1a2B3", "css-module" },
        { "Button__root___3xK9a", "css-module-legacy" },
        { "Menu__itemWithAVeryLongName___Zq4t9", "css-module-legacy" },
        { "btn--a1b2c3d", "css-module-dashes" },
        { "Layout-module--container--1a2B3", "css-module-dashes" },
        { "_ngcontent-ng-c1801260310", "angular-scope" },
        { "_nghost-ng-c2927611833", "angular-scope" },
        { "ng-tns-c27-1", "angular-animation-state" },
        { "data-v-7ba5bd90", "vue-scoped" },
        { "item-3f9a8c7d1e", "hex-suffix" },
        { "page-item-3342", "numeric-suffix" },
        { "row-1287", "numeric-suffix" },
        { "item_20240", "numeric-suffix" },
        { "post-1234", "numeric-suffix" },
    };

    // Hand-written names that must survive as ids and as classes.
    public static readonly TheoryData<string> HandWritten = new()
    {
        "btn-primary", "nav-item", "is-active", "container", "login-form", "main-content", "icon-btn",
        "primary-action", "MuiButton-root", "Mui-disabled", "mat-mdc-button", "todo-list", "css-grid", "sc-header",
        "Header_nav", "card_title__text", "block_mod__element", "btn--primary", "card--size2", "nav__item--active",
        "col-md-12", "grid-cols-12", "deadbeef", "nav-products",
    };

    // Utility classes with numbers: fine as classes (the counter rule is for ids only).
    public static readonly TheoryData<string> HandWrittenClasses = new()
    {
        "bg-blue-500", "hover:bg-red-500", "w-1/2", "ember1234", "mt-100", "h1-title", "col-12", "grid-2", "w-100",
        "h-100", "duration-300", "z-50", "page-item-17", "row-128",
    };

    // Hand-written ids that happen to look like a counter or a number but are short enough to be real names.
    public static readonly TheoryData<string> HandWrittenIds = new()
    {
        "root", "app", "__next", "shell-menu", "remember", "section-1", "product-28", "step2", "react-select-2-input",
    };

    [Theory]
    [MemberData(nameof(GeneratedIds))]
    public void GeneratedId_IsDetected_ByTheNamedRule(string id, string rule)
    {
        Assert.True(VolatilityRules.IsGeneratedId(id), id);
        Assert.Equal(rule, VolatilityRules.MatchingRule(id, TokenKind.Id));
    }

    [Theory]
    [MemberData(nameof(GeneratedClasses))]
    public void GeneratedClass_IsDetected_ByTheNamedRule(string token, string rule)
    {
        Assert.True(VolatilityRules.IsGeneratedClass(token), token);
        Assert.Equal(rule, VolatilityRules.MatchingRule(token, TokenKind.Class));
    }

    [Theory]
    [MemberData(nameof(HandWritten))]
    public void HandWrittenName_Survives_AsIdAndAsClass(string token)
    {
        Assert.False(VolatilityRules.IsGeneratedId(token), "id: " + token);
        Assert.False(VolatilityRules.IsGeneratedClass(token), "class: " + token);
    }

    [Theory]
    [MemberData(nameof(HandWrittenClasses))]
    public void HandWrittenClass_Survives(string token) => Assert.False(VolatilityRules.IsGeneratedClass(token), token);

    [Theory]
    [MemberData(nameof(HandWrittenIds))]
    public void HandWrittenId_Survives(string id) => Assert.False(VolatilityRules.IsGeneratedId(id), id);

    [Theory]
    [InlineData(":r0:")]
    [InlineData("42")]
    [InlineData("ui-id-3")]
    [InlineData("__BVID__12")]
    public void IdOnlyRules_DoNotApplyToClassTokens(string token)
        => Assert.False(VolatilityRules.IsGeneratedClass(token), token);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyToken_IsNeverGenerated(string? token)
    {
        Assert.False(VolatilityRules.IsGeneratedId(token));
        Assert.False(VolatilityRules.IsGeneratedClass(token));
    }

    [Fact]
    public void EveryRule_IsExercisedByAPositiveCase()
    {
        var covered = GeneratedIds.Select(d => (string)d[1]!).Concat(GeneratedClasses.Select(d => (string)d[1]!)).ToHashSet();

        Assert.Equal(VolatilityRules.RuleNames.Count, VolatilityRules.RuleNames.Distinct().Count());
        Assert.All(VolatilityRules.RuleNames, name => Assert.Contains(name, covered));
    }
}

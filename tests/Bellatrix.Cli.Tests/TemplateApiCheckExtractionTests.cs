using Bellatrix.TemplateApiCheck;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>Which names of a template snippet are checked, which are exempt, which regions are skipped.</summary>
public class TemplateApiCheckExtractionTests
{
    private static readonly Rules Embedded = Rules.LoadEmbedded();

    private static List<Reference> Extract(string language, string code)
        => ReferenceExtractor.For(language, Embedded.Languages[language])
            .Extract(CodeText.Strip(code, false), CodeText.Strip(code, true), 1).ToList();

    private static string Names(IEnumerable<Reference> refs, RefShape shape)
        => string.Join(",", refs.Where(r => r.Shape == shape).Select(r => r.Name).Distinct().OrderBy(n => n, StringComparer.Ordinal));

    [Fact]
    public void CSharp_AssertFamily_IsCheckedInTheApiDomainOnly()
    {
        var rules = Embedded.Languages["csharp"];
        Assert.True(rules.IsFamily("AssertStatusCode", "api"));
        Assert.False(rules.IsFamily("AssertStatusCode", "web"));
        Assert.False(rules.IsFamily("AssertStatusCode"));
        Assert.True(rules.IsFamily("ValidateTextIs", "api")); // the language-wide families apply everywhere
    }

    [Fact]
    public void CSharp_ExtractsTheCheckedShapes_AndIgnoresTheRest()
    {
        var refs = Extract("csharp", """
            using Bellatrix.Web;
            using NUnit.Framework;
            using Bellatrix.Web.Contracts;

            [Browser(BrowserType.Chrome, Lifecycle.RestartEveryTime)]
            [TestFixture, Category("x")]
            public class LoginTests : WebTest
            {
                public TextField Email => App.Components.CreateById<TextField>("email");
                public void Run() { Email.ToBeVisible().ToBeClickable().WaitToBe(); Email.ValidateTextIs("a"); var s = "CreateByFake<Nope>(1)"; }
            }
            // CreateByGhost<Ghost>(1) in a comment is ignored
            """);

        Assert.Equal("Bellatrix.Web,Bellatrix.Web.Contracts", Names(refs, RefShape.Namespace));
        Assert.Equal("TextField", Names(refs, RefShape.TypeArgument));
        Assert.Equal("Browser,Category,TestFixture", Names(refs, RefShape.Attribute));
        Assert.Equal("WebTest", Names(refs, RefShape.BaseType));
        Assert.Equal("CreateById,ToBeClickable,ToBeVisible,ValidateTextIs,WaitToBe", Names(refs, RefShape.MemberFamily));
        Assert.Equal("Components", Names(refs, RefShape.AppMember));
        Assert.Contains(refs, r => r is { Shape: RefShape.TypeMember, Qualifier: "Lifecycle", Name: "RestartEveryTime" });
        Assert.DoesNotContain(refs, r => r.Name is "Nope" or "Ghost" or "CreateByFake");
    }

    [Fact]
    public void CSharp_TypeParameters_AreNotTypeArguments_AndPlaceholdersAreNeutralised()
    {
        var refs = Extract("csharp", "var x = App.Components.CreateByCss<T>(\"a\"); var y = App.Components.CreateByCss<TComponent>(\"b\");");
        Assert.Empty(refs.Where(r => r.Shape == RefShape.TypeArgument));
        Assert.Equal("CreateByCss", Names(refs, RefShape.MemberFamily));
        Assert.Equal("using Placeholder.Pages;", TemplateDocument.NeutralisePlaceholders("using {project.rootNamespace}.Pages;"));
    }

    [Fact]
    public void Java_ExtractsImports_ClassLiteralsOfComponentFactories_Annotations_AndAppMembers()
    {
        var refs = Extract("java", """
            import solutions.bellatrix.web.components.Button;
            import static solutions.bellatrix.web.infrastructure.Lifecycle.RESTART_EVERY_TIME;
            import solutions.bellatrix.web.pages.*;
            import org.junit.jupiter.api.Test;

            @ExecutionBrowser(lifecycle = Lifecycle.RESTART_EVERY_TIME)
            public class LoginTests extends WebTest implements Marker {
                @Test
                void run() {
                    app().create().byCss(Button.class, "a").validateTextIs("x");
                    app().createPage(LoginPage.class).open();
                    byId(T.class, "x");
                }
            }
            """);

        Assert.Equal(
            "solutions.bellatrix.web.components.Button,solutions.bellatrix.web.infrastructure.Lifecycle.RESTART_EVERY_TIME,solutions.bellatrix.web.pages",
            Names(refs, RefShape.JavaImport));
        Assert.Contains(refs, r => r is { Shape: RefShape.JavaImport, Qualifier: "static" });
        Assert.Contains(refs, r => r is { Shape: RefShape.JavaImport, Qualifier: "wildcard" });
        Assert.Equal("Button", Names(refs, RefShape.TypeArgument)); // LoginPage is a page, T a type parameter
        Assert.Equal("ExecutionBrowser,Test", Names(refs, RefShape.Attribute));
        Assert.Equal("Marker,WebTest", Names(refs, RefShape.BaseType));
        Assert.Equal("byCss,byId,validateTextIs", Names(refs, RefShape.MemberFamily));
        Assert.Equal("create,createPage", Names(refs, RefShape.AppMember));
    }

    [Fact]
    public void TypeScript_ExtractsModuleSpecifiers_ImportedNames_Create_Decorators_AndApp()
    {
        var refs = Extract("typescript", """
            import { Test, TestClass } from '@bellatrix/web/test';
            import type { Method as M } from '@bellatrix/core/types';
            import { expect } from 'chai';
            import { Foo, ... } from '@bellatrix/web/pages';

            @TestClass()
            export class LoginTests extends WebTest {
                @Test()
                async run() {
                    await this.app.create(Button).byCss('a').toBeVisible().waitToBe();
                    await this.app.goTo(LoginPage);
                    const root = await this.create(Div).byCss('h').getShadowRoot();
                }
            }
            """);

        Assert.Equal("@bellatrix/core/types,@bellatrix/web/pages,@bellatrix/web/test", Names(refs, RefShape.ModuleSpecifier));
        Assert.Equal("Foo,Method,Test,TestClass", Names(refs, RefShape.ImportedName));
        Assert.Equal("Button,Div", Names(refs, RefShape.TypeArgument));
        Assert.Equal("Test,TestClass", Names(refs, RefShape.Attribute));
        Assert.Equal("WebTest", Names(refs, RefShape.BaseType));
        Assert.Equal("byCss,getShadowRoot,toBeVisible,waitToBe", Names(refs, RefShape.MemberFamily));
        Assert.Equal("create,goTo", Names(refs, RefShape.AppMember));
    }

    [Fact]
    public void Document_SkipsNegativeExamples_AndCountsThem()
    {
        const string markdown = """
            # Locators

            | WRONG | CORRECT |
            |-------|---------|
            | «CreateByXPath<T>()» | «CreateByXpath<T>()» |

            There is **no** «App.Wait» in web.
            There is no
            «App.Assert» either.
            Use «App.Components» instead.

            ~~~csharp
            // WRONG
            App.Components.CreateByGhost<T>();
            App.Components.CreateByGhost2<T>();

            // CORRECT
            App.Components.CreateById<T>("x");
            App.Components.CreateByCss<T>("x"); // NEVER do this
            ~~~

            ## Methods that do NOT exist

            «Ghost.Method»

            ## Next section

            «Kept.Span»
            """;

        var doc = TemplateDocument.Parse(markdown.Replace('«', '\x60').Replace('»', '\x60'), Embedded.Negative);

        Assert.Equal(new[] { "CreateByXpath<T>()", "App.Components", "Kept.Span" }, doc.Spans.Select(s => s.Text).ToArray());
        var block = Assert.Single(doc.Blocks);
        Assert.Equal(new[] { true, true, true, false, false, false, true }, block.SkipLine);
        Assert.False(block.Skipped);
        Assert.Equal(6, doc.SkippedRegions); // wrong column, two prose negatives, heading section, two code runs
    }
}

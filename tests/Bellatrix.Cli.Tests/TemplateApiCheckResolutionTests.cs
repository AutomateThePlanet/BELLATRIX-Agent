using Bellatrix.TemplateApiCheck;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>End to end on tiny in-memory frameworks and template folders: what is reported, excepted, scoped by domain.</summary>
public class TemplateApiCheckResolutionTests : IDisposable
{
    private readonly string _templates = Path.Combine(Path.GetTempPath(), "bx-tac-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_templates))
        {
            Directory.Delete(_templates, recursive: true);
        }
    }

    private void Template(string relative, string markdown)
    {
        var path = Path.Combine(_templates, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, markdown);
    }

    private static readonly Dictionary<string, string> CSharpFramework = new()
    {
        ["src/Bellatrix.Core/Core.cs"] = "namespace Bellatrix; public class Waiter { public void WaitToBe() { } }",
        ["src/Bellatrix.Web/Web.cs"] = """
            namespace Bellatrix.Web;
            public class App { public object Components { get; } public object Browser { get; } }
            public class Button { public void Click() { } }
            public static class Ext { public static void CreateById<T>(this object s, string id) { } }
            public enum Lifecycle { A }
            public class BrowserAttribute { }
            """,
        ["src/Bellatrix.Desktop/Desk.cs"] = """
            namespace Bellatrix.Desktop;
            public class Window { }
            public static class DExt { public static void CreateByAutomationId<T>(this object s, string id) { } }
            """,
    };

    private CheckResult Run(string language, Dictionary<string, string> framework, List<ExceptionEntry>? exceptions = null)
        => Checker.Run(new CheckOptions
        {
            TemplatesDir = _templates,
            Rules = Rules.LoadEmbedded(),
            Pins = new Dictionary<string, PinEntry> { [language] = new PinEntry("https://github.com/AutomateThePlanet/BELLATRIX", "1.0.0.0", null) },
            Sources = new Dictionary<string, IFrameworkSource> { [language] = new MemorySource(framework, new string('a', 40)) },
            Exceptions = exceptions ?? new List<ExceptionEntry>(),
            Languages = new[] { language },
        });

    private const string WebTemplate = """
        ~~~csharp
        using Bellatrix.Web;
        using Bellatrix.Nope;

        [Browser(Lifecycle.A)]
        class MyTests : Page
        {
            void Run()
            {
                var a = App.Components.CreateById<Button>("x");
                var b = App.Components.CreateById<Ghost>("x");
                var c = App.Components.CreateByAutomationId<Button>("x");
                var d = App.Missing.Foo();
                var e = Lifecycle.Z;
                a.Click(); WaitToBe();
            }
        }
        ~~~
        """;

    [Fact]
    public void CSharp_ReportsEveryMissingShape_WithItsLine_AndNothingElse()
    {
        Template("lang/csharp/web/a.md", WebTemplate);

        var result = Run("csharp", CSharpFramework);

        var file = Assert.Single(result.Files);
        Assert.Equal("lang/csharp/web/a.md", file.File);
        Assert.Equal(
            string.Join("\n", new[]
            {
                "namespace:Bellatrix.Nope@3",
                "base-type:Page@6",
                "type-argument:Ghost@11",
                "member-family:CreateByAutomationId@12",
                "app-member:Missing@13",
                "type-member:Lifecycle.Z@14",
            }),
            string.Join("\n", file.Missing.Select(m => $"{m.Shape}:{m.Name}@{m.Line}")));
        Assert.Equal(1, Checker.ExitCodeFor(result));
    }

    [Fact]
    public void CSharp_ExceptionsMoveANameToExcepted_AndAnUnusedExceptionIsStale()
    {
        Template("lang/csharp/web/a.md", WebTemplate);
        var exceptions = new List<ExceptionEntry>
        {
            new("csharp", "lang/csharp/web/a.md", "Ghost", "illustrative component"),
            new("csharp", "*", "NoSuchName", "matches nothing"),
        };

        var result = Run("csharp", CSharpFramework, exceptions);

        var file = Assert.Single(result.Files);
        Assert.Equal("Ghost", Assert.Single(file.Excepted).Name);
        Assert.DoesNotContain(file.Missing, m => m.Name == "Ghost");
        Assert.Equal("NoSuchName", Assert.Single(result.StaleExceptions).Name);
        Assert.Equal(1, Checker.ExitCodeFor(result));
    }

    [Fact]
    public void Domains_AreScoped_ADesktopOnlyNameIsMissingInAWebTemplateButFineInADesktopOne()
    {
        Template("lang/csharp/web/a.md", "~~~csharp\nvar c = App.Components.CreateByAutomationId<Button>(\"x\");\n~~~\n");
        Template("lang/csharp/desktop/b.md", "~~~csharp\nvar c = App.Components.CreateByAutomationId<Window>(\"x\");\n~~~\n");

        var result = Run("csharp", CSharpFramework);

        var web = result.Files.Single(f => f.Domain == "web");
        Assert.Equal("CreateByAutomationId", Assert.Single(web.Missing).Name);
        Assert.DoesNotContain(result.Files, f => f.Domain == "desktop" && f.Missing.Count > 0);
    }

    [Fact]
    public void ExemptNames_UserDeclaredInTheTemplates_AndThirdParty_AreNotReported()
    {
        Template("lang/csharp/web/a.md", """
            ~~~csharp
            using NUnit.Framework;
            [TestFixture]
            public class MyPage : Page { public Button Go => App.Components.CreateById<MyWidget>("x"); }
            public class MyWidget : Button { }
            ~~~
            """);
        Template("lang/csharp/web/b.md", "A page object ~~~ never mind.\n~~~csharp\nclass X : MyPage { void M() { CreateByThing<T>(); } }\n~~~\n");

        var result = Run("csharp", CSharpFramework);

        // Page is neither declared nor framework; everything else is user code or NUnit; CreateByThing is not declared anywhere
        var names = result.Files.SelectMany(f => f.Missing.Select(m => m.Name)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "CreateByThing", "Page" }, names);
    }

    [Fact]
    public void TypeScript_ChecksModuleSpecifiers_AndImportedNames()
    {
        var framework = new Dictionary<string, string>
        {
            ["@bellatrix/web/package.json"] = """{ "name": "@bellatrix/web", "exports": { "./test": "./src/test/index.ts" } }""",
            ["@bellatrix/web/src/test/index.ts"] = "export function Test() {}\nexport class WebTest {}",
            ["@bellatrix/core/package.json"] = """{ "name": "@bellatrix/core", "exports": {} }""",
        };
        Template("lang/typescript/web/a.md", """
            ~~~ts
            import { Test, Gone } from '@bellatrix/web/test';
            import { X } from '@bellatrix/web/nothing';
            ~~~
            """);

        var result = Run("typescript", framework);

        var file = Assert.Single(result.Files);
        Assert.Equal(
            new[] { "imported-name:Gone (from @bellatrix/web/test)", "module:@bellatrix/web/nothing" },
            file.Missing.Select(m => $"{m.Shape}:{m.Name}").OrderBy(s => s, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Report_IsDeterministic_HasNoMachinePaths_AndNamesEveryMissingName()
    {
        Template("lang/csharp/web/a.md", WebTemplate);
        var first = Report.ToJson(Run("csharp", CSharpFramework));
        var second = Report.ToJson(Run("csharp", CSharpFramework));

        Assert.Equal(first, second);
        Assert.Contains("\"resolvedSha\": \"" + new string('a', 40) + "\"", first);
        Assert.Contains("\"file\": \"lang/csharp/web/a.md\"", first);
        Assert.DoesNotContain(_templates, first);
        Assert.DoesNotContain(":\\", first);

        var markdown = Report.ToMarkdown(Run("csharp", CSharpFramework));
        foreach (var name in new[] { "Bellatrix.Nope", "Ghost", "CreateByAutomationId", "Lifecycle.Z" })
        {
            Assert.Contains(name, markdown);
        }

        Assert.Contains("lang/csharp/web/a.md", markdown);
    }

    [Fact]
    public void CleanTemplates_ExitZero()
    {
        Template("lang/csharp/web/a.md", "~~~csharp\nvar a = App.Components.CreateById<Button>(\"x\");\n~~~\n");

        var result = Run("csharp", CSharpFramework);

        Assert.Equal(0, result.Missing);
        Assert.Equal(0, Checker.ExitCodeFor(result));
    }
}

using Bellatrix.TemplateApiCheck;
using Xunit;

namespace Bellatrix.Cli.Tests;

/// <summary>The framework index builders (C# Roslyn, Java and TypeScript scanners) on small inline sources.</summary>
public class TemplateApiCheckIndexTests
{
    [Fact]
    public void CSharp_IndexesPublicAndProtectedNames_AndSkipsInternalAndExplicitInterfaceMembers()
    {
        var index = CSharpIndexer.Build(new Dictionary<string, string>
        {
            ["a.cs"] = """
                namespace Acme.Web.Components;

                public enum Lifecycle { RestartEveryTime, ReuseIfStarted }

                public class BrowserAttribute : System.Attribute { }

                public partial class Button : Component, IClickable
                {
                    public void Click() { }
                    protected void Hook() { }
                    internal void Hidden() { }
                    private void Secret() { }
                    public string Text { get; set; }
                    public const string Name = "x";
                    void IClickable.Explicit() { }
                    public class Nested { public void Inner() { } }
                }

                public partial class Button { public void Hover() { } }

                internal class NotApi { public void Nope() { } }

                public static class ButtonExtensions
                {
                    public static T ToBeVisible<T>(this T component) => component;
                }
                """,
        });

        Assert.Contains("Acme.Web.Components", index.Namespaces);
        Assert.Contains("Acme.Web", index.Namespaces);
        Assert.Contains("Acme.Web.Components.Button", index.FullTypeNames);
        Assert.True(index.IsEnum("Lifecycle"));
        Assert.True(index.TypeHasMember("Lifecycle", "RestartEveryTime"));
        Assert.False(index.TypeHasMember("Lifecycle", "Missing"));
        Assert.True(index.HasType("BrowserAttribute"));
        foreach (var name in new[] { "Click", "Hook", "Text", "Name", "Hover", "Inner", "ToBeVisible" })
        {
            Assert.Contains(name, index.Members);
        }

        foreach (var name in new[] { "Hidden", "Secret", "Explicit", "Nope" })
        {
            Assert.DoesNotContain(name, index.Members);
        }

        Assert.False(index.HasType("NotApi"));
        Assert.Contains("ToBeVisible", index.ExtensionMembers);
        Assert.Contains("Component", index.Types["Button"][0].Bases);
    }

    [Fact]
    public void Java_IndexesInterfaceDefaultMethods_EnumConstants_NestedTypes_AndLombokAccessors()
    {
        var index = JavaIndexer.Build(new Dictionary<string, string>
        {
            ["Visible.java"] = """
                package acme.web.contracts;

                public interface Visible {
                    default void validateIsVisible() { }
                    static Visible of() { return null; }
                    void toBeVisible();
                }
                """,
            ["Button.java"] = """
                package acme.web;

                import lombok.Getter;
                import lombok.Setter;

                /** javadoc with public void ghost() inside */
                @Getter
                public class Button extends WebComponent implements Visible {
                    private String label;
                    @Setter private int size;
                    public static final String DEFAULT = "x";
                    private void secret() { }
                    protected void hook() { }
                    public <T extends Button> T cast(Class<T> type) { return null; }
                    String packagePrivate() { return ""; }
                    public enum Lifecycle { RESTART_EVERY_TIME, REUSE_IF_STARTED(1), ;
                        public void helper() { } }
                }
                """,
        });

        Assert.Contains("acme.web", index.Namespaces);
        Assert.Contains("acme.web.Button", index.FullTypeNames);
        Assert.Contains("acme.web.Button.Lifecycle", index.FullTypeNames);
        Assert.True(index.TypeHasMember("Visible", "validateIsVisible"));
        Assert.True(index.TypeHasMember("Visible", "toBeVisible"));
        Assert.True(index.TypeHasMember("Button", "cast"));
        Assert.True(index.TypeHasMember("Button", "hook"));
        Assert.True(index.TypeHasMember("Button", "DEFAULT"));
        Assert.True(index.TypeHasMember("Lifecycle", "RESTART_EVERY_TIME"));
        Assert.True(index.TypeHasMember("Lifecycle", "REUSE_IF_STARTED"));
        Assert.True(index.TypeHasMember("Button", "getLabel"), "Lombok @Getter on the class");
        Assert.True(index.TypeHasMember("Button", "setSize"), "Lombok @Setter on the field");
        Assert.False(index.TypeHasMember("Button", "setLabel"));
        Assert.DoesNotContain("secret", index.Members);
        Assert.DoesNotContain("packagePrivate", index.Members);
        Assert.DoesNotContain("ghost", index.Members);
        Assert.Equal(new[] { "WebComponent", "Visible" }, index.Types["Button"][0].Bases);
    }

    [Fact]
    public void TypeScript_IndexesExports_ClassMembers_NamespaceFunctions_AndResolvesPackageModules()
    {
        var files = new Dictionary<string, string>
        {
            ["@acme/core/package.json"] = """{ "name": "@acme/core", "exports": { "./assertions": "./src/assertions/index.ts", "./types": "./src/types/index.ts" } }""",
            ["@acme/core/src/assertions/index.ts"] = "export * from './Assertions';\nexport { helper } from './helper';",
            ["@acme/core/src/assertions/Assertions.ts"] = """
                export namespace Assert {
                    export function areEqual(a: unknown, b: unknown): void {}
                    export async function multiple(...x: Function[]): Promise<void> {}
                }
                """,
            ["@acme/core/src/assertions/helper.ts"] = "export const helper = 1;",
            ["@acme/core/src/types/index.ts"] = "export type * from './config';",
            ["@acme/core/src/types/config.ts"] = "export type Settings = {};\nexport interface Other {}",
            ["@acme/web/package.json"] = """{ "name": "@acme/web", "exports": { "./components": "./src/components/index.ts" } }""",
            ["@acme/web/src/components/index.ts"] = """
                function Category() {}
                export { Category };
                export enum Lifecycle { Restart, Reuse }
                export class Button extends WebComponent {
                    private hidden(): void {}
                    #secret = 1;
                    static get(): number { return 1; }
                    async click(): Promise<void> {}
                    get text(): string { return ''; }
                    public readonly label = 'x';
                    constructor() { super(); }
                }
                """,
        };
        var scoped = files.Where(f => f.Key.EndsWith(".ts", StringComparison.Ordinal)).ToDictionary(f => f.Key, f => f.Value);
        var index = TypeScriptIndexer.Build(files, scoped);

        Assert.True(index.TypeHasMember("Assert", "areEqual"));
        Assert.True(index.TypeHasMember("Assert", "multiple"));
        Assert.True(index.TypeHasMember("Lifecycle", "Restart"));
        Assert.True(index.IsEnum("Lifecycle"));
        Assert.Contains("Category", index.Values);
        Assert.Equal(new[] { "click", "text", "label", "get" }.OrderBy(x => x), index.Types["Button"][0].Members.OrderBy(x => x));
        Assert.Equal(new[] { "WebComponent" }, index.Types["Button"][0].Bases);

        var modules = index.Modules!;
        Assert.Contains("Assert", modules.Resolve("@acme/core/assertions")!.Names);
        Assert.Contains("helper", modules.Resolve("@acme/core/assertions")!.Names);
        Assert.Contains("Settings", modules.Resolve("@acme/core/types")!.Names);
        Assert.Contains("Category", modules.Resolve("@acme/web/components")!.Names);
        Assert.Null(modules.Resolve("@acme/web/missing"));
        Assert.Null(modules.Resolve("@other/pkg"));
    }
}

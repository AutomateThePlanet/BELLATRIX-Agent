using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Bellatrix.TemplateApiCheck;

/// <summary>Public/protected API names of C# sources, from Roslyn syntax trees (no compilation).</summary>
public static class CSharpIndexer
{
    public static ApiIndex Build(IEnumerable<KeyValuePair<string, string>> files)
    {
        var index = new ApiIndex();
        foreach (var (_, text) in files)
        {
            var root = CSharpSyntaxTree.ParseText(text).GetRoot();
            if (root is CompilationUnitSyntax unit)
            {
                VisitMembers(index, unit.Members, string.Empty, null, true);
            }
        }

        return index;
    }

    private static void VisitMembers(ApiIndex index, SyntaxList<MemberDeclarationSyntax> members, string ns, ApiType? parent, bool parentVisible)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax nsDecl:
                    var name = nsDecl.Name.ToString();
                    var full = ns.Length == 0 ? name : ns + "." + name;
                    index.AddNamespace(full);
                    VisitMembers(index, nsDecl.Members, full, null, true);
                    break;

                case BaseTypeDeclarationSyntax typeDecl:
                    VisitType(index, typeDecl, ns, parent, parentVisible);
                    break;

                case DelegateDeclarationSyntax del when parent is null && IsVisible(del.Modifiers, false):
                    index.AddType(new ApiType(del.Identifier.Text, ns, ApiTypeKind.Delegate));
                    break;
            }
        }
    }

    private static void VisitType(ApiIndex index, BaseTypeDeclarationSyntax decl, string ns, ApiType? parent, bool parentVisible)
    {
        var inInterface = parent?.Kind == ApiTypeKind.Interface;
        var visible = parentVisible && (parent is null ? HasModifier(decl.Modifiers, "public") : IsVisible(decl.Modifiers, inInterface));
        var kind = decl switch
        {
            InterfaceDeclarationSyntax => ApiTypeKind.Interface,
            EnumDeclarationSyntax => ApiTypeKind.Enum,
            StructDeclarationSyntax => ApiTypeKind.Struct,
            RecordDeclarationSyntax => ApiTypeKind.Record,
            _ => ApiTypeKind.Class,
        };
        var type = new ApiType(decl.Identifier.Text, parent is null ? ns : parent.FullName, kind);
        if (decl.BaseList is not null)
        {
            foreach (var b in decl.BaseList.Types)
            {
                type.Bases.Add(SimpleName(b.Type.ToString()));
            }
        }

        if (decl is EnumDeclarationSyntax enumDecl)
        {
            foreach (var m in enumDecl.Members)
            {
                type.Members.Add(m.Identifier.Text);
            }
        }
        else if (decl is TypeDeclarationSyntax typeDecl)
        {
            if (decl is RecordDeclarationSyntax { ParameterList: { } parameters })
            {
                foreach (var p in parameters.Parameters)
                {
                    type.Members.Add(p.Identifier.Text);
                }
            }

            foreach (var m in typeDecl.Members)
            {
                AddMember(index, type, m, kind == ApiTypeKind.Interface, visible);
            }
        }

        if (visible)
        {
            index.AddNamespace(type.Namespace);
            index.AddType(type);
        }
    }

    private static void AddMember(ApiIndex index, ApiType owner, MemberDeclarationSyntax member, bool inInterface, bool ownerVisible)
    {
        switch (member)
        {
            case BaseTypeDeclarationSyntax nested:
                VisitType(index, nested, owner.Namespace, owner, ownerVisible);
                return;
            case MethodDeclarationSyntax m when m.ExplicitInterfaceSpecifier is null && IsVisible(m.Modifiers, inInterface):
                owner.Members.Add(m.Identifier.Text);
                if (m.ParameterList.Parameters.FirstOrDefault()?.Modifiers.Any(t => t.IsKind(SyntaxKind.ThisKeyword)) == true)
                {
                    index.ExtensionMembers.Add(m.Identifier.Text);
                }

                break;
            case PropertyDeclarationSyntax p when p.ExplicitInterfaceSpecifier is null && IsVisible(p.Modifiers, inInterface):
                owner.Members.Add(p.Identifier.Text);
                break;
            case FieldDeclarationSyntax f when IsVisible(f.Modifiers, inInterface):
                foreach (var v in f.Declaration.Variables)
                {
                    owner.Members.Add(v.Identifier.Text);
                }

                break;
            case EventFieldDeclarationSyntax e when IsVisible(e.Modifiers, inInterface):
                foreach (var v in e.Declaration.Variables)
                {
                    owner.Members.Add(v.Identifier.Text);
                }

                break;
            case EventDeclarationSyntax ev when ev.ExplicitInterfaceSpecifier is null && IsVisible(ev.Modifiers, inInterface):
                owner.Members.Add(ev.Identifier.Text);
                break;
        }
    }

    private static bool HasModifier(SyntaxTokenList modifiers, string keyword) => modifiers.Any(t => t.Text == keyword);

    /// <summary>public or protected (also protected internal); interface members are public unless private.</summary>
    private static bool IsVisible(SyntaxTokenList modifiers, bool inInterface)
        => inInterface ? !HasModifier(modifiers, "private") : HasModifier(modifiers, "public") || HasModifier(modifiers, "protected");

    private static string SimpleName(string typeText)
    {
        var generic = typeText.IndexOf('<');
        var text = generic >= 0 ? typeText[..generic] : typeText;
        var dot = text.LastIndexOf('.');
        return (dot >= 0 ? text[(dot + 1)..] : text).Trim();
    }
}

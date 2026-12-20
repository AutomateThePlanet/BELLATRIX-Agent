namespace Bellatrix.TemplateApiCheck;

public enum ApiTypeKind { Class, Interface, Enum, Struct, Record, Delegate, Annotation }

/// <summary>One public (or protected) type of a framework.</summary>
public sealed class ApiType
{
    public ApiType(string name, string ns, ApiTypeKind kind)
    {
        Name = name;
        Namespace = ns;
        Kind = kind;
    }

    public string Name { get; }

    public string Namespace { get; }

    public ApiTypeKind Kind { get; }

    public HashSet<string> Members { get; } = new(StringComparer.Ordinal);

    /// <summary>Simple names of the base class and implemented interfaces.</summary>
    public List<string> Bases { get; } = new();

    public string FullName => Namespace.Length == 0 ? Name : Namespace + "." + Name;
}

/// <summary>
/// Names of one framework (one domain of it): namespaces/packages, types with their members, and the union of all
/// member names. Name level only: no overloads, no signatures, no receiver types.
/// </summary>
public sealed class ApiIndex
{
    public HashSet<string> Namespaces { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, List<ApiType>> Types { get; } = new(StringComparer.Ordinal);

    public HashSet<string> FullTypeNames { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Members { get; } = new(StringComparer.Ordinal);

    /// <summary>C#: extension methods (callable on a type that does not declare them).</summary>
    public HashSet<string> ExtensionMembers { get; } = new(StringComparer.Ordinal);

    /// <summary>TypeScript: exported functions and constants (decorators, helpers); they are values, not types.</summary>
    public HashSet<string> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>TypeScript: resolves a module specifier such as <c>@bellatrix/web/components</c>.</summary>
    public TsModuleResolver? Modules { get; set; }

    public void AddNamespace(string ns)
    {
        // every prefix is a namespace too (Bellatrix.Web.Components => Bellatrix, Bellatrix.Web, ...)
        var parts = ns.Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i <= parts.Length; i++)
        {
            Namespaces.Add(string.Join('.', parts.Take(i)));
        }
    }

    public void AddType(ApiType type)
    {
        if (!Types.TryGetValue(type.Name, out var list))
        {
            Types[type.Name] = list = new List<ApiType>();
        }

        list.Add(type);
        FullTypeNames.Add(type.FullName);
        foreach (var member in type.Members)
        {
            Members.Add(member);
        }
    }

    public void AddMember(string name) => Members.Add(name);

    public void Merge(ApiIndex other)
    {
        Namespaces.UnionWith(other.Namespaces);
        FullTypeNames.UnionWith(other.FullTypeNames);
        Members.UnionWith(other.Members);
        ExtensionMembers.UnionWith(other.ExtensionMembers);
        Values.UnionWith(other.Values);
        foreach (var (name, list) in other.Types)
        {
            if (!Types.TryGetValue(name, out var mine))
            {
                Types[name] = mine = new List<ApiType>();
            }

            mine.AddRange(list);
        }

        Modules ??= other.Modules;
    }

    public bool HasType(string simpleName) => Types.ContainsKey(simpleName);

    public bool HasTypeOrValue(string simpleName) => Types.ContainsKey(simpleName) || Values.Contains(simpleName);

    /// <summary>The members of a type by simple name, walking its bases by simple name (name level, cycle safe).</summary>
    public bool TypeHasMember(string typeName, string member)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return Walk(typeName, member, seen);
    }

    private bool Walk(string typeName, string member, HashSet<string> seen)
    {
        if (!seen.Add(typeName) || !Types.TryGetValue(typeName, out var list))
        {
            return false;
        }

        foreach (var type in list)
        {
            if (type.Members.Contains(member) || type.Bases.Any(b => Walk(b, member, seen)))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsEnum(string typeName) => Types.TryGetValue(typeName, out var list) && list.Any(t => t.Kind == ApiTypeKind.Enum);
}

public enum RefShape
{
    Namespace,
    ModuleSpecifier,
    ImportedName,
    JavaImport,
    TypeArgument,
    Attribute,
    BaseType,
    TypeMember,
    AppMember,
    MemberFamily,
}

/// <summary>A name a template uses, in one of the checked shapes.</summary>
public sealed record Reference(string Name, RefShape Shape, int Line, string Snippet, string? Qualifier = null);

public sealed record MissingName(string Name, string Shape, int Line, string Snippet, int Occurrences);

public sealed class FileReport
{
    public string File { get; set; } = "";

    public string Language { get; set; } = "";

    public string Domain { get; set; } = "";

    public List<MissingName> Missing { get; set; } = new();

    public List<MissingName> Excepted { get; set; } = new();

    public int Checked { get; set; }

    public int SkippedRegions { get; set; }
}

public sealed record PinEntry(string Repo, string Ref, string? Label, bool Preview = false);

public sealed record ExceptionEntry(string Language, string File, string Name, string Reason);

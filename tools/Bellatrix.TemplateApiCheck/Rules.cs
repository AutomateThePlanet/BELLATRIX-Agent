using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bellatrix.TemplateApiCheck;

public sealed class LanguageRules
{
    public string[] Fences { get; set; } = Array.Empty<string>();

    /// <summary>Namespace/package/module prefix that marks a framework import (Bellatrix, solutions.bellatrix, @bellatrix).</summary>
    public string RootPrefix { get; set; } = "";

    public string SourceExtension { get; set; } = "";

    public string[] ExcludePaths { get; set; } = Array.Empty<string>();

    /// <summary>domain -> source folders (relative to the framework repo) whose public names that domain may use.</summary>
    public Dictionary<string, string[]> Domains { get; set; } = new();

    /// <summary>Member-name families that are checked (regular expressions, whole name).</summary>
    public string[] Families { get; set; } = Array.Empty<string>();

    /// <summary>domain -> member-name families checked only in that domain's templates (regular expressions, whole name).</summary>
    public Dictionary<string, string[]> DomainFamilies { get; set; } = new();

    /// <summary>Type names whose members the app root (App., app()., this.app.) exposes.</summary>
    public string[] AppTypes { get; set; } = Array.Empty<string>();

    /// <summary>Third-party and platform names (test frameworks, Selenium/Appium, runtime library): never framework API.</summary>
    public string[] ThirdParty { get; set; } = Array.Empty<string>();

    /// <summary>Illustrative names the templates use for the reader's own types (MyComponent, CustomComponent).</summary>
    public string[] Placeholders { get; set; } = Array.Empty<string>();

    public Regex[] FamilyRegexes => _families ??= Families.Select(f => new Regex("^(?:" + f + ")$", RegexOptions.CultureInvariant | RegexOptions.Compiled)).ToArray();

    private Regex[]? _families;

    public HashSet<string> ThirdPartySet => _third ??= new HashSet<string>(ThirdParty.Concat(Placeholders), StringComparer.Ordinal);

    private HashSet<string>? _third;

    public bool IsFamily(string name, string? domain = null)
        => FamilyRegexes.Any(r => r.IsMatch(name))
           || (domain is not null && DomainFamilies.TryGetValue(domain, out var own)
               && own.Any(f => Regex.IsMatch(name, "^(?:" + f + ")$", RegexOptions.CultureInvariant)));
}

public sealed class NegativeRules
{
    /// <summary>A heading that matches opens a skipped section (until the next heading of the same or a higher level).</summary>
    public string Headings { get; set; } = "";

    /// <summary>A table column whose header matches is skipped.</summary>
    public string Columns { get; set; } = "";

    /// <summary>A prose line that matches is skipped (its inline code spans are not checked).</summary>
    public string ProseLines { get; set; } = "";

    /// <summary>A code comment that matches skips its line (a standalone comment: the block below it, up to a blank line).</summary>
    public string CodeComments { get; set; } = "";

    public Regex HeadingRx => _h ??= new Regex(Headings, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public Regex ColumnRx => _c ??= new Regex(Columns, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public Regex ProseRx => _p ??= new Regex(ProseLines, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A standalone comment that matches ends a negative block (CORRECT, OK, ...).</summary>
    public string PositiveComments { get; set; } = "a^";

    public Regex PositiveRx => _pos ??= new Regex(PositiveComments, RegexOptions.CultureInvariant);

    public Regex CommentRx => _m ??= new Regex(CodeComments, RegexOptions.CultureInvariant);

    private Regex? _h, _c, _p, _m, _pos;
}

public sealed class Rules
{
    public Dictionary<string, LanguageRules> Languages { get; set; } = new();

    public NegativeRules Negative { get; set; } = new();

    public static Rules FromJson(string json)
        => JsonSerializer.Deserialize<Rules>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip })
           ?? throw new InvalidOperationException("rules.json is empty.");

    public static Rules LoadEmbedded()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("rules.json")
                           ?? throw new InvalidOperationException("rules.json is not embedded.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }
}

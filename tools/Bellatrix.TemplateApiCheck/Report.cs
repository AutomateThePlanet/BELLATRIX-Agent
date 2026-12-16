using System.Text;
using System.Text.Json;

namespace Bellatrix.TemplateApiCheck;

public static class Report
{
    public static readonly string[] Limits =
    {
        "Name level: a name passes when it exists on any type of the same domain; overloads, signatures and receiver types are not resolved.",
        "Only the allowlisted shapes are checked (imports, type arguments, attributes, base types, Type.Member, app members, Create/Validate/To*/Wait families); everything else is ignored.",
        "Names declared by the templates' own examples and the curated third-party list are exempt.",
        "A passing check does not prove that a chain (for example nested shadow roots) works at runtime.",
        "Java and TypeScript indexes come from a scanner, not a compiler: Lombok accessors are synthesised, inheritance is followed by simple name for Type.Member and app members only.",
        "Internal C# members are not part of the API; negative examples (do-not-use tables, WRONG comments, 'does not exist' sections) are skipped and counted.",
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string ToJson(CheckResult result)
    {
        var report = new
        {
            schema = 1,
            pins = result.Pins.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(
                p => p.Key,
                p => new { repo = p.Value.Pin.Repo, @ref = p.Value.Pin.Ref, resolvedSha = p.Value.ResolvedSha }),
            limits = Limits,
            summary = new
            {
                files = result.Files.Count,
                checkedNames = result.Checked,
                missing = result.Missing,
                excepted = result.Excepted,
                skippedRegions = result.SkippedRegions,
                staleExceptions = result.StaleExceptions.Count,
            },
            files = result.Files.Select(f => new
            {
                file = f.File,
                language = f.Language,
                domain = f.Domain,
                checkedNames = f.Checked,
                skippedRegions = f.SkippedRegions,
                missing = f.Missing,
                excepted = f.Excepted,
            }),
            staleExceptions = result.StaleExceptions,
        };
        return JsonSerializer.Serialize(report, JsonOptions) + "\n";
    }

    public static string ToMarkdown(CheckResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Template API check");
        sb.AppendLine();
        sb.AppendLine("| Language | Framework ref | Resolved commit | Files | Checked | Missing | Excepted | Skipped regions |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var (language, (pin, sha)) in result.Pins.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var files = result.Files.Where(f => f.Language == language).ToList();
            sb.AppendLine($"| {language} | {pin.Ref} | {sha[..Math.Min(12, sha.Length)]} | {files.Count} | {files.Sum(f => f.Checked)} | {files.Sum(f => f.Missing.Count)} | {files.Sum(f => f.Excepted.Count)} | {files.Sum(f => f.SkippedRegions)} |");
        }

        sb.AppendLine();
        sb.AppendLine($"**Missing: {result.Missing}**, excepted: {result.Excepted}, stale exceptions: {result.StaleExceptions.Count}.");
        sb.AppendLine();
        foreach (var file in result.Files.Where(f => f.Missing.Count > 0))
        {
            sb.AppendLine($"### {file.File}");
            foreach (var m in file.Missing)
            {
                sb.AppendLine($"- {Escape(m.Name)} - {m.Shape} - line {m.Line}" + (m.Occurrences > 1 ? $" (x{m.Occurrences})" : string.Empty) + $": {Escape(m.Snippet)}");
            }

            sb.AppendLine();
        }

        if (result.StaleExceptions.Count > 0)
        {
            sb.AppendLine("### Stale exceptions (they match no name any more)");
            foreach (var e in result.StaleExceptions)
            {
                sb.AppendLine($"- {e.Language} {e.File}: {Escape(e.Name)} - {Escape(e.Reason)}");
            }

            sb.AppendLine();
        }

        sb.AppendLine("Limits:");
        foreach (var limit in Limits)
        {
            sb.AppendLine("- " + limit);
        }

        return sb.ToString();
    }

    private static string Escape(string text) => "\x60" + text.Replace("\x60", "'") + "\x60";
}

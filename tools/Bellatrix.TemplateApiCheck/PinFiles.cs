using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bellatrix.TemplateApiCheck;

public sealed class PinFileException : Exception
{
    public PinFileException(string message) : base(message)
    {
    }
}

/// <summary>framework-pins.json: per template language, the framework repository and the pinned ref (40-char SHA or tag).</summary>
public static class PinFile
{
    private static readonly Regex Sha = new("^[0-9a-f]{40}$", RegexOptions.Compiled);
    private static readonly Regex Tag = new(@"^v?\d+(\.\d+){1,3}$", RegexOptions.Compiled);
    private static readonly string[] PublicRepos =
    {
        "https://github.com/AutomateThePlanet/BELLATRIX",
        "https://github.com/AutomateThePlanet/BELLATRIX-Java",
        "https://github.com/AutomateThePlanet/BELLATRIX-JavaScript",
    };

    public static bool IsPinnedRef(string value) => Sha.IsMatch(value) || Tag.IsMatch(value);

    public static bool IsTag(string value) => Tag.IsMatch(value);

    public static Dictionary<string, PinEntry> Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException e)
        {
            throw new PinFileException("framework-pins.json is not valid JSON: " + e.Message);
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("frameworks", out var frameworks) || frameworks.ValueKind != JsonValueKind.Object)
            {
                throw new PinFileException("framework-pins.json needs a 'frameworks' object.");
            }

            var result = new Dictionary<string, PinEntry>(StringComparer.Ordinal);
            foreach (var language in frameworks.EnumerateObject())
            {
                var repo = Text(language.Value, "repo");
                var gitRef = Text(language.Value, "ref");
                if (!PublicRepos.Contains(repo, StringComparer.Ordinal))
                {
                    throw new PinFileException($"{language.Name}: repo '{repo}' is not one of the public BELLATRIX repositories.");
                }

                if (!IsPinnedRef(gitRef))
                {
                    throw new PinFileException($"{language.Name}: ref '{gitRef}' is neither a 40-character commit SHA nor a version tag (branches are not pins).");
                }

                result[language.Name] = new PinEntry(repo, gitRef, language.Value.TryGetProperty("label", out var label) ? label.GetString() : null);
            }

            return result;
        }
    }

    private static string Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new PinFileException($"every framework needs a non-empty '{name}'.");
}

/// <summary>framework-api-exceptions.json: deliberate exceptions, each with a reason.</summary>
public static class ExceptionsFile
{
    public static List<ExceptionEntry> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        if (!doc.RootElement.TryGetProperty("exceptions", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            throw new PinFileException("framework-api-exceptions.json needs an 'exceptions' array.");
        }

        var result = new List<ExceptionEntry>();
        foreach (var item in list.EnumerateArray())
        {
            string Field(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
                ? v.GetString()!
                : throw new PinFileException($"every exception needs a non-empty '{name}' (a reason is required).");
            result.Add(new ExceptionEntry(Field("language"), Field("file"), Field("name"), Field("reason")));
        }

        return result;
    }
}

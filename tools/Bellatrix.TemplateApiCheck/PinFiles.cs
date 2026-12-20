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

    /// <summary>Languages whose pin must be a release tag when --require-tags is used; they can never be marked "preview".</summary>
    private static readonly string[] ReleaseTagLanguages = { "csharp", "java" };

    /// <summary>
    /// --require-tags (the release check): every selected pin must be a version tag. The one exception is a pin that
    /// framework-pins.json marks <c>"preview": true</c> (a framework with no release tag yet, today TypeScript): a commit is
    /// accepted for it, and the log says so. C# and Java can not be marked preview (see <see cref="Parse"/>).
    /// </summary>
    public static void RequireReleaseTags(IReadOnlyDictionary<string, PinEntry> pins, IEnumerable<string> languages, TextWriter log)
    {
        foreach (var language in languages)
        {
            if (!pins.TryGetValue(language, out var pin))
            {
                throw new PinFileException($"framework-pins.json has no entry for '{language}'.");
            }

            if (IsTag(pin.Ref))
            {
                continue;
            }

            if (pin.Preview)
            {
                log.WriteLine($"template-api-check: --require-tags: the {language} pin '{pin.Ref}' is a commit, accepted because framework-pins.json marks it \"preview\": true (no release tag yet).");
                continue;
            }

            throw new PinFileException($"--require-tags: the {language} pin '{pin.Ref}' is not a version tag. Update framework-pins.json to the framework release tags first (only a pin marked \"preview\": true may be a commit).");
        }
    }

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

                var preview = false;
                if (language.Value.TryGetProperty("preview", out var previewValue))
                {
                    if (previewValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        throw new PinFileException($"{language.Name}: 'preview' must be true or false.");
                    }

                    preview = previewValue.GetBoolean();
                }

                if (preview && ReleaseTagLanguages.Contains(language.Name, StringComparer.Ordinal))
                {
                    throw new PinFileException($"{language.Name}: 'preview' is not allowed; the {language.Name} pin must be a release tag for a release.");
                }

                result[language.Name] = new PinEntry(repo, gitRef, language.Value.TryGetProperty("label", out var label) ? label.GetString() : null, preview);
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

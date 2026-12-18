using System.Text;
using System.Text.Json;

namespace Bellatrix.Cli.Scaffolding;

/// <summary>One pinned framework: its repository and the ref (tag or commit SHA) the templates were checked against.</summary>
internal sealed record FrameworkPin(string Language, string Repo, string Ref);

/// <summary>
/// The framework refs the templates of this CLI were checked against (<c>framework-pins.json</c> at the repository
/// root, embedded so <c>bellatrix verify</c> and the manifests need no network and no repository checkout). The
/// template API check (<c>tools/Bellatrix.TemplateApiCheck</c>) reads the same file; a test keeps both readers equal.
/// </summary>
internal static class FrameworkPins
{
    public const string ResourceName = "framework-pins.json";

    private static readonly Lazy<IReadOnlyDictionary<string, FrameworkPin>> Pins = new(Load);

    public static IReadOnlyDictionary<string, FrameworkPin> All => Pins.Value;

    /// <summary>The pinned ref of a language, or null when there is none.</summary>
    public static string? RefFor(string language) => All.TryGetValue(language, out var pin) ? pin.Ref : null;

    public static IReadOnlyDictionary<string, FrameworkPin> Parse(string json)
    {
        var result = new Dictionary<string, FrameworkPin>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("frameworks", out var frameworks) && frameworks.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in frameworks.EnumerateObject())
            {
                var repo = entry.Value.TryGetProperty("repo", out var r) ? r.GetString() : null;
                var pinRef = entry.Value.TryGetProperty("ref", out var f) ? f.GetString() : null;
                if (!string.IsNullOrEmpty(repo) && !string.IsNullOrEmpty(pinRef))
                {
                    result[entry.Name] = new FrameworkPin(entry.Name, repo, pinRef);
                }
            }
        }

        return result;
    }

    private static IReadOnlyDictionary<string, FrameworkPin> Load()
    {
        using var stream = typeof(FrameworkPins).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd());
    }
}

using System.Text;

namespace Bellatrix.TemplateApiCheck;

public static class Program
{
    /// <summary>0 clean; 1 unexplained missing names or stale exceptions; 2 setup error.</summary>
    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Main with the output streams given, so a test can read them.</summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            var options = Parse(args);
            var rules = options.RulesPath is null ? Rules.LoadEmbedded() : Rules.FromJson(File.ReadAllText(options.RulesPath));
            var pins = PinFile.Parse(File.ReadAllText(options.Pins));
            var exceptions = options.Exceptions is not null && File.Exists(options.Exceptions)
                ? ExceptionsFile.Parse(File.ReadAllText(options.Exceptions))
                : new List<ExceptionEntry>();

            var languages = options.Language == "all" ? rules.Languages.Keys.ToArray() : new[] { options.Language };
            if (options.RequireTags)
            {
                PinFile.RequireReleaseTags(pins, languages, output);
            }

            var sources = new Dictionary<string, IFrameworkSource>(StringComparer.Ordinal);
            foreach (var language in languages)
            {
                if (!pins.TryGetValue(language, out var pin))
                {
                    throw new PinFileException($"framework-pins.json has no entry for '{language}'.");
                }

                if (!options.Repos.TryGetValue(language, out var repoDir))
                {
                    throw new PinFileException($"No repository directory given for '{language}' (--repo {language}=<dir>).");
                }

                sources[language] = new GitSource(repoDir, pin.Ref);
            }

            var result = Checker.Run(new CheckOptions
            {
                TemplatesDir = options.Templates,
                Rules = rules,
                Pins = pins,
                Sources = sources,
                Exceptions = exceptions,
                Languages = languages,
            });

            Directory.CreateDirectory(options.Out);
            File.WriteAllText(Path.Combine(options.Out, "report.json"), Report.ToJson(result), new UTF8Encoding(false));
            var markdown = Report.ToMarkdown(result);
            File.WriteAllText(Path.Combine(options.Out, "report.md"), markdown, new UTF8Encoding(false));
            output.Write(markdown);
            return Checker.ExitCodeFor(result);
        }
        catch (Exception e) when (e is PinFileException or ArgumentException or InvalidOperationException or IOException or System.Text.Json.JsonException)
        {
            error.WriteLine("template-api-check: " + e.Message);
            return 2;
        }
    }

    private sealed class Options
    {
        public string Pins { get; set; } = "framework-pins.json";

        public string Templates { get; set; } = "src/Bellatrix.Cli/Templates";

        public string? Exceptions { get; set; } = "framework-api-exceptions.json";

        public string? RulesPath { get; set; }

        public string Out { get; set; } = "artifacts/template-api-check";

        public string Language { get; set; } = "all";

        public bool RequireTags { get; set; }

        public Dictionary<string, string> Repos { get; } = new(StringComparer.Ordinal);
    }

    private static Options Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "--pins": options.Pins = Next(); break;
                case "--templates": options.Templates = Next(); break;
                case "--exceptions": options.Exceptions = Next(); break;
                case "--rules": options.RulesPath = Next(); break;
                case "--out": options.Out = Next(); break;
                case "--language": options.Language = Next(); break;
                case "--require-tags": options.RequireTags = true; break;
                case "--repo":
                    var pair = Next().Split('=', 2);
                    if (pair.Length != 2)
                    {
                        throw new ArgumentException("--repo needs <language>=<directory>.");
                    }

                    options.Repos[pair[0]] = pair[1];
                    break;
                default: throw new ArgumentException("Unknown argument " + args[i]);
            }
        }

        return options;
    }
}

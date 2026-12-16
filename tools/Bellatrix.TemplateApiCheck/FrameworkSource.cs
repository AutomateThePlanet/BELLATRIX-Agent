using System.Diagnostics;
using System.Text;

namespace Bellatrix.TemplateApiCheck;

/// <summary>Read-only view of one framework repository at one ref.</summary>
public interface IFrameworkSource
{
    string ResolvedSha { get; }

    IReadOnlyList<string> ListFiles();

    IReadOnlyDictionary<string, string> ReadFiles(IEnumerable<string> paths);
}

/// <summary>A source made of in-memory files (tests).</summary>
public sealed class MemorySource : IFrameworkSource
{
    private readonly Dictionary<string, string> _files;

    public MemorySource(Dictionary<string, string> files, string sha = "0000000000000000000000000000000000000000")
    {
        _files = files;
        ResolvedSha = sha;
    }

    public string ResolvedSha { get; }

    public IReadOnlyList<string> ListFiles() => _files.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    public IReadOnlyDictionary<string, string> ReadFiles(IEnumerable<string> paths)
        => paths.Where(_files.ContainsKey).ToDictionary(p => p, p => _files[p]);
}

/// <summary>
/// Reads a repository only through git plumbing (<c>ls-tree</c>, <c>cat-file --batch</c>): no checkout, no writes.
/// </summary>
public sealed class GitSource : IFrameworkSource
{
    private readonly string _repoDir;
    private readonly string _ref;

    public GitSource(string repoDir, string gitRef)
    {
        _repoDir = repoDir;
        _ref = gitRef;
        ResolvedSha = Git("rev-parse", "--verify", gitRef + "^{commit}").Trim();
    }

    public string ResolvedSha { get; }

    public IReadOnlyList<string> ListFiles()
        => Git("ls-tree", "-r", "--name-only", ResolvedSha).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r')).ToList();

    public IReadOnlyDictionary<string, string> ReadFiles(IEnumerable<string> paths)
    {
        var wanted = paths.ToList();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            return result;
        }

        var info = new ProcessStartInfo("git")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("-C");
        info.ArgumentList.Add(_repoDir);
        info.ArgumentList.Add("cat-file");
        info.ArgumentList.Add("--batch");
        using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start.");
        var writer = Task.Run(() =>
        {
            foreach (var path in wanted)
            {
                process.StandardInput.Write(ResolvedSha + ":" + path + "\n");
            }

            process.StandardInput.Close();
        });
        var stderr = process.StandardError.ReadToEndAsync();

        var stream = process.StandardOutput.BaseStream;
        foreach (var path in wanted)
        {
            var header = ReadLine(stream);
            var parts = header.Split(' ');
            if (parts.Length != 3 || parts[1] != "blob")
            {
                continue; // "<name> missing"
            }

            var size = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
            var buffer = new byte[size];
            var read = 0;
            while (read < size)
            {
                var n = stream.Read(buffer, read, size - read);
                if (n <= 0)
                {
                    throw new IOException("git cat-file ended early.");
                }

                read += n;
            }

            stream.ReadByte(); // the newline after the content
            result[path] = Encoding.UTF8.GetString(buffer);
        }

        writer.Wait();
        process.WaitForExit();
        return result;
    }

    private static string ReadLine(Stream stream)
    {
        var sb = new StringBuilder();
        int b;
        while ((b = stream.ReadByte()) >= 0 && b != '\n')
        {
            sb.Append((char)b);
        }

        return sb.ToString();
    }

    private string Git(params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add("-C");
        info.ArgumentList.Add(_repoDir);
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start.");
        var stderr = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed for ref '{_ref}': {stderr.Result.Trim()}");
        }

        return output;
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Bellatrix.Cli.Scaffolding;

/// <summary>
/// Resolves a tag (annotated or lightweight, loose or packed) or other ref of a framework clone to the commit it points at
/// with <c>git rev-parse --verify --quiet &lt;ref&gt;^{commit}</c>. The command only reads the clone's local ref database: no
/// network, nothing written, no prompt. When <c>git</c> is not installed, does not finish in time, or the ref is absent, the
/// answer is null (the caller reports "unknown").
/// </summary>
internal static class GitCommitResolver
{
    private static readonly Regex SafeRef = new(@"^[A-Za-z0-9][A-Za-z0-9._/+-]*$", RegexOptions.Compiled);
    private static readonly Regex ObjectId = new("^([0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.Compiled);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static string? Resolve(string cloneDir, string reference) => ResolveWith("git", cloneDir, reference);

    /// <param name="git">The git executable (a name on the PATH or a full path).</param>
    internal static string? ResolveWith(string git, string cloneDir, string reference)
    {
        // The pin comes from the embedded framework-pins.json; still never let it look like an option.
        if (!SafeRef.IsMatch(reference) || !Directory.Exists(cloneDir))
        {
            return null;
        }

        var start = new ProcessStartInfo(git)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-C", cloneDir, "rev-parse", "--verify", "--quiet", reference + "^{commit}" })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(Timeout))
            {
                try
                {
                    process.Kill(entireProcessTree: true); // the process this method started
                }
                catch (InvalidOperationException)
                {
                    // It ended in the meantime.
                }

                return null;
            }

            var text = output.GetAwaiter().GetResult().Trim().ToLowerInvariant();
            return process.ExitCode == 0 && ObjectId.IsMatch(text) ? text : null;
        }
        catch (Win32Exception)
        {
            return null; // git is not installed
        }
        catch (IOException)
        {
            return null;
        }
    }
}

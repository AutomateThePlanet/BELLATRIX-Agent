using Bellatrix.Execution.Snapshots.Locators;

namespace Bellatrix.Cli.Commands;

/// <summary>The JSON a <c>locator --ref</c> verb replies with; one shape for every domain (see the locator-specialist schema).</summary>
internal static class LocatorReply
{
    /// <summary><c>{ref, domain, candidates[], lacked, rejected, note?}</c>; <c>shadowPath</c> only on a candidate that has one (web).</summary>
    public static Dictionary<string, object> Build(string domain, int refNumber, LocatorResult result)
    {
        var reply = new Dictionary<string, object>
        {
            ["ref"] = "n" + refNumber,
            ["domain"] = domain,
            ["candidates"] = result.Candidates.Select(c =>
            {
                var item = new Dictionary<string, object> { ["kind"] = c.Candidate.Kind, ["value"] = c.Candidate.Value };
                if (c.ShadowPath.Count > 0)
                {
                    item["shadowPath"] = c.ShadowPath;
                }

                item["stability"] = c.Candidate.Stability;
                item["signal"] = c.Candidate.Signal;
                item["checks"] = new
                {
                    unique = true,
                    matches = c.Matches,
                    onTarget = true,
                    nonVolatile = c.Static.NonVolatile,
                    nonPositional = c.Static.NonPositional,
                    noState = c.Static.NoState,
                };
                return item;
            }).ToArray(),
            ["lacked"] = result.Lacked,
            ["rejected"] = result.Rejected,
        };
        if (!string.IsNullOrEmpty(result.Note))
        {
            reply["note"] = result.Note;
        }

        return reply;
    }
}

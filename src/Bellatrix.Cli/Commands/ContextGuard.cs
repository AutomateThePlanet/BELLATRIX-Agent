namespace Bellatrix.Cli.Commands;

/// <summary>
/// Keeps context-heavy output (a whole DOM / UI tree / base64 image) out of an agent's conversation: the verbs that
/// can produce it fail with <c>context_guard</c> unless <c>--allow-large</c> is passed. The main agent never passes it.
/// </summary>
internal static class ContextGuard
{
    /// <summary>The error code of a guarded call.</summary>
    public const string Code = "context_guard";

    /// <summary>The longest <c>execute-js</c> result that passes without <c>--allow-large</c>.</summary>
    public const int MaxResultChars = 1000;

    /// <summary>Throws <c>context_guard</c> unless <paramref name="allowLarge"/>; call before touching the driver.</summary>
    public static void Require(bool allowLarge, string what, string instead)
    {
        if (!allowLarge)
        {
            throw new CliException(Code, $"{what} returns a whole page/tree into the context and is blocked. {instead} (only a human passes --allow-large).");
        }
    }

    /// <summary>The length that counts for an <c>execute-js</c> result: a string's own length, otherwise its JSON text.</summary>
    public static int ResultLength(object? result)
        => result switch
        {
            null => 4,
            string text => text.Length,
            _ => System.Text.Json.JsonSerializer.Serialize(result).Length,
        };

    /// <summary>Throws <c>context_guard</c> for an <c>execute-js</c> result over <see cref="MaxResultChars"/> unless <paramref name="allowLarge"/>.</summary>
    public static void RequireSmallResult(bool allowLarge, object? result)
    {
        var length = ResultLength(result);
        if (!allowLarge && length > MaxResultChars)
        {
            throw new CliException(Code, $"script ran; result withheld ({length} chars). Do not re-run it for its side effects; ask the specialist or use find/locator instead.");
        }
    }
}

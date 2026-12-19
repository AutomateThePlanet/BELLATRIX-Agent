namespace Bellatrix.Execution;

/// <summary>
/// The element a verb was asked to act on does not exist (the driver answered "no such element"). The CLI reports it as the
/// error code <c>element_not_found</c> in the web and desktop domains. It is an <see cref="InvalidOperationException"/>
/// so callers that already handle that type keep working.
/// </summary>
public sealed class ElementNotFoundException : InvalidOperationException
{
    /// <summary>Creates the error with the message the CLI prints and the driver exception that caused it.</summary>
    public ElementNotFoundException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

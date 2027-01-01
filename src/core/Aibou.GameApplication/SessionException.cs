using System.Diagnostics.CodeAnalysis;

namespace Aibou.GameApplication;

/// <summary>A session request that cannot be served, reported to the client under a stable code.</summary>
[SuppressMessage("Design", "CA1032", Justification = "Every session error needs a code, so the standard constructors would be wrong to use.")]
[SuppressMessage("Design", "CA1064", Justification = "It never leaves the session runner, which turns it into a response.")]
internal sealed class SessionException(string code, string message, string? hint = null, Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;
    public string? Hint { get; } = hint;
}

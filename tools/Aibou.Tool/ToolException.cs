using System.Text.Json.Nodes;

namespace Aibou.Tool;

/// <summary>A failure with a stable code and structured detail, which <c>--json</c> reports as is.</summary>
internal sealed class ToolException : Exception
{
    public ToolException(string code, string message, string? hint = null)
        : base(message)
    {
        Error = new JsonObject { ["code"] = code, ["message"] = message };
        if (hint is not null)
        {
            Error["hint"] = hint;
        }
    }

    /// <summary>Wraps an <c>error</c> object the game returned.</summary>
    public ToolException(JsonObject error)
        : base((string?)error["message"] ?? "The game reported an error without a message.") => Error = error;

    public JsonObject Error { get; }
    public string Code => (string?)Error["code"] ?? "unknown";
}

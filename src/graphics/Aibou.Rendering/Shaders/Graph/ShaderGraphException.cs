namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// The exception that is thrown when a <see cref="ShaderGraph"/> is structurally invalid or fails type checking.
/// </summary>
public sealed class ShaderGraphException : Exception
{
    /// <summary>
    /// Initializes a new <see cref="ShaderGraphException"/>.
    /// </summary>
    public ShaderGraphException()
    {
        Node = ShaderNodeId.None;
    }

    /// <summary>
    /// Initializes a new <see cref="ShaderGraphException"/> with a message.
    /// </summary>
    /// <param name="message">The error description.</param>
    public ShaderGraphException(string message)
        : base(message)
    {
        Node = ShaderNodeId.None;
    }

    /// <summary>
    /// Initializes a new <see cref="ShaderGraphException"/> with a message and an inner exception.
    /// </summary>
    /// <param name="message">The error description.</param>
    /// <param name="innerException">The exception that caused this exception.</param>
    public ShaderGraphException(string message, Exception innerException)
        : base(message, innerException)
    {
        Node = ShaderNodeId.None;
    }

    /// <summary>
    /// Initializes a new <see cref="ShaderGraphException"/> that identifies the offending node.
    /// </summary>
    /// <param name="node">The node that caused the error.</param>
    /// <param name="message">The error description.</param>
    public ShaderGraphException(ShaderNodeId node, string message)
        : base($"Shader graph node {node}: {message}")
    {
        Node = node;
    }

    /// <summary>
    /// Gets the node that caused the error, or <see cref="ShaderNodeId.None"/> when the error is not tied to a node.
    /// </summary>
    public ShaderNodeId Node { get; }
}

namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Identifies one output value of a node within a <see cref="ShaderGraph"/>.
/// </summary>
/// <param name="Node">The node that produces the value.</param>
/// <param name="OutputSlot">The zero-based output slot of <paramref name="Node"/>. All current node kinds expose a single output in slot 0.</param>
public readonly record struct ShaderPort(ShaderNodeId Node, byte OutputSlot = 0)
{
    /// <summary>
    /// Represents an unconnected input.
    /// </summary>
    public static ShaderPort None => new(ShaderNodeId.None, 0);

    /// <summary>
    /// Gets a value indicating whether this port references a node.
    /// </summary>
    public bool IsConnected => Node.IsValid;

    /// <inheritdoc />
    public override string ToString() => Node.IsValid ? $"{Node}.{OutputSlot}" : "unconnected";
}

namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Identifies a node within a <see cref="ShaderGraph"/>. The value equals the zero-based index of the node in <see cref="ShaderGraph.Nodes"/>.
/// </summary>
/// <param name="Value">The zero-based node index, or -1 for <see cref="None"/>.</param>
public readonly record struct ShaderNodeId(int Value)
{
    /// <summary>
    /// Represents the absence of a node.
    /// </summary>
    public static ShaderNodeId None => new(-1);

    /// <summary>
    /// Gets a value indicating whether this identifier references a node.
    /// </summary>
    public bool IsValid => Value >= 0;

    /// <inheritdoc />
    public override string ToString() => Value >= 0 ? $"#{Value}" : "#none";
}

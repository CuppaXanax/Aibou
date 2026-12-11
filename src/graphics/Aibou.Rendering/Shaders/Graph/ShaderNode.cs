using System.Collections.Immutable;
using System.Numerics;

namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Represents one flat, immutable operation in a <see cref="ShaderGraph"/>.
/// </summary>
/// <remarks>
/// A node references its operands through <see cref="Inputs"/>. Every node kind produces at most one value, exposed in output slot 0.
/// </remarks>
public readonly struct ShaderNode
{
    /// <summary>
    /// Initializes a new <see cref="ShaderNode"/>.
    /// </summary>
    /// <param name="id">The node identifier; must equal the node index within the graph.</param>
    /// <param name="kind">The operation performed by the node.</param>
    /// <param name="valueType">The type of the value produced by the node.</param>
    /// <param name="inputs">The operand ports.</param>
    /// <param name="inlineConstant">The literal value of a <see cref="ShaderNodeKind.Constant"/> node, or the default value of a numeric <see cref="ShaderNodeKind.Parameter"/> node.</param>
    /// <param name="parameterName">The parameter name of a <see cref="ShaderNodeKind.Parameter"/> node.</param>
    /// <param name="payload">Kind-specific data, such as a swizzle mask, a <see cref="ShaderMaterialInput"/> value or an octave count.</param>
    public ShaderNode(
        ShaderNodeId id,
        ShaderNodeKind kind,
        ShaderValueType valueType,
        ImmutableArray<ShaderPort> inputs = default,
        Vector4 inlineConstant = default,
        string? parameterName = null,
        uint payload = 0)
    {
        Id = id;
        Kind = kind;
        ValueType = valueType;
        Inputs = inputs.IsDefault ? ImmutableArray<ShaderPort>.Empty : inputs;
        InlineConstant = inlineConstant;
        ParameterName = parameterName;
        Payload = payload;
    }

    /// <summary>
    /// Gets the node identifier.
    /// </summary>
    public ShaderNodeId Id { get; }

    /// <summary>
    /// Gets the operation performed by the node.
    /// </summary>
    public ShaderNodeKind Kind { get; }

    /// <summary>
    /// Gets the type of the value produced by the node.
    /// </summary>
    public ShaderValueType ValueType { get; }

    /// <summary>
    /// Gets the operand ports.
    /// </summary>
    public ImmutableArray<ShaderPort> Inputs { get; }

    /// <summary>
    /// Gets the literal value of a constant node, or the default value of a numeric parameter node. Unused components are zero.
    /// </summary>
    public Vector4 InlineConstant { get; }

    /// <summary>
    /// Gets the parameter name of a <see cref="ShaderNodeKind.Parameter"/> node; otherwise <see langword="null"/>.
    /// </summary>
    public string? ParameterName { get; }

    /// <summary>
    /// Gets kind-specific data.
    /// </summary>
    public uint Payload { get; }

    /// <summary>
    /// Gets the output port of this node.
    /// </summary>
    public ShaderPort Output => new(Id, 0);

    /// <summary>
    /// Encodes a swizzle selection into a <see cref="Payload"/> value.
    /// </summary>
    /// <param name="components">One to four component indices in the range 0 (x) to 3 (w).</param>
    /// <returns>The encoded swizzle: two bits per component in bits 0 to 7 and the component count in bits 8 to 10.</returns>
    /// <exception cref="ArgumentException"><paramref name="components"/> is empty, longer than four elements, or contains an index greater than 3.</exception>
    public static uint EncodeSwizzle(ReadOnlySpan<byte> components)
    {
        if (components.Length is < 1 or > 4)
        {
            throw new ArgumentException("A swizzle selects between one and four components.", nameof(components));
        }

        uint payload = (uint)components.Length << 8;
        for (int i = 0; i < components.Length; i++)
        {
            if (components[i] > 3)
            {
                throw new ArgumentException("Swizzle component indices must be in the range 0 to 3.", nameof(components));
            }
            payload |= (uint)components[i] << (i * 2);
        }
        return payload;
    }

    /// <summary>
    /// Gets the number of components selected by an encoded swizzle.
    /// </summary>
    /// <param name="payload">A value produced by <see cref="EncodeSwizzle(ReadOnlySpan{byte})"/>.</param>
    /// <returns>The component count.</returns>
    public static int GetSwizzleLength(uint payload) => (int)((payload >> 8) & 0x7u);

    /// <summary>
    /// Gets one component index of an encoded swizzle.
    /// </summary>
    /// <param name="payload">A value produced by <see cref="EncodeSwizzle(ReadOnlySpan{byte})"/>.</param>
    /// <param name="position">The zero-based position within the swizzle.</param>
    /// <returns>The selected source component index (0 to 3).</returns>
    public static int GetSwizzleComponent(uint payload, int position) => (int)((payload >> (position * 2)) & 0x3u);

    /// <inheritdoc />
    public override string ToString() => $"{Id} {Kind} : {ValueType}";
}

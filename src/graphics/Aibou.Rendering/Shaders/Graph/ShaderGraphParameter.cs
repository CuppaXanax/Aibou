using System.Numerics;
using Aibou.Rendering.Materials;

namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Describes a named parameter exposed by a <see cref="ShaderGraph"/> together with its resolved material binding.
/// </summary>
/// <remarks>
/// Numeric parameters are stored in the 16 per-material custom scalars (<see cref="MaterialCustomArray"/>). Vector parameters
/// occupy a whole four-component row so that they can be updated as a single <see cref="Vector4"/>. Texture parameters bind one
/// of the eight material texture slots.
/// </remarks>
public sealed class ShaderGraphParameter
{
    /// <summary>
    /// Initializes a new <see cref="ShaderGraphParameter"/>.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="valueType">The parameter type.</param>
    /// <param name="defaultValue">The default value; unused components are zero.</param>
    /// <param name="customOffset">The first custom scalar index for numeric parameters; otherwise -1.</param>
    /// <param name="textureSlot">The material texture slot for texture parameters; otherwise <see langword="null"/>.</param>
    public ShaderGraphParameter(string name, ShaderValueType valueType, Vector4 defaultValue, int customOffset, MaterialTextureSlot? textureSlot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        ValueType = valueType;
        DefaultValue = defaultValue;
        CustomOffset = customOffset;
        TextureSlot = textureSlot;
    }

    /// <summary>
    /// Gets the parameter name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the parameter type.
    /// </summary>
    public ShaderValueType ValueType { get; }

    /// <summary>
    /// Gets the default value. Unused components are zero.
    /// </summary>
    public Vector4 DefaultValue { get; }

    /// <summary>
    /// Gets the index of the first custom scalar (0 to 15) that stores a numeric parameter, or -1 for texture parameters.
    /// </summary>
    public int CustomOffset { get; }

    /// <summary>
    /// Gets the material texture slot bound by a texture parameter, or <see langword="null"/> for numeric parameters.
    /// </summary>
    public MaterialTextureSlot? TextureSlot { get; }

    /// <summary>
    /// Gets a value indicating whether the parameter is a texture.
    /// </summary>
    public bool IsTexture => ValueType == ShaderValueType.Texture2D;
}

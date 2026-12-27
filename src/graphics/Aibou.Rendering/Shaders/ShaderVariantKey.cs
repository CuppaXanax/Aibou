using System.Runtime.InteropServices;
using Aibou.RHI;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Uniquely identifies a compiled shader stage bytecode entry in <see cref="ShaderVariantCache"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ShaderVariantKey : IEquatable<ShaderVariantKey>
{
    /// <summary>
    /// Registered <see cref="ShaderAsset"/> identifier.
    /// </summary>
    public readonly ushort ShaderId;

    /// <summary>
    /// Target rendering pass identifier.
    /// </summary>
    public readonly ShaderPassId Pass;

    /// <summary>
    /// Target shader stage (Vertex, Pixel, Compute, Mesh, or Amplification).
    /// </summary>
    public readonly ShaderStage Stage;

    /// <summary>
    /// Normalized shader feature and shading-model permutation key.
    /// </summary>
    public readonly ShaderPermutationKey Permutation;

    /// <summary>
    /// Initializes a new <see cref="ShaderVariantKey"/>.
    /// </summary>
    public ShaderVariantKey(ushort shaderId, ShaderPassId pass, ShaderStage stage, ShaderPermutationKey permutation)
    {
        ShaderId = shaderId;
        Pass = pass;
        Stage = stage;
        Permutation = permutation;
    }

    /// <inheritdoc />
    public bool Equals(ShaderVariantKey other) =>
        ShaderId == other.ShaderId
        && Pass == other.Pass
        && Stage == other.Stage
        && Permutation.Equals(other.Permutation);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShaderVariantKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(ShaderId, Pass, Stage, Permutation);

    /// <summary>
    /// Compares two shader variant keys for value equality.
    /// </summary>
    public static bool operator ==(ShaderVariantKey left, ShaderVariantKey right) => left.Equals(right);

    /// <summary>
    /// Compares two shader variant keys for value inequality.
    /// </summary>
    public static bool operator !=(ShaderVariantKey left, ShaderVariantKey right) => !left.Equals(right);
}

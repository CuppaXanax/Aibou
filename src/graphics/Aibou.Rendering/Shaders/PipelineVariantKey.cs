using System.Runtime.InteropServices;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Uniquely identifies a compiled graphics or mesh pipeline state object in <see cref="PipelineVariantCache"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct PipelineVariantKey : IEquatable<PipelineVariantKey>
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
    /// Render target format layout identifier.
    /// </summary>
    public readonly byte TargetLayoutId;

    /// <summary>
    /// Fixed-function rasterizer, blend, depth, and stencil state key.
    /// </summary>
    public readonly RenderStateKey State;

    /// <summary>
    /// Normalized shader feature and shading-model permutation key.
    /// </summary>
    public readonly ShaderPermutationKey Permutation;

    /// <summary>
    /// Initializes a new <see cref="PipelineVariantKey"/>.
    /// </summary>
    public PipelineVariantKey(
        ushort shaderId,
        ShaderPassId pass,
        byte targetLayoutId,
        RenderStateKey state,
        ShaderPermutationKey permutation)
    {
        ShaderId = shaderId;
        Pass = pass;
        TargetLayoutId = targetLayoutId;
        State = state;
        Permutation = permutation;
    }

    /// <inheritdoc />
    public bool Equals(PipelineVariantKey other) =>
        ShaderId == other.ShaderId
        && Pass == other.Pass
        && TargetLayoutId == other.TargetLayoutId
        && State.Equals(other.State)
        && Permutation.Equals(other.Permutation);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PipelineVariantKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(ShaderId, Pass, TargetLayoutId, State, Permutation);

    /// <summary>
    /// Compares two pipeline variant keys for value equality.
    /// </summary>
    public static bool operator ==(PipelineVariantKey left, PipelineVariantKey right) => left.Equals(right);

    /// <summary>
    /// Compares two pipeline variant keys for value inequality.
    /// </summary>
    public static bool operator !=(PipelineVariantKey left, PipelineVariantKey right) => !left.Equals(right);
}

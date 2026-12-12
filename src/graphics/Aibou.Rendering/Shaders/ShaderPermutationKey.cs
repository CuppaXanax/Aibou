using System.Runtime.InteropServices;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Uniquely identifies a normalized shader feature and shading-model permutation.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ShaderPermutationKey : IEquatable<ShaderPermutationKey>
{
    /// <summary>
    /// Normalized bitmask of active <see cref="ShaderFeatureFlags"/>.
    /// </summary>
    public readonly uint Features;

    /// <summary>
    /// Normalized 2-bit <see cref="ShadingModelId"/> value.
    /// </summary>
    public readonly byte ShadingModel;

    /// <summary>
    /// Initializes a new <see cref="ShaderPermutationKey"/> with the specified feature mask and shading model.
    /// </summary>
    public ShaderPermutationKey(ShaderFeatureFlags features, ShadingModelId shadingModel)
    {
        Features = (uint)features;
        ShadingModel = (byte)((byte)shadingModel & 0x03);
    }

    /// <summary>
    /// Initializes a new <see cref="ShaderPermutationKey"/> from raw packed feature bits and shading model value.
    /// </summary>
    public ShaderPermutationKey(uint features, byte shadingModel)
    {
        Features = features;
        ShadingModel = (byte)(shadingModel & 0x03);
    }

    /// <summary>
    /// Gets the active feature flags represented by this key.
    /// </summary>
    public ShaderFeatureFlags FeatureFlags => (ShaderFeatureFlags)Features;

    /// <summary>
    /// Gets the shading model represented by this key.
    /// </summary>
    public ShadingModelId ShadingModelId => (ShadingModelId)ShadingModel;

    /// <summary>
    /// Returns the bitmask of features that affect shader compilation for the specified <paramref name="pass"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="ShaderFeatureFlags.Instanced"/> and <see cref="ShaderFeatureFlags.VertexColor"/> do not change the generated code of any
    /// built-in pass, so they never produce distinct permutations.
    /// </remarks>
    public static ShaderFeatureFlags GetPassRelevantFeatures(ShaderPassId pass) => pass switch
    {
        ShaderPassId.ShadowCaster or ShaderPassId.DepthPrePass =>
            ShaderFeatureFlags.Skinned |
            ShaderFeatureFlags.Morph |
            ShaderFeatureFlags.AlphaTest,
        ShaderPassId.RsmCaster =>
            ShaderFeatureFlags.Skinned |
            ShaderFeatureFlags.Morph |
            ShaderFeatureFlags.AlphaTest |
            ShaderFeatureFlags.NormalMap,
        _ => (ShaderFeatureFlags)uint.MaxValue & ~(ShaderFeatureFlags.Instanced | ShaderFeatureFlags.VertexColor)
    };

    /// <summary>
    /// Normalizes <paramref name="features"/> and <paramref name="shadingModel"/> against the template's supported features and the target pass's relevant features.
    /// </summary>
    public static ShaderPermutationKey Normalize(
        ShaderFeatureFlags features,
        ShadingModelId shadingModel,
        ShaderFeatureFlags templateSupportedFeatures,
        ShaderPassId pass)
    {
        uint masked = (uint)(features & templateSupportedFeatures & GetPassRelevantFeatures(pass));
        ShadingModelId normalizedModel = pass is ShaderPassId.ShadowCaster or ShaderPassId.RsmCaster or ShaderPassId.DepthPrePass
            ? ShadingModelId.Pbr
            : shadingModel;
        return new ShaderPermutationKey(masked, (byte)normalizedModel);
    }

    /// <inheritdoc />
    public bool Equals(ShaderPermutationKey other) =>
        Features == other.Features && ShadingModel == other.ShadingModel;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShaderPermutationKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Features, ShadingModel);

    /// <summary>
    /// Compares two permutation keys for value equality.
    /// </summary>
    public static bool operator ==(ShaderPermutationKey left, ShaderPermutationKey right) => left.Equals(right);

    /// <summary>
    /// Compares two permutation keys for value inequality.
    /// </summary>
    public static bool operator !=(ShaderPermutationKey left, ShaderPermutationKey right) => !left.Equals(right);
}

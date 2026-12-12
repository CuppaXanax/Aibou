using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>
/// Represents a content-side material asset describing shading model, shader template, scalar parameters, and texture handles.
/// </summary>
public sealed class AibouMaterial
{
    public string Name { get; init; } = string.Empty;
    public MaterialShadingModel ShadingModel { get; init; } = MaterialShadingModel.PbrMetallicRoughness;
    public string? ShaderTemplate { get; init; }
    public MaterialBlendMode BlendMode { get; init; } = MaterialBlendMode.Opaque;
    public MaterialCullMode? CullMode { get; init; }
    public string[]? FeatureOverrides { get; init; }
    public Vector4 BaseColorFactor { get; init; } = Vector4.One;
    public float MetallicFactor { get; init; } = 0.0f;
    public float RoughnessFactor { get; init; } = 0.8f;
    public float NormalScale { get; init; } = 1.0f;
    public float OcclusionStrength { get; init; } = 1.0f;
    public Vector3 EmissiveFactor { get; init; } = Vector3.Zero;
    public float EmissiveStrength { get; init; } = 1.0f;

    // VRM 1.0 MToon NPR parameters
    public Vector4 MToonShadeColor { get; init; } = new(0.65f, 0.58f, 0.72f, 1.0f);
    public float MToonShadingShift { get; init; } = -0.1f;
    public float MToonShadingToony { get; init; } = 0.85f;
    public Vector3 MToonRimColor { get; init; } = new(0.9f, 0.95f, 1.0f);
    public float MToonRimFresnelPower { get; init; } = 3.0f;
    public float MToonOutlineWidth { get; init; } = 0.0f;
    public float AlphaCutoff { get; init; } = 0.0f;
    public bool DoubleSided { get; init; } = false;

    public float[]? CustomScalars { get; init; }
    public IReadOnlyDictionary<string, float>? CustomNamedScalars { get; init; }

    public AssetHandle<AibouTexture> BaseColorTexture { get; set; }
    public AssetHandle<AibouTexture> NormalTexture { get; set; }
    public AssetHandle<AibouTexture> EmissiveTexture { get; set; }
    public AssetHandle<AibouTexture> MetalRoughTexture { get; set; }

    /// <summary>
    /// Gets or sets the toon color ramp texture.
    /// </summary>
    public AssetHandle<AibouTexture> RampTexture { get; set; }

    /// <summary>
    /// Gets or sets the illustration lighting map texture.
    /// </summary>
    public AssetHandle<AibouTexture> IlmTexture { get; set; }

    /// <summary>
    /// Gets or sets the face shadow distance field texture.
    /// </summary>
    public AssetHandle<AibouTexture> SdfFaceTexture { get; set; }

    /// <summary>
    /// Gets or sets the custom material texture.
    /// </summary>
    public AssetHandle<AibouTexture> Custom0Texture { get; set; }
}

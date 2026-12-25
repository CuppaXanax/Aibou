namespace Aibou.Rendering.Rays;

/// <summary>Explains why a live scene instance was not included in a ray scene snapshot.</summary>
public enum RaySceneUnsupportedReason : byte
{
    /// <summary>The instance has no valid mesh handle.</summary>
    InvalidMeshHandle,
    /// <summary>The mesh handle could not be resolved by the content manager.</summary>
    MissingMesh,
    /// <summary>The instance has no valid material handle.</summary>
    InvalidMaterialHandle,
    /// <summary>The material handle could not be resolved by the content manager.</summary>
    MissingMaterial,
    /// <summary>The material uses custom shader behavior that has no CPU ray equivalent.</summary>
    CustomShader,
    /// <summary>The material declares vertex displacement that cannot be reproduced on the CPU.</summary>
    VertexDisplacement,
    /// <summary>The blend mode is not opaque and cannot be represented as a ray surface.</summary>
    TransparentBlendMode,
    /// <summary>The material culls front faces, a mode not represented by the ray surface contract.</summary>
    UnsupportedCullMode,
    /// <summary>The base-color texture handle could not be resolved.</summary>
    MissingBaseColorTexture,
    /// <summary>The base-color texture is not a supported CPU alpha texture.</summary>
    UnsupportedBaseColorTexture,
    /// <summary>The instance requires deformation data that is unavailable for this extraction.</summary>
    MissingDeformation
}

namespace Aibou.Shaders;

/// <summary>Provides renderer-owned material surface resources to surface shader functions.</summary>
public static class SurfaceResources
{
    /// <summary>Samples the material's Custom0 texture at the specified UV coordinates.</summary>
    /// <param name="uv">Normalized texture coordinates.</param>
    /// <returns>The sampled texel.</returns>
    [ShaderExtern("AibouSampleCustom0Texture", "AibouSampleCustom0Texture")]
    public static Float4 SampleCustom0(Float2 uv) => default;
}

using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>
/// Declares the constant buffers, resources, and material texture helpers shared by every built-in scene pass, published as
/// the <c>Hlsl/Aibou/Bindings.hlsli</c> and <c>Wgsl/Aibou/Bindings.wgsli</c> include files.
/// </summary>
/// <remarks>
/// HLSL binds material, shadow, IBL, and probe textures through the bindless <see cref="BindlessTextures"/> table, while
/// WGSL binds one fixed texture per slot. Constant buffer layouts are identical in both languages and are verified against
/// the C# field layout by the shader generator.
/// </remarks>
[ShaderModule(HlslPath = "Hlsl/Aibou/Bindings.hlsli", WgslPath = "Wgsl/Aibou/Bindings.wgsli")]
internal static partial class BindingsModule
{
    /// <summary>The texture index that marks an unbound material texture slot.</summary>
    internal const uint InvalidTextureIndex = 0xFFFFFFFFu;

    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    internal static DrawConstants drawConst;

    [ConstantBuffer]
    [HlslBinding(1)]
    [WgslBinding(0, 1, HasDynamicOffset = true)]
    internal static FrameConstants frameConst;

    [HlslBinding(0)]
    [WgslBinding(0, 2, HasDynamicOffset = true)]
    internal static GpuStructuredBuffer<Float4x4> currBones;

    [HlslBinding(1)]
    [WgslBinding(0, 3, HasDynamicOffset = true)]
    internal static GpuStructuredBuffer<Float4x4> prevBones;

    [ConstantBuffer]
    [HlslBinding(2)]
    [WgslBinding(0, 4, HasDynamicOffset = true)]
    internal static LightingConstants lightingConst;

    [HlslBinding(0, 1)]
    internal static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [HlslBinding(0)]
    [WgslBinding(1, 1)]
    internal static GpuSampler linearWrap;

    [HlslBinding(1)]
    [WgslBinding(2, 3)]
    internal static GpuSampler linearClamp;

    [WgslBinding(1, 0)]
    internal static GpuTexture2D<Float4> baseColorTex;

    [WgslBinding(1, 2)]
    internal static GpuTexture2D<Float4> normalTex;

    [WgslBinding(1, 3)]
    internal static GpuTexture2D<Float4> metalRoughTex;

    [WgslBinding(1, 4)]
    internal static GpuTexture2D<Float4> emissiveTex;

    [WgslBinding(2, 0)]
    internal static GpuDepthTexture2D shadowMapTex;

    [WgslBinding(2, 1, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    internal static GpuSampler shadowSampler;

    [WgslBinding(2, 2)]
    internal static GpuTexture2D<Float4> iblAtlasTex;

    [WgslBinding(2, 4, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    internal static GpuTexture2D<Float4> giProbesTex;

    /// <summary>
    /// Samples the material texture whose index equals <paramref name="texIdx"/>, or returns white when the slot is unbound.
    /// </summary>
    /// <param name="texIdx">The bindless index of the material texture.</param>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    /// <remarks>
    /// WebGPU binds the four material textures to fixed slots, so every slot is sampled in uniform control flow and the
    /// texel whose material index matches <paramref name="texIdx"/> is selected afterwards.
    /// </remarks>
    internal static Float4 SampleMaterialTexture(uint texIdx, Float2 uv)
    {
        Float4 white = new Float4(1.0f);
        if (ShaderTarget.IsWgsl)
        {
            Float4 baseTexel = AibouSampleBaseColorTexture(uv);
            Float4 normalTexel = AibouSampleNormalTexture(uv);
            Float4 metalRoughTexel = AibouSampleMetalRoughTexture(uv);
            Float4 emissiveTexel = AibouSampleEmissiveTexture(uv);
            Float4 texel = baseTexel;
            texel = texIdx == drawConst.NormalTex ? normalTexel : texel;
            texel = texIdx == drawConst.MetalRoughTex ? metalRoughTexel : texel;
            texel = texIdx == drawConst.EmissiveTex ? emissiveTexel : texel;
            texel = texIdx == drawConst.BaseTex ? baseTexel : texel;
            return texIdx == InvalidTextureIndex ? white : texel;
        }
        else
        {
            if (texIdx == InvalidTextureIndex)
            {
                return white;
            }

            return BindlessTextures[ShaderMath.NonUniform(texIdx)].Sample(linearWrap, uv);
        }
    }

    /// <summary>Samples the material base color texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleBaseColorTexture(Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            Float4 texel = baseColorTex.Sample(linearWrap, uv);
            return drawConst.BaseTex == InvalidTextureIndex ? new Float4(1.0f) : texel;
        }
        else
        {
            return SampleMaterialTexture(drawConst.BaseTex, uv);
        }
    }

    /// <summary>Samples the material normal texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleNormalTexture(Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            Float4 texel = normalTex.Sample(linearWrap, uv);
            return drawConst.NormalTex == InvalidTextureIndex ? new Float4(1.0f) : texel;
        }
        else
        {
            return SampleMaterialTexture(drawConst.NormalTex, uv);
        }
    }

    /// <summary>Samples the material metallic-roughness texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleMetalRoughTexture(Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            Float4 texel = metalRoughTex.Sample(linearWrap, uv);
            return drawConst.MetalRoughTex == InvalidTextureIndex ? new Float4(1.0f) : texel;
        }
        else
        {
            return SampleMaterialTexture(drawConst.MetalRoughTex, uv);
        }
    }

    /// <summary>Samples the material emissive texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleEmissiveTexture(Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            Float4 texel = emissiveTex.Sample(linearWrap, uv);
            return drawConst.EmissiveTex == InvalidTextureIndex ? new Float4(1.0f) : texel;
        }
        else
        {
            return SampleMaterialTexture(drawConst.EmissiveTex, uv);
        }
    }

    /// <summary>One point or spot light in <see cref="FrameConstants.LocalLights"/>.</summary>
    internal struct LocalLightData
    {
        /// <summary>The world position (xyz) and range (w).</summary>
        public Float4 PositionAndRange;

        /// <summary>The linear color (rgb) and intensity (w).</summary>
        public Float4 ColorAndIntensity;

        /// <summary>The spot direction (xyz) and light type (w; greater than 0.5 for spot lights).</summary>
        public Float4 DirectionAndType;

        /// <summary>The cosines of the outer (x) and inner (y) spot cone angles.</summary>
        public Float4 SpotAngles;
    }

    /// <summary>Per-draw material constants.</summary>
    internal struct DrawConstants
    {
        /// <summary>The base color factor.</summary>
        public Float4 BaseColor;

        /// <summary>The emissive color times strength (rgb) and the alpha cutoff (a).</summary>
        public Float4 EmissiveCutoff;

        /// <summary>Metallic (x), roughness (y), normal scale (z), and occlusion strength (w).</summary>
        public Float4 Surface;

        /// <summary>Shade shift (x), toony (y), rim power (z), and outline width (w).</summary>
        public Float4 Npr;

        /// <summary>The toon shade color (rgb) and custom value 0 (a).</summary>
        public Float4 ShadeColor;

        /// <summary>The toon rim color (rgb) and custom value 1 (a).</summary>
        public Float4 RimColor;

        /// <summary>The bindless index of the base color texture.</summary>
        public uint BaseTex;

        /// <summary>The bindless index of the normal texture.</summary>
        public uint NormalTex;

        /// <summary>The bindless index of the emissive texture.</summary>
        public uint EmissiveTex;

        /// <summary>The bindless index of the metallic-roughness texture.</summary>
        public uint MetalRoughTex;

        /// <summary>The number of skinning bones.</summary>
        public uint BoneCount;

        /// <summary>The weight of morph target 0.</summary>
        public float Morph0;

        /// <summary>Per-draw flags.</summary>
        public uint DrawFlags;

        /// <summary>Reserved padding.</summary>
        public uint Reserved;
    }

    /// <summary>Per-frame camera, light, and local light constants.</summary>
    internal struct FrameConstants
    {
        /// <summary>The view-projection matrix.</summary>
        public Float4x4 ViewProj;

        /// <summary>The previous frame's view-projection matrix.</summary>
        public Float4x4 PrevViewProj;

        /// <summary>The directional light view-projection matrix.</summary>
        public Float4x4 LightViewProj;

        /// <summary>The object-to-world matrix.</summary>
        public Float4x4 World;

        /// <summary>The previous frame's object-to-world matrix.</summary>
        public Float4x4 PrevWorld;

        /// <summary>The camera world position.</summary>
        public Float4 CameraPos;

        /// <summary>The directional light direction.</summary>
        public Float4 LightDir;

        /// <summary>The directional light color (xyz) and intensity (w).</summary>
        public Float4 LightColor;

        /// <summary>The local light count (x), the no-motion-vectors flag (y), and the time in seconds (z).</summary>
        public Float4 LocalLightCounts;

        /// <summary>The local lights.</summary>
        [ArrayLength(16)]
        public GpuArray<LocalLightData> LocalLights;

        /// <summary>Custom material parameters referenced by shader graphs.</summary>
        [ArrayLength(4)]
        public GpuArray<Float4> MaterialCustom;
    }

    /// <summary>Cascaded shadow, sky, IBL, and probe GI constants.</summary>
    internal struct LightingConstants
    {
        /// <summary>The view-projection matrix of each shadow cascade.</summary>
        [ArrayLength(4)]
        public GpuArray<Float4x4> CascadeViewProj;

        /// <summary>The far view depth of each cascade.</summary>
        public Float4 CascadeSplits;

        /// <summary>The world-space texel size of each cascade.</summary>
        public Float4 CascadeTexelWorldSize;

        /// <summary>Atlas size (x), inverse atlas size (y), depth bias (z), and normal offset scale (w).</summary>
        public Float4 ShadowParams;

        /// <summary>The unit camera forward vector (xyz) and the cascade blend width (w).</summary>
        public Float4 CameraForward;

        /// <summary>The sky irradiance SH9 coefficients.</summary>
        [ArrayLength(9)]
        public GpuArray<Float4> SkySh9;

        /// <summary>Preetham Perez coefficient A.</summary>
        public Float4 PerezA;

        /// <summary>Preetham Perez coefficient B.</summary>
        public Float4 PerezB;

        /// <summary>Preetham Perez coefficient C.</summary>
        public Float4 PerezC;

        /// <summary>Preetham Perez coefficient D.</summary>
        public Float4 PerezD;

        /// <summary>Preetham Perez coefficient E.</summary>
        public Float4 PerezE;

        /// <summary>The zenith luminance and chromaticity (xyz) and the radiance scale (w).</summary>
        public Float4 ZenithYxy;

        /// <summary>The unit direction toward the sun (xyz) and the cosine of the sun angular radius (w).</summary>
        public Float4 SunToward;

        /// <summary>The linear ground radiance (xyz).</summary>
        public Float4 GroundRadiance;

        /// <summary>IBL mip count (x), IBL intensity (y), GI intensity (z), and sky intensity (w).</summary>
        public Float4 SkyParams;

        /// <summary>The probe grid minimum corner (xyz) and spacing (w).</summary>
        public Float4 GiGridOrigin;

        /// <summary>The probe grid dimensions (xyz) and inverse spacing (w).</summary>
        public Float4 GiGridDims;

        /// <summary>Shadow map (x), IBL atlas (y), and probe atlas (z) indices, and the feature flags (w).</summary>
        public UInt4 TexIndices;

        /// <summary>RSM albedo (x), normal (y), and position (z) indices, and the RSM size (w).</summary>
        public UInt4 RsmTexIndices;
    }
}

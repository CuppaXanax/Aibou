using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>
/// Declares the constant buffers, resources, and material texture helpers shared by every built-in scene pass, published as
/// the <c>Hlsl/Aibou/Bindings.hlsli</c> and <c>Wgsl/Aibou/Bindings.wgsli</c> include files.
/// </summary>
/// <remarks>
/// Bindless-capable backends lower texture fields with <c>BindlessIndexField</c> through an auto-declared bindless descriptor
/// table, while explicit-slot backends bind one fixed texture per slot. Constant buffer layouts are identical in both languages
/// and are verified against the C# field layout by the shader generator.
/// </remarks>
[ShaderModule("Aibou/Bindings")]
internal static partial class BindingsModule
{
    /// <summary>The texture index that marks an unbound material texture slot.</summary>
    internal const uint InvalidTextureIndex = 0xFFFFFFFFu;
    internal const uint VisibilityRemapDrawFlag = 0x80000000u;

    [ConstantBuffer]
    [PrivateWhenDefined("AIBOU_RAY_SURFACE")]
    [ShaderBinding(0, 0, Register = 0, DynamicOffset = true)]
    internal static DrawConstants drawConst;

    [ConstantBuffer]
    [ShaderBinding(0, 1, Register = 1, DynamicOffset = true)]
    internal static FrameConstants frameConst;

    [ShaderBinding(0, 2, Register = 0, DynamicOffset = true)]
    internal static GpuStructuredBuffer<Float4x4> currBones;

    [ShaderBinding(0, 3, Register = 1, DynamicOffset = true)]
    internal static GpuStructuredBuffer<Float4x4> prevBones;

    [ShaderBinding(0, 5, Register = 2)]
    internal static GpuStructuredBuffer<Float4> morphDeltas;

    [ShaderBinding(0, 6, Register = 3)]
    internal static GpuStructuredBuffer<Float4> smoothedNormals;

    [ShaderBinding(0, 7, Register = 4)]
    internal static GpuStructuredBuffer<ObjectData> objectData;

    [ShaderBinding(0, 8, Register = 5)]
    internal static GpuStructuredBuffer<uint> skinInfluenceData;

    [ShaderBinding(2, 14, Space = 4, BindlessIndexField = "drawConst.Reserved")]
    internal static GpuStructuredBuffer<uint> visibleObjectIndices;

    [ConstantBuffer]
    [ShaderBinding(0, 4, Register = 2, DynamicOffset = true)]
    internal static LightingConstants lightingConst;

    [ShaderBinding(1, 1, Register = 0)]
    internal static GpuSampler linearWrap;

    [ShaderBinding(2, 3, Register = 1)]
    internal static GpuSampler linearClamp;

    [ShaderBinding(1, 9, Register = 4)]
    internal static GpuSampler linearMirror;

    [ShaderBinding(1, 10, Register = 5, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    internal static GpuSampler pointMirror;

    [ShaderBinding(1, 11, Register = 3, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    internal static GpuSampler pointWrap;

    [ShaderBinding(1, 12, Register = 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    internal static GpuSampler pointClamp;

    [ShaderBinding(1, 0, BindlessIndexField = "drawConst.BaseTex")]
    internal static GpuTexture2D<Float4> baseColorTex;

    [ShaderBinding(1, 2, BindlessIndexField = "drawConst.NormalTex")]
    internal static GpuTexture2D<Float4> normalTex;

    [ShaderBinding(1, 3, BindlessIndexField = "drawConst.MetalRoughTex")]
    internal static GpuTexture2D<Float4> metalRoughTex;

    [ShaderBinding(1, 4, BindlessIndexField = "drawConst.EmissiveTex")]
    internal static GpuTexture2D<Float4> emissiveTex;

    [ShaderBinding(1, 5, BindlessIndexField = "drawConst.RampTex")]
    internal static GpuTexture2D<Float4> rampTex;

    [ShaderBinding(1, 6, BindlessIndexField = "drawConst.IlmTex")]
    internal static GpuTexture2D<Float4> ilmTex;

    [ShaderBinding(1, 7, BindlessIndexField = "drawConst.SdfFaceTex")]
    internal static GpuTexture2D<Float4> sdfFaceTex;

    [ShaderBinding(1, 8, BindlessIndexField = "drawConst.CustomTex0")]
    internal static GpuTexture2D<Float4> custom0Tex;

    [ShaderBinding(2, 0, BindlessIndexField = "lightingConst.TexIndices.x")]
    internal static GpuDepthTexture2D shadowMapTex;

    [ShaderBinding(2, 1, Register = 1, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    internal static GpuSampler shadowSampler;

    [ShaderBinding(2, 2, BindlessIndexField = "lightingConst.TexIndices.y")]
    internal static GpuTexture2D<Float4> iblAtlasTex;

    [ShaderBinding(2, 4, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "lightingConst.TexIndices.z")]
    internal static GpuTexture2D<Float4> giProbesTex;

    [ShaderBinding(2, 5, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "lightingConst.SceneDepthTex.x")]
    internal static GpuTexture2D<Float4> sceneDepthCopyTex;

    [ShaderBinding(2, 6, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "lightingConst.SceneDepthTex.y")]
    internal static GpuTexture2D<Float4> hairShadowMaskTex;

    [ShaderBinding(2, 7, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "lightingConst.SceneDepthTex.z")]
    internal static GpuTexture2D<Float4> sceneDepthNoHairTex;

    [ShaderBinding(2, 15, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "lightingConst.SceneDepthTex.w")]
    internal static GpuTexture2D<Float4> bakedLightmapTex;

    [ShaderBinding(2, 8, Space = 4, BindlessIndexField = "lightingConst.ClusterBuffers.x")]
    internal static GpuStructuredBuffer<LocalLightData> localLights;

    [ShaderBinding(2, 9, Space = 5, BindlessIndexField = "lightingConst.ClusterBuffers.y")]
    internal static GpuStructuredBuffer<UInt2> lightGrid;

    [ShaderBinding(2, 10, Space = 6, BindlessIndexField = "lightingConst.ClusterBuffers.z")]
    internal static GpuStructuredBuffer<uint> clusterLightIndices;

    [ShaderBinding(2, 11, Space = 7, BindlessIndexField = "lightingConst.ClusterBuffers.w")]
    internal static GpuStructuredBuffer<LocalShadowData> localShadowData;

    [ShaderBinding(2, 12, BindlessIndexField = "lightingConst.LocalShadowTex.x")]
    internal static GpuDepthTexture2D localShadowAtlas;

    [ShaderBinding(2, 13, Space = 8, BindlessIndexField = "lightingConst.LocalShadowTex.y")]
    internal static GpuStructuredBuffer<float> lightProfileData;

    /// <summary>Loads the nearest hair caster's linear view depth at view-local normalized coordinates.</summary>
    /// <param name="uv">Normalized coordinates in the current viewport.</param>
    /// <returns>Linear view depth in world units.</returns>
    internal static float SampleHairShadowDepth(Float2 uv)
    {
        Float4 viewport = frameConst.ViewportRect;
        Int3 pixel = new Int3(
            (int)ShaderMath.Clamp(viewport.x + uv.x * viewport.z, viewport.x, viewport.x + viewport.z - 1.0f),
            (int)ShaderMath.Clamp(viewport.y + uv.y * viewport.w, viewport.y, viewport.y + viewport.w - 1.0f), 0);
        return hairShadowMaskTex.Load(pixel).x;
    }

    /// <summary>Loads linear view depth at view-local normalized coordinates, or zero when no prepass is active.</summary>
    /// <param name="uv">Normalized coordinates within the active viewport.</param>
    /// <returns>Linear view depth in world units.</returns>
    internal static float SampleSceneDepth(Float2 uv)
    {
        if (lightingConst.SceneDepthTex.x == InvalidTextureIndex)
        {
            return 0.0f;
        }

        Float4 viewport = frameConst.ViewportRect;
        Int3 pixel = new Int3(
            (int)ShaderMath.Clamp(viewport.x + uv.x * viewport.z, viewport.x, viewport.x + viewport.z - 1.0f),
            (int)ShaderMath.Clamp(viewport.y + uv.y * viewport.w, viewport.y, viewport.y + viewport.w - 1.0f), 0);
        return sceneDepthCopyTex.Load(pixel).x;
    }

    /// <summary>Loads opaque linear depth excluding hair for the eye overlay.</summary>
    /// <param name="uv">Normalized coordinates within the active viewport.</param>
    /// <returns>Linear view depth in world units.</returns>
    internal static float SampleSceneDepthNoHair(Float2 uv)
    {
        if (lightingConst.SceneDepthTex.z == InvalidTextureIndex)
        {
            return 0.0f;
        }

        Float4 viewport = frameConst.ViewportRect;
        Int3 pixel = new Int3(
            (int)ShaderMath.Clamp(viewport.x + uv.x * viewport.z, viewport.x, viewport.x + viewport.z - 1.0f),
            (int)ShaderMath.Clamp(viewport.y + uv.y * viewport.w, viewport.y, viewport.y + viewport.w - 1.0f), 0);
        return sceneDepthNoHairTex.Load(pixel).x;
    }

    /// <summary>
    /// Samples the material texture whose index equals <paramref name="texIdx"/>, or returns white when the slot is unbound.
    /// </summary>
    /// <param name="texIdx">The bindless index of the material texture.</param>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 SampleMaterialTexture(uint texIdx, Float2 uv)
    {
        Float4 baseTexel = AibouSampleBaseColorTexture(uv);
        Float4 normalTexel = AibouSampleNormalTexture(uv);
        Float4 metalRoughTexel = AibouSampleMetalRoughTexture(uv);
        Float4 emissiveTexel = AibouSampleEmissiveTexture(uv);
        Float4 rampTexel = AibouSampleRampTexture(uv);
        Float4 ilmTexel = AibouSampleIlmTexture(uv);
        Float4 sdfFaceTexel = AibouSampleSdfFaceTexture(uv);
        Float4 custom0Texel = AibouSampleCustom0Texture(uv);
        Float4 texel = baseTexel;
        texel = texIdx == drawConst.NormalTex ? normalTexel : texel;
        texel = texIdx == drawConst.MetalRoughTex ? metalRoughTexel : texel;
        texel = texIdx == drawConst.EmissiveTex ? emissiveTexel : texel;
        texel = texIdx == drawConst.RampTex ? rampTexel : texel;
        texel = texIdx == drawConst.IlmTex ? ilmTexel : texel;
        texel = texIdx == drawConst.SdfFaceTex ? sdfFaceTexel : texel;
        texel = texIdx == drawConst.CustomTex0 ? custom0Texel : texel;
        texel = texIdx == drawConst.BaseTex ? baseTexel : texel;
        return texIdx == InvalidTextureIndex ? new Float4(1.0f) : texel;
    }

    /// <summary>Samples the material base color texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleBaseColorTexture(Float2 uv)
    {
        if (drawConst.BaseTex == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return baseColorTex.SampleLevel(linearWrap, uv, 0.0f);
        }
        else
        {
            return baseColorTex.Sample(linearWrap, uv);
        }
    }

    /// <summary>Samples the material normal texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleNormalTexture(Float2 uv)
    {
        if (drawConst.NormalTex == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return normalTex.SampleLevel(linearWrap, uv, 0.0f);
        }
        else
        {
            return normalTex.Sample(linearWrap, uv);
        }
    }

    /// <summary>Samples the material metallic-roughness texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleMetalRoughTexture(Float2 uv)
    {
        if (drawConst.MetalRoughTex == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return metalRoughTex.SampleLevel(linearWrap, uv, 0.0f);
        }
        else
        {
            return metalRoughTex.Sample(linearWrap, uv);
        }
    }

    /// <summary>Samples the material emissive texture, or returns white when it is unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleEmissiveTexture(Float2 uv)
    {
        if (drawConst.EmissiveTex == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return emissiveTex.SampleLevel(linearWrap, uv, 0.0f);
        }
        else
        {
            return emissiveTex.Sample(linearWrap, uv);
        }
    }

    /// <summary>Samples the toon ramp with a clamped sampler, or returns white when unbound.</summary>
    /// <param name="uv">The ramp coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleRampTexture(Float2 uv)
    {
        if (drawConst.RampTex == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        return rampTex.SampleLevel(linearClamp, uv, 0.0f);
    }

    /// <summary>Samples the illustration lighting map, or returns white when unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleIlmTexture(Float2 uv)
    {
        if (drawConst.IlmTex == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return ilmTex.SampleLevel(linearWrap, uv, 0.0f);
        }
        else
        {
            return ilmTex.Sample(linearWrap, uv);
        }
    }

    /// <summary>Samples the face shadow distance field, or returns white when unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleSdfFaceTexture(Float2 uv)
    {
        if (drawConst.SdfFaceTex == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return sdfFaceTex.SampleLevel(linearWrap, uv, 0.0f);
        }
        else
        {
            return sdfFaceTex.Sample(linearWrap, uv);
        }
    }

    /// <summary>Samples the custom material texture, or returns white when unbound.</summary>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled texel.</returns>
    internal static Float4 AibouSampleCustom0Texture(Float2 uv)
    {
        if (drawConst.CustomTex0 == InvalidTextureIndex)
        {
            return new Float4(1.0f);
        }

        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return custom0Tex.SampleLevel(linearWrap, uv, 0.0f);
        }
        else
        {
            return custom0Tex.Sample(linearWrap, uv);
        }
    }
    /// <summary>One point, spot, or area light in the per-frame local light buffer.</summary>
    internal struct LocalLightData
    {
        /// <summary>The world position (xyz) and range (w).</summary>
        public Float4 PositionAndRange;

        /// <summary>The linear color (rgb) and intensity (w).</summary>
        public Float4 ColorAndIntensity;

        /// <summary>The spot direction or area normal (xyz) and local-light type (w).</summary>
        public Float4 DirectionAndType;

        /// <summary>
        /// For spots: inner and outer cone cosines, shadow atlas slot, and bias. For points: the cube-shadow base slot in z.
        /// For areas: tangent in xyz and minimum distance in w.
        /// </summary>
        public Float4 SpotAngles;

        /// <summary>
        /// The light-link mask (x); for area lights, rectangle patch dimensions (y, z) and the LTC flag (w);
        /// for other lights, 1-based cookie and IES slots (y, z), with w reserved.
        /// </summary>
        public Float4 Controls;
    }

    /// <summary>Per-slot local spot-light shadow projection, atlas tile rectangle, and linear depth parameters.</summary>
    internal struct LocalShadowData
    {
        /// <summary>Light-space view-projection matrix.</summary>
        public Float4x4 ViewProj;

        /// <summary>Atlas tile UV offset (xy) and UV scale (zw).</summary>
        public Float4 AtlasRect;

        /// <summary>Linear depth and world-unit bias parameters: x=near, y=far, z=2*tan(fov/2)/tileSize, w=worldBias.</summary>
        public Float4 DepthParams;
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

        /// <summary>The bindless index of the toon ramp texture.</summary>
        public uint RampTex;

        /// <summary>The bindless index of the illustration lighting map.</summary>
        public uint IlmTex;

        /// <summary>The bindless index of the face SDF texture.</summary>
        public uint SdfFaceTex;

        /// <summary>The bindless index of the custom texture.</summary>
        public uint CustomTex0;

        /// <summary>The number of skinning bones.</summary>
        public uint BoneCount;

        /// <summary>The weight of morph target 0.</summary>
        public float Morph0;

        /// <summary>Per-draw flags.</summary>
        public uint DrawFlags;

        /// <summary>Number of active morph targets, or the visibility-remap descriptor index for remapped draws.</summary>
        public uint Reserved;

        /// <summary>The number of morph targets in the mesh.</summary>
        public uint MorphTargetCount;

        /// <summary>The number of vertices in each morph target.</summary>
        public uint MorphVertexCount;

        /// <summary>Index into the per-frame <c>objectData</c> structured buffer.</summary>
        public uint ObjectIndex;

        /// <summary>One for pre-deformed vertices carrying their previous position in Weights.xyz.</summary>
        public uint Padding1;
    }

    /// <summary>Per-view camera, light, viewport, and depth-cue constants.</summary>
    internal struct FrameConstants
    {
        /// <summary>The view-projection matrix.</summary>
        public Float4x4 ViewProj;

        /// <summary>The previous frame's view-projection matrix.</summary>
        public Float4x4 PrevViewProj;

        /// <summary>The directional light view-projection matrix.</summary>
        public Float4x4 LightViewProj;

        /// <summary>The camera world position.</summary>
        public Float4 CameraPos;

        /// <summary>The directional light direction.</summary>
        public Float4 LightDir;

        /// <summary>The directional light color (xyz) and intensity (w).</summary>
        public Float4 LightColor;

        /// <summary>The local light count (x), the no-motion-vectors flag (y), the current time (z), and the previous time (w).</summary>
        public Float4 LocalLightCounts;

        /// <summary>Inverse render-target dimensions (xy) and render-target dimensions (zw).</summary>
        public Float4 ScreenParams;

        /// <summary>Virtual viewport dimensions for vertex grid snapping.</summary>
        public Float4 VertexSnapResolution;

        /// <summary>Active viewport rectangle in render-target pixels.</summary>
        public Float4 ViewportRect;

        /// <summary>Per-vertex depth cue start and end distances in XY.</summary>
        public Float4 FogParams;

        /// <summary>The depth-cue target color in RGB.</summary>
        public Float4 FogColor;

        /// <summary>X enables clustering, Y packs reflection roughness, Z counts leading plain unshadowed point lights.</summary>
        public Float4 FrameOptions;
    }

    /// <summary>Per-object transform, custom material data, morph weights, and stylized rendering parameters.</summary>
    internal struct ObjectData
    {
        /// <summary>The object-to-world matrix.</summary>
        public Float4x4 World;

        /// <summary>The previous frame's object-to-world matrix.</summary>
        public Float4x4 PrevWorld;

        /// <summary>Custom material parameters referenced by shader graphs.</summary>
        [ArrayLength(4)]
        public GpuArray<Float4> MaterialCustom;

        /// <summary>Current morph weights 0-3.</summary>
        public Float4 MorphWeightsCurr0;

        /// <summary>Current morph weights 4-7.</summary>
        public Float4 MorphWeightsCurr1;

        /// <summary>Previous morph weights 0-3.</summary>
        public Float4 MorphWeightsPrev0;

        /// <summary>Previous morph weights 4-7.</summary>
        public Float4 MorphWeightsPrev1;

        /// <summary>Selected morph target indices 0-3.</summary>
        public UInt4 MorphIndices0;

        /// <summary>Selected morph target indices 4-7.</summary>
        public UInt4 MorphIndices1;

        /// <summary>Per-object head-bone forward direction.</summary>
        public Float4 HeadForward;

        /// <summary>Per-object head-bone right direction.</summary>
        public Float4 HeadRight;

        /// <summary>Hair highlight color (rgb) and outline lighting mix (w).</summary>
        public Float4 HairSpecColor;

        /// <summary>Outline ink color (rgb) and explicit-color indicator (w).</summary>
        public Float4 OutlineColor;

        /// <summary>Per-character SDF face light direction; zero uses sunlight. W marks an auxiliary skin stream.</summary>
        public Float4 FaceLightDirection;

        /// <summary>Depth-rim normal offset and threshold in XY, hair shadow offset and strength in ZW.</summary>
        public Float4 DepthRimParams;

        /// <summary>Maximum hair-shadow depth, eye-overlay opacity, eye occlusion bias, and minimum outline width in pixels.</summary>
        public Float4 HairOverlayParams;

        /// <summary>Toon subsurface scatter color (rgb) and band strength (w).</summary>
        public Float4 ToonSubsurfaceColor;

        /// <summary>Toon subsurface thickness, wrap, transmission strength, and transmission focus.</summary>
        public Float4 ToonSubsurfaceParams;

        /// <summary>Toon diffusion radii in millimetres (rgb) and profile falloff (w).</summary>
        public Float4 ToonSubsurfaceProfile;

        /// <summary>Toon unlit exposure and shade amount in XY, transmission entry depth and distortion in ZW.</summary>
        public Float4 ToonShadingParams;

        /// <summary>Number of active morph targets selected for this object.</summary>
        public uint ActiveMorphCount;

        /// <summary>Base matrix index into the frame's shared bone palette buffer.</summary>
        public uint BoneBaseIndex;

        /// <summary>Number of active bones for this object's skeleton (0 when unskinned).</summary>
        public uint BoneCount;

        /// <summary>First continuation record after the eight inline morphs in the same object buffer.</summary>
        public uint MorphPageBase;

        /// <summary>Nonzero when the previous rendered frame contains valid motion history for this object.</summary>
        public uint HasMotionHistory;

        /// <summary>Local-light link mask; zero receives all local lights.</summary>
        public uint MotionHistoryPadding0;

        /// <summary>Character shadow tint and weight packed as RGBA8.</summary>
        public uint MotionHistoryPadding1;

        /// <summary>Bit zero selects UV2 baked lightmap reception.</summary>
        public uint MotionHistoryPadding2;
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

        /// <summary>Linear scene depth bindless index in x; max value when disabled.</summary>
        public UInt4 SceneDepthTex;

        /// <summary>Logarithmic cluster Z parameters: x=sliceScale, y=sliceBias, z=clusterNear, w=clusterFar.</summary>
        public Float4 ClusterZParams;

        /// <summary>Cluster grid dimensions (xyz) and active local light count (w).</summary>
        public UInt4 ClusterDims;

        /// <summary>Bindless structured buffer indices: x=localLights, y=lightGrid, z=clusterLightIndices, w=localShadowData.</summary>
        public UInt4 ClusterBuffers;

        /// <summary>Local shadow atlas parameters: x=atlasSize, y=1/atlasSize, z=defaultBias, w=activeShadowCount.</summary>
        public Float4 LocalShadowParams;

        /// <summary>Bindless local shadow atlas depth texture index in x; max value disables local shadows.</summary>
        public UInt4 LocalShadowTex;
    }
}

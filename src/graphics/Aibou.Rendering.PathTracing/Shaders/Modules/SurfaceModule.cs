using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>
/// Declares the material surface contract shared by every scene pass and every generated shader graph surface, published as
/// the <c>Hlsl/Aibou/Surface.hlsli</c> and <c>Wgsl/Aibou/Surface.wgsli</c> include files.
/// </summary>
/// <remarks>
/// A surface implementation provides <see cref="EvaluateSurface"/>; scene passes call it after the vertex factory and before
/// the lighting model selected by the shading permutation.
/// </remarks>
[ShaderModule("Aibou/Surface")]
internal static partial class SurfaceModule
{
    /// <summary>
    /// Copies the per-draw material constants into a <see cref="MaterialGpuParams"/> value.
    /// </summary>
    /// <returns>The material parameters of the current draw.</returns>
    internal static MaterialGpuParams LoadMaterialGpuParams()
    {
        MaterialGpuParams m = default;
        m.BaseColor = drawConst.BaseColor;
        m.EmissiveCutoff = drawConst.EmissiveCutoff;
        m.Surface = drawConst.Surface;
        m.Npr = drawConst.Npr;
        m.ShadeColor = drawConst.ShadeColor;
        m.RimColor = drawConst.RimColor;
        m.BaseTex = drawConst.BaseTex;
        m.NormalTex = drawConst.NormalTex;
        m.EmissiveTex = drawConst.EmissiveTex;
        m.MetalRoughTex = drawConst.MetalRoughTex;
        m.RampTex = drawConst.RampTex;
        m.IlmTex = drawConst.IlmTex;
        m.SdfFaceTex = drawConst.SdfFaceTex;
        m.CustomTex0 = drawConst.CustomTex0;
        return m;
    }

    /// <summary>
    /// Builds the surface output implied by the material constants alone, without any texture or graph contribution.
    /// </summary>
    /// <param name="i">The surface input.</param>
    /// <returns>The default surface output.</returns>
    internal static SurfaceOutput DefaultSurfaceOutput(SurfaceInput i)
    {
        SurfaceOutput s = default;
        s.BaseColor = i.Material.BaseColor.xyz;
        s.Alpha = i.Material.BaseColor.w;
        s.Normal = Normalize(i.WorldNormal);
        s.Metallic = Saturate(i.Material.Surface.x);
        s.Roughness = Clamp(i.Material.Surface.y, 0.04f, 1.0f);
        s.Occlusion = Saturate(i.Material.Surface.w > 0.0f ? i.Material.Surface.w : 1.0f);
        s.Emissive = new Float3(0.0f);
        s.ShadeColor = i.Material.ShadeColor.xyz;
        s.RimColor = i.Material.RimColor.xyz;
        return s;
    }

    /// <summary>
    /// Perturbs a world-space normal by the material normal map when the <c>AIBOU_NORMAL_MAP</c> permutation is enabled.
    /// </summary>
    /// <param name="i">The surface input.</param>
    /// <param name="worldN">The interpolated world-space normal.</param>
    /// <returns>The normalized, perturbed world-space normal.</returns>
    internal static Float3 ApplyNormalMap(SurfaceInput i, Float3 worldN)
    {
        if (ShaderDefines.IsDefined("AIBOU_NORMAL_MAP"))
        {
            if (i.Material.NormalTex != InvalidTextureIndex)
            {
                Float3 nTs = SampleMaterialTexture(i.Material.NormalTex, i.TexCoord).xyz * 2.0f - new Float3(1.0f);
                float scale = i.Material.Surface.z > 0.0f ? i.Material.Surface.z : 1.0f;
                nTs = new Float3(nTs.xy * scale, nTs.z);
                Float3 n = Normalize(worldN);
                Float3 t = Normalize(i.WorldTangent.xyz - n * Dot(n, i.WorldTangent.xyz));
                Float3 b = Cross(n, t) * (i.WorldTangent.w < 0.0f ? -1.0f : 1.0f);
                return Normalize(t * nTs.x + b * nTs.y + n * nTs.z);
            }
        }

        return Normalize(worldN);
    }

    /// <summary>
    /// Evaluates the material surface. The implementation is supplied by the generated shader graph surface that a scene
    /// pass includes through the <c>AibouSurface</c> virtual include.
    /// </summary>
    /// <param name="i">The surface input.</param>
    /// <returns>The surface output.</returns>
    [ShaderExtern("EvaluateSurface", "EvaluateSurface")]
    internal static SurfaceOutput EvaluateSurface(SurfaceInput i) => DefaultSurfaceOutput(i);

    /// <summary>Evaluates the optional custom lighting stage supplied by a shader graph.</summary>
    [ShaderExtern("EvaluateCustomLighting", "EvaluateCustomLighting")]
    internal static CustomLightingResult EvaluateCustomLighting(SurfaceOutput s, SurfaceInput i, Float3 v, Float3 l, float shadowFactor) => default;

    /// <summary>The direct and indirect radiance returned by a custom lighting graph.</summary>
    internal struct CustomLightingResult
    {
        /// <summary>The direct radiance.</summary>
        public Float3 DirectColor;
        /// <summary>The indirect radiance.</summary>
        public Float3 IndirectColor;
    }

    /// <summary>The material constants of a draw, copied from <see cref="BindingsModule.DrawConstants"/>.</summary>
    internal struct MaterialGpuParams
    {
        /// <summary>The base color factor.</summary>
        public Float4 BaseColor;

        /// <summary>The emissive color (rgb) and alpha cutoff (a).</summary>
        public Float4 EmissiveCutoff;

        /// <summary>Metallic (x), roughness (y), normal scale (z), and occlusion strength (w).</summary>
        public Float4 Surface;

        /// <summary>Toon shading parameters.</summary>
        public Float4 Npr;

        /// <summary>The toon shade color.</summary>
        public Float4 ShadeColor;

        /// <summary>The toon rim color.</summary>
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
    }

    /// <summary>The interpolated geometry and material data passed to <see cref="EvaluateSurface"/>.</summary>
    internal struct SurfaceInput
    {
        /// <summary>The world-space position.</summary>
        public Float3 WorldPos;

        /// <summary>The object-space mesh position before morphing and vertex modification.</summary>
        public Float3 RestPosition;

        /// <summary>The object-space position after morphing and vertex modification, before skinning.</summary>
        public Float3 ObjectPosition;

        /// <summary>The object-space mesh normal before morphing and skinning.</summary>
        public Float3 RestNormal;

        /// <summary>The world-space normal.</summary>
        public Float3 WorldNormal;

        /// <summary>The world-space tangent (xyz) and bitangent sign (w).</summary>
        public Float4 WorldTangent;

        /// <summary>The primary texture coordinate.</summary>
        public Float2 TexCoord;

        /// <summary>Primary texture coordinate interpolated affinely.</summary>
        public Float2 AffineTexCoord;

        /// <summary>The secondary texture coordinate.</summary>
        public Float2 TexCoord1;

        /// <summary>The vertex color.</summary>
        public Float4 VertexColor;

        /// <summary>The unit direction from the surface toward the camera.</summary>
        public Float3 ViewDir;

        /// <summary>The screen-space position.</summary>
        public Float4 ScreenPos;

        /// <summary>The material constants.</summary>
        public MaterialGpuParams Material;

        /// <summary>The resolved index into the per-frame <c>objectData</c> structured buffer.</summary>
        public uint ObjectIndex;
    }

    /// <summary>The shading inputs produced by <see cref="EvaluateSurface"/>.</summary>
    internal struct SurfaceOutput
    {
        /// <summary>The linear base color.</summary>
        public Float3 BaseColor;

        /// <summary>The opacity.</summary>
        public float Alpha;

        /// <summary>The world-space shading normal.</summary>
        public Float3 Normal;

        /// <summary>The metalness.</summary>
        public float Metallic;

        /// <summary>The perceptual roughness.</summary>
        public float Roughness;

        /// <summary>The ambient occlusion.</summary>
        public float Occlusion;

        /// <summary>The emitted radiance.</summary>
        public Float3 Emissive;

        /// <summary>The toon shade color.</summary>
        public Float3 ShadeColor;

        /// <summary>The toon rim color.</summary>
        public Float3 RimColor;
    }
}

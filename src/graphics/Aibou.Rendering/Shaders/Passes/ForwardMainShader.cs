using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.CoverageModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.CsmModule;
using static Aibou.Rendering.Shaders.Modules.SurfaceModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Rendering.Shaders.Passes.ForwardShadingModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Opaque forward scene pass template: vertex factory, material surface, cascaded shadows, and the lighting model selected
/// by the shading permutation, writing HDR color, motion vectors, indirect light, and normal-depth to four render targets.
/// </summary>
/// <remarks>
/// The generated source is a template that <see cref="ShaderVariantCache"/> preprocesses with the material permutation
/// defines and the <c>AibouSurface</c> virtual include that supplies <c>EvaluateSurface</c>.
/// </remarks>
[AibouShader("ForwardMain", LogicalPath = "Passes/ForwardMain", Template = true)]
[ShaderInclude("AibouSurface", IsSystem = true)]
[ShaderInclude("AibouSurfaceModule", IsSystem = true)]
internal static partial class ForwardMainShader
{
    /// <summary>
    /// Transforms a mesh vertex with the shared vertex factory.
    /// </summary>
    /// <param name="input">The vertex attributes.</param>
    /// <param name="vertexId">The index into the morph delta buffer.</param>
    /// <param name="instanceId">The zero-based instance index within the draw call.</param>
    /// <returns>The scene interpolants.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VSOutput MainVS(VSInput input, [SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        return EvaluateVisibilityVertexFactory(input, vertexId, instanceId);
    }

    /// <summary>
    /// Shades an opaque scene fragment.
    /// </summary>
    /// <param name="input">The scene interpolants.</param>
    /// <param name="isFrontFace">Whether the fragment belongs to a front-facing triangle.</param>
    /// <returns>The four render target outputs.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    public static PSOutput MainPS(VSOutput input, [SvIsFrontFace] bool isFrontFace)
    {
        SurfaceInput si = BuildSurfaceInput(input, isFrontFace);
        SurfaceOutput s = EvaluateSurface(si);
        s.Alpha = ApplyCoverageCutout(input.TexCoord, s.Alpha);
        Float3 n = Normalize(s.Normal);
        Float3 l = Normalize(-frameConst.LightDir.xyz);
        float viewDepth = Max(Dot(input.WorldPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz), 0.001f);
        float shadowFactor = SampleShadowCascade(input.WorldPos, n, viewDepth);
        ShadeSurface(s, si, si.ViewDir, l, shadowFactor, out Float3 directColor, out Float3 indirectColor);
        bool deferredStandardPbr = false;
        if (ShaderDefines.IsDefined("AIBOU_DEFERRED"))
        {
            if (ShaderDefines.IsDefined("AIBOU_STANDARD_PBR"))
            {
                if (!ShaderDefines.IsDefined("AIBOU_LIGHT_EVALUATOR"))
                {
                    if (!ShaderDefines.IsDefined("AIBOU_SURFACE_LIGHTING"))
                    {
                        deferredStandardPbr = true;
                    }
                }
            }
        }
        if (deferredStandardPbr)
        {
            directColor = s.Emissive;
            indirectColor = new Float3(0.0f);
        }
        PSOutput o = default;
        float fog = Saturate(input.FogFactor);
        o.HdrColor = new Float4(Lerp(directColor, frameConst.FogColor.xyz, fog), s.Alpha);
        o.IndirectColor = new Float4(indirectColor * (1.0f - fog), (drawConst.DrawFlags & 1u) != 0u ? -shadowFactor - 0.001f : shadowFactor);
        // Keep the outline exclusion threshold (length 1.5) between the two roughness bands.
        float normalScale = (drawConst.DrawFlags & (1u << 6)) != 0u ? 2.0f : 1.0f;
        normalScale += frameConst.FrameOptions.y * Saturate(s.Roughness) * 0.25f;
        o.NormalDepth = new Float4(n * normalScale, viewDepth);
        if (ShaderDefines.IsDefined("AIBOU_DEFERRED"))
        {
            if (deferredStandardPbr)
            {
                o.BaseMetal = new Float4(s.BaseColor, Saturate(s.Metallic));
                o.ViewRoughness = new Float4(si.TexCoord1, Clamp(s.Roughness, 0.04f, 1.0f), Saturate(s.Occlusion));
                o.Incident = new Float4((float)si.ObjectIndex, fog, 0.0f, 1.0f);
            }
        }
        if (frameConst.LocalLightCounts.y > 0.5f)
        {
            o.MotionVector = new Float2(0.0f);
        }
        else
        {
            Float2 currNdc = input.CurrClip.xy / Max(Abs(input.CurrClip.w), 0.0001f);
            Float2 prevNdc = input.PrevClip.xy / Max(Abs(input.PrevClip.w), 0.0001f);
            o.MotionVector = (currNdc - prevNdc) * 0.5f;
        }

        return o;
    }

    /// <summary>The render target outputs of the opaque forward pass.</summary>
    internal struct PSOutput
    {
        /// <summary>The direct HDR color (rgb) and opacity (a).</summary>
        [SvTarget(0)]
        public Float4 HdrColor;

        /// <summary>The screen-space motion vector in NDC units.</summary>
        [SvTarget(1)]
        public Float2 MotionVector;

        /// <summary>The indirect radiance (rgb) and shadow factor (a).</summary>
        [SvTarget(2)]
        public Float4 IndirectColor;

        /// <summary>The world-space normal (xyz) and linear view depth (w).</summary>
        [SvTarget(3)]
        public Float4 NormalDepth;

        [IfDefined("AIBOU_DEFERRED"), SvTarget(4)]
        public Float4 BaseMetal;

        [IfDefined("AIBOU_DEFERRED"), SvTarget(5)]
        public Float4 ViewRoughness;

        [IfDefined("AIBOU_DEFERRED"), SvTarget(6)]
        public Float4 Incident;
    }
}
using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.CsmModule;
using static Aibou.Rendering.Shaders.Modules.CoverageModule;
using static Aibou.Rendering.Shaders.Modules.SurfaceModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Rendering.Shaders.Passes.ForwardShadingModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Alpha-blended forward scene pass template: shades a fragment like <see cref="ForwardMainShader"/> and writes the combined
/// direct and indirect radiance with the surface opacity to a single render target.
/// </summary>
[AibouShader("Transparent", LogicalPath = "Passes/Transparent", Template = true)]
[ShaderInclude("AibouSurface", IsSystem = true)]
[ShaderInclude("AibouSurfaceModule", IsSystem = true)]
internal static partial class TransparentShader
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
        return EvaluateVertexFactory(input, vertexId, instanceId);
    }

    /// <summary>
    /// Shades a transparent scene fragment.
    /// </summary>
    /// <param name="input">The scene interpolants.</param>
    /// <param name="isFrontFace">Whether the fragment belongs to a front-facing triangle.</param>
    /// <returns>The premultiplication-free radiance (rgb) and opacity (a).</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 TransparentPS(VSOutput input, [SvIsFrontFace] bool isFrontFace)
    {
        SurfaceInput si = BuildSurfaceInput(input, isFrontFace);
        SurfaceOutput s = EvaluateSurface(si);
        s.Alpha = ApplyCoverageCutout(input.TexCoord, s.Alpha);
        Float3 n = Normalize(s.Normal);
        Float3 l = Normalize(-frameConst.LightDir.xyz);
        float viewDepth = Max(Dot(input.WorldPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz), 0.001f);
        float shadowFactor = SampleShadowCascade(input.WorldPos, n, viewDepth);
        ShadeSurface(s, si, si.ViewDir, l, shadowFactor, out Float3 directColor, out Float3 indirectColor);
        ObjectData obj = objectData[input.ObjectIndex];
        float alpha = (drawConst.DrawFlags & (1u << 11)) != 0u
            ? s.Alpha * Saturate(obj.HairOverlayParams.y) : s.Alpha;
        if ((drawConst.DrawFlags & (1u << 11)) != 0u)
        {
            Float3 headForward = Normalize(obj.HeadForward.xyz);
            Float3 viewDir = Normalize(frameConst.CameraPos.xyz - input.WorldPos);
            float frontFade = Smoothstep(0.0f, 0.25f, Dot(headForward, viewDir));
            if (frontFade <= 0.001f)
            {
                Discard();
            }

            alpha *= frontFade;
            if (lightingConst.SceneDepthTex.z != InvalidTextureIndex)
            {
                Float2 screenUv = (input.Position.xy - frameConst.ViewportRect.xy) / frameConst.ViewportRect.zw;
                float sceneDepth = SampleSceneDepthNoHair(screenUv);
                if (viewDepth > sceneDepth + obj.HairOverlayParams.z)
                {
                    Discard();
                }
            }
        }
        return new Float4(Lerp(directColor + indirectColor, frameConst.FogColor.xyz,
            Saturate(input.FogFactor)), alpha);
    }
}

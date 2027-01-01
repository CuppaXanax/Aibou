using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LocalLightsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.MToonModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.PbrModule;
using static Aibou.Rendering.Shaders.Modules.SurfaceModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Shared fragment helpers of the <see cref="ForwardMainShader"/> and <see cref="TransparentShader"/> scene passes, flattened
/// into each pass that calls them.
/// </summary>
[ShaderModule]
internal static partial class ForwardShadingModule
{
    [ShaderExtern("EvaluateSurfaceLighting", "EvaluateSurfaceLighting")]
    internal static Float3 EvaluateSurfaceLighting(SurfaceOutput s, SurfaceInput i, Float3 v, Float3 l,
        Float3 color, float shadow, Float3 ambient, Float3 localLights) => default;

    /// <summary>
    /// Builds the surface input of a scene fragment, flipping the normal of back faces in the <c>AIBOU_DOUBLE_SIDED</c>
    /// permutation.
    /// </summary>
    /// <param name="input">The scene interpolants.</param>
    /// <param name="isFrontFace">Whether the fragment belongs to a front-facing triangle.</param>
    /// <returns>The surface input.</returns>
    internal static SurfaceInput BuildSurfaceInput(VSOutput input, bool isFrontFace)
    {
        SurfaceInput si = default;
        si.WorldPos = input.WorldPos;
        si.RestPosition = input.RestPosition;
        si.ObjectPosition = input.ObjectPosition;
        si.RestNormal = input.RestNormal;
        si.WorldNormal = Normalize(input.WorldNormal);
        if (ShaderDefines.IsDefined("AIBOU_DOUBLE_SIDED"))
        {
            si.WorldNormal = isFrontFace ? si.WorldNormal : -si.WorldNormal;
        }

        si.WorldTangent = input.WorldTangent;
        si.TexCoord = input.TexCoord;
        si.AffineTexCoord = input.AffineTexCoord;
        si.TexCoord1 = input.TexCoord1;
        si.VertexColor = input.Color;
        si.ViewDir = Normalize(frameConst.CameraPos.xyz - input.WorldPos);
        si.ScreenPos = input.Position;
        si.Material = LoadMaterialGpuParams();
        si.ObjectIndex = input.ObjectIndex;
        return si;
    }

    /// <summary>
    /// Discards the fragment when its alpha falls below the material cutoff in the <c>AIBOU_ALPHA_TEST</c> permutation.
    /// </summary>
    /// <param name="alpha">The surface opacity.</param>
    internal static void ApplyAlphaTest(float alpha)
    {
        if (ShaderDefines.IsDefined("AIBOU_ALPHA_TEST"))
        {
            if (drawConst.EmissiveCutoff.w > 0.001f && alpha < drawConst.EmissiveCutoff.w)
            {
                Discard();
            }
        }
    }

    /// <summary>
    /// Shades a surface with the lighting model selected by the <c>AIBOU_SHADING_UNLIT</c> and <c>AIBOU_SHADING_MTOON</c>
    /// permutations, defaulting to the physically based model.
    /// </summary>
    /// <param name="s">The surface output.</param>
    /// <param name="si">The surface input geometry and UV attributes.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the directional light.</param>
    /// <param name="shadowFactor">The directional light visibility.</param>
    /// <param name="directColor">When this method returns, contains the direct radiance.</param>
    /// <param name="indirectColor">When this method returns, contains the indirect radiance.</param>
    internal static void ShadeSurface(SurfaceOutput s, SurfaceInput si, Float3 v, Float3 l, float shadowFactor, out Float3 directColor, out Float3 indirectColor)
    {
        if (ShaderDefines.IsDefined("AIBOU_SURFACE_LIGHTING"))
        {
            Float3 ambient = EvaluateReceiverIrradiance(si.WorldPos, s.Normal, si.TexCoord1, si.ObjectIndex);
            Float3 local = EvaluateLocalLights(si.WorldPos, s.Normal, v, s.BaseColor, s.Metallic, s.Roughness, si.ObjectIndex);
            directColor = EvaluateSurfaceLighting(s, si, v, l, frameConst.LightColor.xyz * frameConst.LightColor.w, shadowFactor, ambient, local);
            indirectColor = new Float3(0.0f);
        }
        else if (ShaderDefines.IsDefined("AIBOU_SHADING_UNLIT"))
        {
            directColor = s.BaseColor + s.Emissive;
            indirectColor = new Float3(0.0f);
        }
        else if (ShaderDefines.IsDefined("AIBOU_SHADING_MTOON"))
        {
            if (ToonLightingMode() == 1u)
            {
                ShadeMToonUnlitSurface(s, si, v, out directColor, out indirectColor);
            }
            else
            {
                ShadeMToonSurface(s, si, v, l, shadowFactor, out directColor, out indirectColor);
            }
        }
        else if (ShaderDefines.IsDefined("AIBOU_SHADING_CUSTOM"))
        {
            CustomLightingResult lighting = EvaluateCustomLighting(s, si, v, l, shadowFactor);
            directColor = lighting.DirectColor;
            indirectColor = lighting.IndirectColor;
        }
        else
        {
            ShadePbrSurface(s, si.WorldPos, si.WorldTangent.xyz, si.TexCoord, si.TexCoord1, si.ObjectIndex, v, l, shadowFactor, out directColor, out indirectColor);
        }
    }
}

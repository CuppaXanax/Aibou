using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.CsmModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.LocalLightsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.PbrModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.ToonSubsurfaceModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.SurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// Declares the MToon-style toon lighting model, published as the <c>Hlsl/Aibou/Lighting/MToon.hlsli</c> and
/// <c>Wgsl/Aibou/Lighting/MToon.wgsli</c> include files.
/// </summary>
/// <remarks>
/// The terminator is remapped by the shade shift and toony factors, and the shade color fills the unlit side instead of
/// black. Both the lit and the shade colors respond to the scene light, the sky irradiance, and probe GI.
/// </remarks>
[ShaderModule("Aibou/Lighting/MToon")]
internal static partial class MToonModule
{
    private const uint HairHighlightFlag = 1u << 1;
    private const uint CrispRimFlag = 1u << 2;
    private const uint ThresholdShadowsFlag = 1u << 3;
    private const uint ToonLocalLightsFlag = 1u << 4;
    private const uint FlatAmbientFlag = 1u << 5;
    private const uint ReceiveHairShadowFlag = 1u << 10;
    private const uint GuiltyGearLayout = 1u << 8;
    private const uint IlmLayoutMask = 3u << 8;
    private const uint ToonLightingMask = 3u << 12;
    private const uint ToonSubsurfaceMode = 2u;
    private const uint ToonSubsurfaceProfileMode = 3u;

    /// <summary>The per-invocation draw flag that marks a ray-traced surface as visible in the camera depth buffers.</summary>
    internal const uint CameraSurfaceFlag = 1u << 31;

    // The depth buffers describe the camera view, so surfaces found by secondary rays use the geometric rim instead.
    private static bool HasScreenSpaceDepth()
    {
        if (ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            return (drawConst.DrawFlags & CameraSurfaceFlag) != 0u;
        }
        else
        {
            return true;
        }
    }

    /// <summary>
    /// Returns the <c>MaterialToonLighting</c> mode stored in the draw flags.
    /// </summary>
    /// <returns>0 lit, 1 unlit, 2 subsurface, or 3 subsurface profile.</returns>
    internal static uint ToonLightingMode()
    {
        if (ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
        {
            return 0u;
        }
        else
        {
            return (drawConst.DrawFlags & ToonLightingMask) >> 12;
        }
    }

    /// <summary>
    /// Shades a surface with the toon colors keyed to the view direction, ignoring every scene light, shadow, and ambient term.
    /// </summary>
    /// <param name="s">The surface output.</param>
    /// <param name="si">The interpolated material and geometry inputs.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="directColor">When this method returns, contains the exposed toon color and emission.</param>
    /// <param name="indirectColor">When this method returns, contains zero.</param>
    internal static void ShadeMToonUnlitSurface(SurfaceOutput s, SurfaceInput si, Float3 v, out Float3 directColor, out Float3 indirectColor)
    {
        uint extra = objectData[si.ObjectIndex].ExtraIndex;
        float key = ToonStep(Dot(Normalize(s.Normal), v) * 2.0f - 1.0f, drawConst.Npr.x, Clamp(drawConst.Npr.y, 0.01f, 0.99f));
        Float3 banded = Lerp(s.ShadeColor, s.BaseColor, key);
        directColor = Lerp(s.BaseColor, banded, Saturate(LoadToonShadingParams(extra).y)) * Max(LoadToonShadingParams(extra).x, 0.0f) + s.Emissive;
        indirectColor = new Float3(0.0f);
    }

    /// <summary>
    /// Shades a surface with the toon model, splitting the result into direct and indirect radiance.
    /// </summary>
    /// <param name="s">The surface output.</param>
    /// <param name="si">The interpolated material and geometry inputs.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the directional light.</param>
    /// <param name="shadowFactor">The directional light visibility.</param>
    /// <param name="directColor">When this method returns, contains the direct, rim, and emitted radiance.</param>
    /// <param name="indirectColor">When this method returns, contains the ambient radiance.</param>
    internal static void ShadeMToonSurface(SurfaceOutput s, SurfaceInput si, Float3 v, Float3 l, float shadowFactor, out Float3 directColor, out Float3 indirectColor)
    {
        uint extra = 0u;
        Float3 n = Normalize(s.Normal);
        float nDotL = Dot(n, l);
        float nDotV = Saturate(Dot(n, v));
        float shift = drawConst.Npr.x;
        float toony = Clamp(drawConst.Npr.y, 0.01f, 0.99f);
        Float4 ilm = new Float4(1.0f);
        if (!ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
        {
            if (drawConst.IlmTex != InvalidTextureIndex)
            {
                ilm = AibouSampleIlmTexture(si.TexCoord);
                nDotL += (ilm.y - 0.5f) * 2.0f;
            }
            if (drawConst.SdfFaceTex != InvalidTextureIndex)
            {
                extra = objectData[si.ObjectIndex].ExtraIndex;
                Float3 headForward = LoadHeadForward(extra).xyz;
                headForward = Dot(headForward, headForward) > 0.0001f ? Normalize(headForward) : new Float3(0.0f, 0.0f, 1.0f);
                Float3 headRight = LoadHeadRight(extra).xyz;
                headRight = Dot(headRight, headRight) > 0.0001f ? Normalize(headRight) : new Float3(1.0f, 0.0f, 0.0f);
                Float3 up = Cross(headForward, headRight);
                up = Dot(up, up) > 0.0001f ? Normalize(up) : new Float3(0.0f, 1.0f, 0.0f);
                Float3 faceLight = LoadFaceLightDirection(extra).xyz;
                faceLight = Dot(faceLight, faceLight) > 0.0001f ? Normalize(faceLight) : l;
                Float3 horizontalLight = faceLight - up * Dot(faceLight, up);
                horizontalLight = Dot(horizontalLight, horizontalLight) > 0.0001f ? Normalize(horizontalLight) : headForward;
                float side = Dot(horizontalLight, headRight);
                Float2 faceUv = new Float2(side < 0.0f ? 1.0f - si.TexCoord.x : si.TexCoord.x, si.TexCoord.y);
                float sdf = AibouSampleSdfFaceTexture(faceUv).x;
                float horizontal = Saturate((Dot(horizontalLight, headForward) + 1.0f) * 0.5f);
                nDotL = Smoothstep(sdf - 0.01f, sdf + 0.01f, horizontal) * 2.0f - 1.0f;
            }
        }
        bool thresholdShadow = (drawConst.DrawFlags & ThresholdShadowsFlag) != 0u;
        if (!ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
        {
            if (toony > 0.5f && (drawConst.RampTex != InvalidTextureIndex ||
                drawConst.IlmTex != InvalidTextureIndex || drawConst.SdfFaceTex != InvalidTextureIndex))
            {
                thresholdShadow = true;
            }
        }
        if (thresholdShadow)
        {
            float sfFeather = Max(1.0f - toony, 0.01f);
            shadowFactor = Smoothstep(0.5f - sfFeather * 0.5f, 0.5f + sfFeather * 0.5f, shadowFactor);
        }
        float litFactor = Smoothstep(shift - (1.0f - toony), shift + (1.0f - toony), nDotL) * shadowFactor;
        Float3 radiance = frameConst.LightColor.xyz * frameConst.LightColor.w;
        float hairShadow = 1.0f;
        if (!ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
        {
            if ((drawConst.DrawFlags & ReceiveHairShadowFlag) != 0u && HasScreenSpaceDepth() &&
                lightingConst.SceneDepthTex.y != InvalidTextureIndex)
            {
                extra = objectData[si.ObjectIndex].ExtraIndex;
                float viewDepth = Max(Dot(si.WorldPos - frameConst.CameraPos.xyz,
                    lightingConst.CameraForward.xyz), 0.001f);
                Float4 hairClip = Mul(new Float4(si.WorldPos + l * LoadDepthRimParams(extra).z, 1.0f), frameConst.ViewProj);
                Float2 hairUv = new Float2(
                    hairClip.x / Max(Abs(hairClip.w), 0.0001f) * 0.5f + 0.5f,
                    0.5f - hairClip.y / Max(Abs(hairClip.w), 0.0001f) * 0.5f);
                if (hairUv.x >= 0.0f && hairUv.x < 1.0f && hairUv.y >= 0.0f && hairUv.y < 1.0f)
                {
                    Float2 texel = new Float2(1.0f / Max(frameConst.ViewportRect.z, 1.0f),
                        1.0f / Max(frameConst.ViewportRect.w, 1.0f));
                    float maxHairShadowDist = LoadHairOverlayParams(extra).x > 0.0f
                        ? LoadHairOverlayParams(extra).x : 0.15f;
                    float occlusion = HairShadowTap(hairUv + new Float2(-texel.x, 0.0f), viewDepth, maxHairShadowDist)
                        + HairShadowTap(hairUv + new Float2(texel.x, 0.0f), viewDepth, maxHairShadowDist)
                        + HairShadowTap(hairUv + new Float2(0.0f, -texel.y), viewDepth, maxHairShadowDist)
                        + HairShadowTap(hairUv + new Float2(0.0f, texel.y), viewDepth, maxHairShadowDist);
                    hairShadow = 1.0f - occlusion * 0.25f * Saturate(LoadDepthRimParams(extra).w);
                    litFactor *= hairShadow;
                }
            }
        }
        Float3 toonAlbedo = Lerp(s.ShadeColor, s.BaseColor, litFactor);
        Float3 localAlbedo = s.BaseColor;
        if (!ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
        {
            if (drawConst.RampTex != InvalidTextureIndex)
            {
                float rampRow = drawConst.IlmTex != InvalidTextureIndex &&
                    (drawConst.DrawFlags & IlmLayoutMask) == 0u ? ilm.w : 0.5f;
                Float3 rampColor = AibouSampleRampTexture(new Float2(Saturate((nDotL - shift) * 0.5f + 0.5f), rampRow)).xyz;
                toonAlbedo = s.BaseColor * rampColor * shadowFactor * hairShadow +
                    s.ShadeColor * (1.0f - shadowFactor * hairShadow);
            }
            if (drawConst.IlmTex != InvalidTextureIndex)
            {
                if ((drawConst.DrawFlags & IlmLayoutMask) == GuiltyGearLayout)
                {
                    toonAlbedo *= ilm.w;
                    localAlbedo *= ilm.w;
                }
            }
        }
        Float3 direct = toonAlbedo * radiance / 3.14159265f;
        Float3 ambient = new Float3(0.0f);
        // These terms do not depend on shadowFactor, so shaders that only need the sunlight difference omit them.
        if (!ShaderDefines.IsDefined("AIBOU_SUNLIGHT_ONLY"))
        {
            if (!ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
            {
                uint toonMode = ToonLightingMode();
                if (toonMode >= ToonSubsurfaceMode)
                {
                    extra = objectData[si.ObjectIndex].ExtraIndex;
                    float curvature = toonMode == ToonSubsurfaceProfileMode ? EstimateCurvature(si.WorldNormal, si.WorldPos) : 0.0f;
                    float entryDepth = LoadToonShadingParams(extra).z;
                    float sssViewDepth = Max(Dot(si.WorldPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz), 0.001f);
                    // The shaded point is self-shadowed when it faces away from the light, so visibility is sampled where light
                    // enters, entryDepth toward the light; external occluders such as hair or another limb still block it.
                    float entryShadow = SampleShadowCascade(si.WorldPos + l * entryDepth, l, sssViewDepth) * hairShadow;
                    float lobe = TransmissionLobe(n, v, l, LoadToonShadingParams(extra).w, LoadToonSubsurfaceParams(extra).w);
                    float backside = 1.0f - ToonStep(nDotL, shift, toony);
                    Float3 scattered = new Float3(ToonScatterBand(nDotL, shift, toony, LoadToonSubsurfaceParams(extra).y));
                    Float3 transmitted = new Float3(ToonBand(lobe, toony) * (1.0f - Saturate(LoadToonSubsurfaceParams(extra).x)));
                    if (toonMode == ToonSubsurfaceProfileMode)
                    {
                        Float3 widths = ProfileWidths(LoadToonSubsurfaceProfile(extra).xyz, curvature);
                        scattered = ProfileScatterBand(nDotL, shift, toony, widths, LoadToonSubsurfaceProfile(extra).w);
                        transmitted = ProfileTransmittance(LoadToonSubsurfaceProfile(extra).xyz,
                            Saturate(LoadToonSubsurfaceParams(extra).x) * entryDepth) * lobe;
                    }
                    Float3 scatterAlbedo = localAlbedo * LoadToonSubsurfaceColor(extra).xyz;
                    direct += scatterAlbedo * radiance / 3.14159265f * entryShadow *
                        (scattered * LoadToonSubsurfaceColor(extra).w + transmitted * (LoadToonSubsurfaceParams(extra).z * backside));
                }

                if (drawConst.RampTex == InvalidTextureIndex && drawConst.IlmTex == InvalidTextureIndex &&
                    drawConst.SdfFaceTex == InvalidTextureIndex && (drawConst.DrawFlags & ToonLocalLightsFlag) == 0u)
                {
                    direct += EvaluateLocalLightsBrdf(si.WorldPos, n, v, localAlbedo, 0.0f, 1.0f, si.ObjectIndex);
                }
                else
                {
                    direct += EvaluateLocalLightsToon(si.WorldPos, n, localAlbedo, shift, toony, si.ObjectIndex);
                }
            }
            else
            {
                direct += EvaluateLocalLightsBrdf(si.WorldPos, n, v, localAlbedo, 0.0f, 1.0f, si.ObjectIndex);
            }

            if ((drawConst.DrawFlags & FlatAmbientFlag) != 0u)
            {
                ambient = EvaluateFlatDiffuseIrradiance(si.WorldPos) / 3.14159265f;
            }
            else
            {
                ambient = EvaluateDiffuseIrradiance(si.WorldPos, n) / 3.14159265f;
            }
        }
        float rimPower = Max(drawConst.Npr.z, 1.0f);
        float rim = Pow(1.0f - nDotV, rimPower);
        if (!ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
        {
            if ((drawConst.DrawFlags & CrispRimFlag) != 0u)
            {
                if (HasScreenSpaceDepth() && lightingConst.SceneDepthTex.x != InvalidTextureIndex)
                {
                    extra = objectData[si.ObjectIndex].ExtraIndex;
                    float linearViewDepth = Max(Dot(si.WorldPos - frameConst.CameraPos.xyz,
                        lightingConst.CameraForward.xyz), 0.001f);
                    float rimWidth = LoadDepthRimParams(extra).x > 0.0f ? LoadDepthRimParams(extra).x : 0.025f;
                    Float3 offsetPos = si.WorldPos + n * Max(linearViewDepth * rimWidth, rimWidth);
                    Float4 offsetClip = Mul(new Float4(offsetPos, 1.0f), frameConst.ViewProj);
                    Float2 offsetUv = new Float2(offsetClip.x / Max(Abs(offsetClip.w), 0.0001f) * 0.5f + 0.5f,
                        0.5f - offsetClip.y / Max(Abs(offsetClip.w), 0.0001f) * 0.5f);
                    float depthDifference = SampleSceneDepth(offsetUv) - linearViewDepth;
                    float rimThreshold = LoadDepthRimParams(extra).y > 0.0f ? LoadDepthRimParams(extra).y : 0.03f;
                    float depthThreshold = Max(rimThreshold, linearViewDepth * 0.005f);
                    rim = Smoothstep(depthThreshold, depthThreshold * 2.0f, depthDifference);
                }
                else
                {
                    rim = Smoothstep(0.45f, 0.52f, 1.0f - nDotV);
                }
            }
        }
        direct += s.RimColor * rim * (radiance * litFactor / 3.14159265f + ambient);
        if (!ShaderDefines.IsDefined("AIBOU_LIT_TOON"))
        {
            if (drawConst.IlmTex != InvalidTextureIndex)
            {
                float spec = Smoothstep(0.75f + ilm.z * 0.22f - (1.0f - toony) * 0.1f,
                    0.75f + ilm.z * 0.22f + (1.0f - toony) * 0.1f,
                    Saturate(Dot(n, Normalize(l + v))));
                direct += radiance * spec * ilm.x * litFactor;
            }
            if ((drawConst.DrawFlags & HairHighlightFlag) != 0u)
            {
                extra = objectData[si.ObjectIndex].ExtraIndex;
                Float3 tangent = Dot(si.WorldTangent.xyz, si.WorldTangent.xyz) > 0.0001f
                    ? Normalize(si.WorldTangent.xyz)
                    : (Abs(n.z) > 0.9f ? new Float3(1.0f, 0.0f, 0.0f)
                        : Normalize(Cross(n, new Float3(0.0f, 0.0f, 1.0f))));
                Float3 h = Normalize(v + l);
                float jitter = drawConst.CustomTex0 != InvalidTextureIndex
                    ? (AibouSampleCustom0Texture(si.TexCoord).x - 0.5f) * 0.2f : 0.0f;
                float ring = 1.0f - Abs(Dot(tangent, h) - 0.2f - jitter);
                ring = Smoothstep(0.94f - (1.0f - toony) * 0.04f,
                    0.94f + (1.0f - toony) * 0.04f, ring);
                direct += LoadHairSpecColor(extra).xyz * radiance * ring * litFactor;
            }
        }
        direct += s.Emissive;
        directColor = direct;
        indirectColor = toonAlbedo * ambient * s.Occlusion;
    }

    private static float HairShadowTap(Float2 uv, float viewDepth, float maxHairShadowDist)
    {
        float hairDepth = SampleHairShadowDepth(uv);
        float depthDelta = viewDepth - hairDepth;
        return depthDelta > 0.005f && depthDelta < maxHairShadowDist ? 1.0f : 0.0f;
    }
}

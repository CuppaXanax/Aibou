using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.CoverageModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.CsmModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.PbrModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Renders an extruded, front-face-culled outline hull around selected opaque meshes.
/// </summary>
[AibouShader("Outline", LogicalPath = "Passes/Outline", Template = true)]
[ShaderInclude("AibouSurfaceModule", IsSystem = true)]
internal static partial class OutlineShader
{
    /// <summary>
    /// Extrudes a skinned, morphed, and optionally displaced vertex along its normal.
    /// </summary>
    /// <param name="input">The source vertex.</param>
    /// <param name="vertexId">The source vertex index.</param>
    /// <param name="instanceId">The zero-based instance index within the draw call.</param>
    /// <returns>The outline interpolants.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static OutlineOutput OutlineVS(VSInput input, [SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        uint objectIndex = drawConst.ObjectIndex + instanceId;
        ObjectData obj = objectData[objectIndex];
        uint extra = obj.ExtraIndex;
        Float3 localPos = input.Position;
        Float3 prevLocalPos = localPos;
        Float3 modifierNormal = input.Normal;
        Float3 prevModifierNormal = modifierNormal;
        Float3 localNormal = smoothedNormals[vertexId].xyz;
        if (Dot(localNormal, localNormal) < 0.0001f)
        {
            localNormal = input.Normal;
        }

        Float3 prevLocalNormal = localNormal;
        bool hasMotionHistory = obj.HasMotionHistory != 0u;

        if (ShaderDefines.IsDefined("AIBOU_MORPH"))
        {
            MorphDelta delta = EvaluateMorphs(obj, vertexId, drawConst.MorphVertexCount);
            localPos += delta.Position;
            prevLocalPos += delta.PreviousPosition;
            modifierNormal += delta.Normal;
            prevModifierNormal += delta.PreviousNormal;
            localNormal += delta.Normal;
            prevLocalNormal += delta.PreviousNormal;
        }
        localPos = ApplyVertexModifier(
            input.Position, localPos, Normalize(modifierNormal), input.TexCoord, frameConst.LocalLightCounts.z,
            obj.MaterialCustom[0], obj.MaterialCustom[1], obj.MaterialCustom[2], obj.MaterialCustom[3]);
        if (hasMotionHistory)
        {
            prevLocalPos = ApplyVertexModifier(
                input.Position, prevLocalPos, Normalize(prevModifierNormal), input.TexCoord, frameConst.LocalLightCounts.w,
                obj.MaterialCustom[0], obj.MaterialCustom[1], obj.MaterialCustom[2], obj.MaterialCustom[3]);
        }
        else
        {
            prevLocalPos = localPos;
            prevLocalNormal = localNormal;
        }

        Float3 skinnedPos = localPos;
        Float3 skinnedNormal = Normalize(localNormal);
        Float4x4 skinCurr = default;
        uint boneCount = 0u;
        uint boneBase = 0u;
        bool hasExtras = (obj.MotionHistoryPadding2 & 2u) != 0u;
        if (ShaderDefines.IsDefined("AIBOU_SKINNED"))
        {
            boneCount = obj.BoneCount > 0u ? obj.BoneCount : drawConst.BoneCount;
            boneBase = obj.BoneCount > 0u ? obj.BoneBaseIndex : 0u;
            skinCurr = ComputeSkinCurrWithExtras(input.Bones, input.Weights, boneBase, boneCount, vertexId, hasExtras);
            skinnedPos = Mul(skinCurr, new Float4(localPos, 1.0f)).xyz;
            skinnedNormal = Mul(skinCurr, new Float4(skinnedNormal, 0.0f)).xyz;
        }
        Float4 worldPos = Mul(new Float4(skinnedPos, 1.0f), obj.World);
        Float3 worldNormal = Normalize(Mul(new Float4(skinnedNormal, 0.0f), obj.World).xyz);

        float distance = Length(worldPos.xyz - frameConst.CameraPos.xyz);
        float width = drawConst.Npr.w * input.Color.w * Clamp(distance * 0.15f, 0.4f, 3.0f);
        Float3 extruded = worldPos.xyz + worldNormal * width;

        Float4 currClip = Mul(new Float4(extruded, 1.0f), frameConst.ViewProj);
        Float2 widen = new Float2(0.0f);
        float minPixels = LoadHairOverlayParams(extra).w;
        if (minPixels > 0.0f && width > 0.0f)
        {
            Float4 baseClip = Mul(new Float4(worldPos.xyz, 1.0f), frameConst.ViewProj);
            Float2 clipNormal = Mul(new Float4(worldNormal, 0.0f), frameConst.ViewProj).xy;
            Float2 viewport = new Float2(Max(frameConst.ViewportRect.z, 1.0f), Max(frameConst.ViewportRect.w, 1.0f));
            widen = MinimumWidthOffset(baseClip, currClip, clipNormal, viewport, minPixels);
            currClip = new Float4(currClip.xy + widen * currClip.w, currClip.z, currClip.w);
        }

        Float4 prevClip = currClip;
        if (frameConst.LocalLightCounts.y <= 0.5f)
        {
            Float3 prevSkinnedPos = prevLocalPos;
            Float3 prevSkinNormal = Normalize(prevLocalNormal);
            if (ShaderDefines.IsDefined("AIBOU_SKINNED"))
            {
                Float4x4 skinPrev = default;
                if (hasMotionHistory)
                {
                    skinPrev = ComputeSkinPrevWithExtras(input.Bones, input.Weights, boneBase, boneCount, vertexId, hasExtras);
                }
                else
                {
                    skinPrev = skinCurr;
                }
                prevSkinnedPos = Mul(skinPrev, new Float4(prevLocalPos, 1.0f)).xyz;
                prevSkinNormal = Mul(skinPrev, new Float4(prevSkinNormal, 0.0f)).xyz;
            }
            Float4 prevWorldPos = Mul(new Float4(prevSkinnedPos, 1.0f), obj.PrevWorld);
            Float3 prevWorldNormal = Normalize(Mul(new Float4(prevSkinNormal, 0.0f), obj.PrevWorld).xyz);
            prevClip = Mul(new Float4(prevWorldPos.xyz + prevWorldNormal * width, 1.0f), frameConst.PrevViewProj);
            prevClip = new Float4(prevClip.xy + widen * prevClip.w, prevClip.z, prevClip.w);
        }

        OutlineOutput output = default;
        output.Position = currClip;
        output.CurrClip = currClip;
        output.PrevClip = prevClip;
        output.Ink = (LoadOutlineColor(extra).w > 0.5f
            ? LoadOutlineColor(extra).xyz : drawConst.ShadeColor.xyz * 0.25f) * input.Color.xyz;
        output.WorldNormal = worldNormal;
        output.WorldPos = extruded;
        output.TexCoord = input.TexCoord;
        output.Alpha = drawConst.BaseColor.w;
        output.FogFactor = frameConst.FogParams.y > frameConst.FogParams.x
            ? Saturate((distance - frameConst.FogParams.x) /
                Max(frameConst.FogParams.y - frameConst.FogParams.x, 0.001f)) : 0.0f;
        output.ObjectIndex = objectIndex;
        return output;
    }

    /// <summary>
    /// Returns the normalized-device-coordinate offset that widens a hull vertex to at least
    /// <paramref name="minPixels"/> on screen along its projected normal, or zero when the world-space hull is already wide
    /// enough. Sub-pixel hulls otherwise rasterize as a broken stipple.
    /// </summary>
    /// <param name="baseClip">The clip position of the unextruded vertex.</param>
    /// <param name="hullClip">The clip position of the world-space extruded vertex.</param>
    /// <param name="clipNormal">The clip-space XY of the world normal.</param>
    /// <param name="viewport">The viewport size in pixels.</param>
    /// <param name="minPixels">The minimum hull width in pixels; zero or less disables widening.</param>
    /// <returns>The offset to add to the hull's NDC XY; multiply by clip W to apply it in clip space.</returns>
    internal static Float2 MinimumWidthOffset(Float4 baseClip, Float4 hullClip, Float2 clipNormal, Float2 viewport, float minPixels)
    {
        Float2 offset = new Float2(0.0f);
        Float2 normalPixels = clipNormal * viewport;
        float normalLength = Length(normalPixels);
        if (minPixels > 0.0f && normalLength > 0.0001f && baseClip.w > 0.0001f && hullClip.w > 0.0001f)
        {
            Float2 hullPixels = (hullClip.xy / hullClip.w - baseClip.xy / baseClip.w) * viewport * 0.5f;
            float deficit = minPixels - Length(hullPixels);
            if (deficit > 0.0f)
            {
                offset = normalPixels / normalLength * (deficit * 2.0f) / viewport;
            }
        }

        return offset;
    }

    /// <summary>
    /// Writes the material's ink color into the HDR target.
    /// </summary>
    /// <param name="input">The outline interpolants.</param>
    /// <returns>Opaque ink.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    public static OutlinePSOutput OutlinePS(OutlineOutput input)
    {
        uint extra = objectData[input.ObjectIndex].ExtraIndex;
        if (ShaderDefines.IsDefined("AIBOU_ALPHA_TEST"))
        {
            ApplyBaseColorCoverageCutout(input.TexCoord);
        }
        else if (ShaderDefines.IsDefined("AIBOU_COVERAGE"))
        {
            ApplyBaseColorCoverageCutout(input.TexCoord);
        }
        float viewDepth = Max(Dot(input.WorldPos - frameConst.CameraPos.xyz,
            lightingConst.CameraForward.xyz), 0.001f);
        float lightingMix = Saturate(LoadHairSpecColor(extra).w);
        Float3 ink = input.Ink;
        if (lightingMix > 0.001f)
        {
            Float3 radiance = frameConst.LightColor.xyz * frameConst.LightColor.w;
            float shadow = SampleShadowCascade(input.WorldPos, input.WorldNormal, viewDepth);
            Float3 lighting = radiance * (shadow / 3.14159265f)
                + EvaluateDiffuseIrradiance(input.WorldPos, input.WorldNormal) / 3.14159265f;
            ink = input.Ink * Lerp(new Float3(1.0f), lighting, lightingMix);
        }
        OutlinePSOutput output = default;
        output.HdrColor = new Float4(Lerp(ink, frameConst.FogColor.xyz,
            frameConst.FogParams.y > frameConst.FogParams.x ? Saturate(input.FogFactor) : 0.0f), 1.0f);
        Float2 curr = input.CurrClip.xy / Max(Abs(input.CurrClip.w), 0.0001f);
        Float2 prev = input.PrevClip.xy / Max(Abs(input.PrevClip.w), 0.0001f);
        output.MotionVector = frameConst.LocalLightCounts.y > 0.5f ? new Float2(0.0f) : (curr - prev) * 0.5f;
        output.IndirectColor = new Float4(0.0f, 0.0f, 0.0f, -0.001f);
        float normalScale = (drawConst.DrawFlags & (1u << 6)) != 0u ? 2.0f : 1.0f;
        Float3 packed = frameConst.FrameOptions.y > 0.5f
            ? Normalize(input.WorldNormal) * (normalScale + 0.25f) : input.WorldNormal * normalScale;
        output.NormalDepth = new Float4(packed, viewDepth);
        return output;
    }

    /// <summary>The outline hull's clip position and ink color.</summary>
    internal struct OutlineOutput
    {
        /// <summary>The clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>The vertex-modulated ink color.</summary>
        public Float3 Ink;

        /// <summary>The current clip position.</summary>
        public Float4 CurrClip;

        /// <summary>The previous clip position.</summary>
        public Float4 PrevClip;

        /// <summary>The hull normal.</summary>
        public Float3 WorldNormal;

        /// <summary>The hull world position.</summary>
        public Float3 WorldPos;

        /// <summary>The base color texture coordinate.</summary>
        public Float2 TexCoord;

        /// <summary>The base color alpha, independent of vertex outline width.</summary>
        public float Alpha;

        /// <summary>The vertex depth-cue factor.</summary>
        public float FogFactor;

        /// <summary>The resolved index into the per-frame <c>objectData</c> structured buffer.</summary>
        [NoInterpolation]
        public uint ObjectIndex;
    }

    /// <summary>The outline contribution to the four opaque render targets.</summary>
    internal struct OutlinePSOutput
    {
        /// <summary>Ink color.</summary>
        [SvTarget(0)]
        public Float4 HdrColor;

        /// <summary>Hull motion vector.</summary>
        [SvTarget(1)]
        public Float2 MotionVector;

        /// <summary>Zero indirect radiance and the skip-AO marker.</summary>
        [SvTarget(2)]
        public Float4 IndirectColor;

        /// <summary>Hull world normal and linear view depth.</summary>
        [SvTarget(3)]
        public Float4 NormalDepth;
    }
}

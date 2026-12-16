using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.CsmModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.PbrModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Rendering.Shaders.Passes.ForwardShadingModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Renders an extruded, front-face-culled outline hull around selected opaque meshes.
/// </summary>
[AibouShader("Outline", LogicalPath = "Passes/Outline", Template = true)]
internal static partial class OutlineShader
{
    /// <summary>
    /// Extrudes a skinned or morphed vertex along its normal.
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
        Float3 localPos = input.Position;
        Float3 prevLocalPos = localPos;
        Float3 localNormal = smoothedNormals[vertexId].xyz;
        if (Dot(localNormal, localNormal) < 0.0001f)
        {
            localNormal = input.Normal;
        }

        Float3 prevLocalNormal = localNormal;

        if (ShaderDefines.IsDefined("AIBOU_MORPH"))
        {
            if (vertexId < drawConst.MorphVertexCount)
            {
                uint count = Min(obj.ActiveMorphCount, 8u);
                for (uint t = 0u; t < count; t++)
                {
                    UInt4 indices = t < 4u ? obj.MorphIndices0 : obj.MorphIndices1;
                    uint target = indices[(int)(t & 3u)];
                    uint offset = (target * drawConst.MorphVertexCount + vertexId) * 2u;
                    Float4 currWeights = t < 4u ? obj.MorphWeightsCurr0 : obj.MorphWeightsCurr1;
                    Float4 prevWeights = t < 4u ? obj.MorphWeightsPrev0 : obj.MorphWeightsPrev1;
                    float currWeight = currWeights[(int)(t & 3u)];
                    float prevWeight = prevWeights[(int)(t & 3u)];
                    Float3 posDelta = morphDeltas[offset].xyz;
                    Float3 nrmDelta = morphDeltas[offset + 1u].xyz;
                    localPos += posDelta * currWeight;
                    prevLocalPos += posDelta * prevWeight;
                    localNormal += nrmDelta * currWeight;
                    prevLocalNormal += nrmDelta * prevWeight;
                }
            }
        }

        Float3 skinnedPos = localPos;
        Float3 skinnedNormal = Normalize(localNormal);
        uint boneCount = 0u;
        uint boneBase = 0u;
        if (ShaderDefines.IsDefined("AIBOU_SKINNED"))
        {
            boneCount = obj.BoneCount > 0u ? obj.BoneCount : drawConst.BoneCount;
            boneBase = obj.BoneCount > 0u ? obj.BoneBaseIndex : 0u;
            Float4x4 skinCurr = ComputeSkinCurr(input.Bones, input.Weights, boneBase, boneCount);
            skinnedPos = Mul(skinCurr, new Float4(localPos, 1.0f)).xyz;
            skinnedNormal = Mul(skinCurr, new Float4(skinnedNormal, 0.0f)).xyz;
        }
        Float4 worldPos = Mul(new Float4(skinnedPos, 1.0f), obj.World);
        Float3 worldNormal = Normalize(Mul(new Float4(skinnedNormal, 0.0f), obj.World).xyz);

        float distance = Length(worldPos.xyz - frameConst.CameraPos.xyz);
        float width = drawConst.Npr.w * input.Color.w * Clamp(distance * 0.15f, 0.4f, 3.0f);
        Float3 extruded = worldPos.xyz + worldNormal * width;

        Float4 currClip = Mul(new Float4(extruded, 1.0f), frameConst.ViewProj);
        Float4 prevClip = currClip;
        if (frameConst.LocalLightCounts.y <= 0.5f)
        {
            Float3 prevSkinnedPos = prevLocalPos;
            Float3 prevSkinNormal = Normalize(prevLocalNormal);
            if (ShaderDefines.IsDefined("AIBOU_SKINNED"))
            {
                Float4x4 skinPrev = ComputeSkinPrev(input.Bones, input.Weights, boneBase, boneCount);
                prevSkinnedPos = Mul(skinPrev, new Float4(prevLocalPos, 1.0f)).xyz;
                prevSkinNormal = Mul(skinPrev, new Float4(prevSkinNormal, 0.0f)).xyz;
            }
            Float4 prevWorldPos = Mul(new Float4(prevSkinnedPos, 1.0f), obj.PrevWorld);
            Float3 prevWorldNormal = Normalize(Mul(new Float4(prevSkinNormal, 0.0f), obj.PrevWorld).xyz);
            prevClip = Mul(new Float4(prevWorldPos.xyz + prevWorldNormal * width, 1.0f), frameConst.PrevViewProj);
        }

        OutlineOutput output = default;
        output.Position = currClip;
        output.CurrClip = currClip;
        output.PrevClip = prevClip;
        output.Ink = (obj.OutlineColor.w > 0.5f
            ? obj.OutlineColor.xyz : drawConst.ShadeColor.xyz * 0.25f) * input.Color.xyz;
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
    /// Writes the material's ink color into the HDR target.
    /// </summary>
    /// <param name="input">The outline interpolants.</param>
    /// <returns>Opaque ink.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    public static OutlinePSOutput OutlinePS(OutlineOutput input)
    {
        ObjectData obj = objectData[input.ObjectIndex];
        if (ShaderDefines.IsDefined("AIBOU_ALPHA_TEST"))
        {
            float alpha = input.Alpha * AibouSampleBaseColorTexture(input.TexCoord).w;
            ApplyAlphaTest(alpha);
        }
        float viewDepth = Max(Dot(input.WorldPos - frameConst.CameraPos.xyz,
            lightingConst.CameraForward.xyz), 0.001f);
        float lightingMix = Saturate(obj.HairSpecColor.w);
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
        output.NormalDepth = new Float4((drawConst.DrawFlags & (1u << 6)) != 0u
            ? input.WorldNormal * 2.0f : input.WorldNormal, viewDepth);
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

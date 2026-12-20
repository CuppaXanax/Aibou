using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>
/// Declares the vertex layouts and the skinning, morphing, and world transform shared by every built-in mesh pass, published
/// as the <c>Hlsl/Aibou/VertexFactory.hlsli</c> and <c>Wgsl/Aibou/VertexFactory.wgsli</c> include files.
/// </summary>
[ShaderModule("Aibou/VertexFactory")]
internal static partial class VertexFactoryModule
{
    internal struct MorphDelta
    {
        public Float3 Position;
        public Float3 PreviousPosition;
        public Float3 Normal;
        public Float3 PreviousNormal;
    }

    internal static MorphDelta EvaluateMorphs(ObjectData obj, uint vertexId, uint vertexCount)
    {
        MorphDelta delta = default;
        if (vertexId < vertexCount)
        {
            ObjectData page = obj;
            for (uint t = 0u; t < obj.ActiveMorphCount; t++)
            {
                uint lane = t & 7u;
                if (lane == 0u && t != 0u)
                {
                    page = objectData[obj.MorphPageBase + t / 8u - 1u];
                }
                UInt4 indices = lane < 4u ? page.MorphIndices0 : page.MorphIndices1;
                Float4 currWeights = lane < 4u ? page.MorphWeightsCurr0 : page.MorphWeightsCurr1;
                Float4 prevWeights = lane < 4u ? page.MorphWeightsPrev0 : page.MorphWeightsPrev1;
                int channelIndex = (int)(lane & 3u);
                uint offset = (indices[channelIndex] * vertexCount + vertexId) * 2u;
                Float3 positionDelta = morphDeltas[offset].xyz;
                Float3 normalDelta = morphDeltas[offset + 1u].xyz;
                delta.Position += positionDelta * currWeights[channelIndex];
                delta.PreviousPosition += positionDelta * prevWeights[channelIndex];
                delta.Normal += normalDelta * currWeights[channelIndex];
                delta.PreviousNormal += normalDelta * prevWeights[channelIndex];
            }
        }
        return delta;
    }

    /// <summary>
    /// Blends the current frame's skinning palette with up to four bone influences.
    /// </summary>
    /// <param name="b">The bone indices.</param>
    /// <param name="w">The bone weights.</param>
    /// <param name="boneBaseIndex">Base matrix index into the frame's bone palette buffer.</param>
    /// <param name="boneCount">The number of bones in the palette; zero yields the identity matrix.</param>
    /// <returns>The blended skinning matrix.</returns>
    internal static Float4x4 ComputeSkinCurr(UInt4 b, Float4 w, uint boneBaseIndex, uint boneCount)
    {
        if (boneCount == 0u)
        {
            return IdentityMatrix();
        }

        uint last = boneCount - 1u;
        return currBones[boneBaseIndex + Min(b.x, last)] * w.x
            + currBones[boneBaseIndex + Min(b.y, last)] * w.y
            + currBones[boneBaseIndex + Min(b.z, last)] * w.z
            + currBones[boneBaseIndex + Min(b.w, last)] * w.w;
    }

    /// <summary>
    /// Blends the previous frame's skinning palette with up to four bone influences.
    /// </summary>
    /// <param name="b">The bone indices.</param>
    /// <param name="w">The bone weights.</param>
    /// <param name="boneBaseIndex">Base matrix index into the frame's bone palette buffer.</param>
    /// <param name="boneCount">The number of bones in the palette; zero yields the identity matrix.</param>
    /// <returns>The blended skinning matrix.</returns>
    internal static Float4x4 ComputeSkinPrev(UInt4 b, Float4 w, uint boneBaseIndex, uint boneCount)
    {
        if (boneCount == 0u)
        {
            return IdentityMatrix();
        }

        uint last = boneCount - 1u;
        return prevBones[boneBaseIndex + Min(b.x, last)] * w.x
            + prevBones[boneBaseIndex + Min(b.y, last)] * w.y
            + prevBones[boneBaseIndex + Min(b.z, last)] * w.z
            + prevBones[boneBaseIndex + Min(b.w, last)] * w.w;
    }

    internal static Float4x4 ComputeSkinCurrWithExtras(UInt4 b, Float4 w, uint boneBaseIndex, uint boneCount, uint vertexId, bool hasExtras)
    {
        Float4x4 skin = ComputeSkinCurr(b, w, boneBaseIndex, boneCount);
        if (boneCount > 0u && hasExtras)
        {
            uint last = boneCount - 1u;
            uint rangeOffset = vertexId * 2u;
            uint influenceOffset = skinInfluenceData[rangeOffset];
            uint influenceCount = skinInfluenceData[rangeOffset + 1u];
            uint packedInfluenceBase = drawConst.MorphVertexCount * 2u + influenceOffset * 2u;
            for (uint i = 0u; i < influenceCount; i++)
            {
                uint packedIndex = packedInfluenceBase + i * 2u;
                uint boneIndex = skinInfluenceData[packedIndex];
                float weight = AsFloat(skinInfluenceData[packedIndex + 1u]);
                skin += currBones[boneBaseIndex + Min(boneIndex, last)] * weight;
            }
        }
        return skin;
    }

    internal static Float4x4 ComputeSkinPrevWithExtras(UInt4 b, Float4 w, uint boneBaseIndex, uint boneCount, uint vertexId, bool hasExtras)
    {
        Float4x4 skin = ComputeSkinPrev(b, w, boneBaseIndex, boneCount);
        if (boneCount > 0u && hasExtras)
        {
            uint last = boneCount - 1u;
            uint rangeOffset = vertexId * 2u;
            uint influenceOffset = skinInfluenceData[rangeOffset];
            uint influenceCount = skinInfluenceData[rangeOffset + 1u];
            uint packedInfluenceBase = drawConst.MorphVertexCount * 2u + influenceOffset * 2u;
            for (uint i = 0u; i < influenceCount; i++)
            {
                uint packedIndex = packedInfluenceBase + i * 2u;
                uint boneIndex = skinInfluenceData[packedIndex];
                float weight = AsFloat(skinInfluenceData[packedIndex + 1u]);
                skin += prevBones[boneBaseIndex + Min(boneIndex, last)] * weight;
            }
        }
        return skin;
    }

    /// <summary>
    /// Transforms a mesh vertex into world and clip space, applying morph targets (<c>AIBOU_MORPH</c>) and skinning.
    /// </summary>
    /// <param name="input">The vertex attributes.</param>
    /// <param name="vertexId">The vertex index in the morph delta buffer.</param>
    /// <param name="instanceId">The zero-based instance index within the draw call.</param>
    /// <returns>The interpolants consumed by the scene pixel shaders.</returns>
    internal static VSOutput EvaluateVertexFactory(VSInput input, uint vertexId, uint instanceId)
    {
        VSOutput o = default;
        uint objectIndex = drawConst.ObjectIndex + instanceId;
        ObjectData obj = objectData[objectIndex];
        Float3 localPos = input.Position;
        Float3 prevLocalPos = drawConst.Padding1 != 0u ? input.Weights.xyz : localPos;
        Float3 localNormal = input.Normal;
        if (ShaderDefines.IsDefined("AIBOU_MORPH"))
        {
            MorphDelta delta = EvaluateMorphs(obj, vertexId, drawConst.MorphVertexCount);
            localPos += delta.Position;
            prevLocalPos += delta.PreviousPosition;
            localNormal += delta.Normal;
        }

        Float4x4 skinCurr = IdentityMatrix();
        Float4x4 skinPrev = IdentityMatrix();
        if (ShaderDefines.IsDefined("AIBOU_SKINNED"))
        {
            if (drawConst.Padding1 == 0u)
            {
                uint boneCount = obj.BoneCount > 0u ? obj.BoneCount : drawConst.BoneCount;
                uint boneBase = obj.BoneCount > 0u ? obj.BoneBaseIndex : 0u;
                bool hasExtras = obj.FaceLightDirection.w > 0.5f;
                skinCurr = ComputeSkinCurrWithExtras(input.Bones, input.Weights, boneBase, boneCount, vertexId, hasExtras);
                skinPrev = ComputeSkinPrevWithExtras(input.Bones, input.Weights, boneBase, boneCount, vertexId, hasExtras);
            }
        }
        Float4 worldPos = Mul(Mul(skinCurr, new Float4(localPos, 1.0f)), obj.World);
        Float4 prevWorldPos = Mul(Mul(skinPrev, new Float4(prevLocalPos, 1.0f)), obj.PrevWorld);
        Float3 skinNormal = Mul(skinCurr, new Float4(Normalize(localNormal), 0.0f)).xyz;
        Float3 worldNormal = Normalize(Mul(new Float4(skinNormal, 0.0f), obj.World).xyz);
        Float3 skinTangent = Mul(skinCurr, new Float4(input.Tangent.xyz, 0.0f)).xyz;
        Float3 worldTangent = Normalize(Mul(new Float4(skinTangent, 0.0f), obj.World).xyz);
        o.Position = Mul(worldPos, frameConst.ViewProj);
        if (frameConst.VertexSnapResolution.x > 0.0f && frameConst.VertexSnapResolution.y > 0.0f && o.Position.w > 0.0001f)
        {
            Float2 ndc = o.Position.xy / o.Position.w;
            Float2 grid = frameConst.VertexSnapResolution.xy;
            o.Position.xy = (Floor((ndc * 0.5f + new Float2(0.5f)) * grid + new Float2(0.5f)) / grid * 2.0f - new Float2(1.0f)) * o.Position.w;
        }
        o.WorldPos = worldPos.xyz;
        float viewDist = Length(worldPos.xyz - frameConst.CameraPos.xyz);
        o.FogFactor = frameConst.FogParams.y > frameConst.FogParams.x
            ? Saturate((viewDist - frameConst.FogParams.x) /
                Max(frameConst.FogParams.y - frameConst.FogParams.x, 0.001f)) : 0.0f;
        o.WorldNormal = worldNormal;
        o.WorldTangent = new Float4(worldTangent, input.Tangent.w);
        o.TexCoord = input.TexCoord;
        o.AffineTexCoord = input.TexCoord;
        o.CurrClip = o.Position;
        o.PrevClip = Mul(prevWorldPos, frameConst.PrevViewProj);
        if (frameConst.VertexSnapResolution.x > 0.0f && frameConst.VertexSnapResolution.y > 0.0f && o.PrevClip.w > 0.0001f)
        {
            Float2 grid = frameConst.VertexSnapResolution.xy;
            Float2 prevNdc = o.PrevClip.xy / o.PrevClip.w;
            o.PrevClip.xy = (Floor((prevNdc * 0.5f + new Float2(0.5f)) * grid + new Float2(0.5f))
                / grid * 2.0f - new Float2(1.0f)) * o.PrevClip.w;
        }
        o.Color = input.Color;
        o.TexCoord1 = input.TexCoord1;
        o.ObjectIndex = objectIndex;
        return o;
    }

    private static Float4x4 IdentityMatrix()
    {
        return new Float4x4(
            new Float4(1.0f, 0.0f, 0.0f, 0.0f),
            new Float4(0.0f, 1.0f, 0.0f, 0.0f),
            new Float4(0.0f, 0.0f, 1.0f, 0.0f),
            new Float4(0.0f, 0.0f, 0.0f, 1.0f));
    }

    /// <summary>The vertex attributes of a static or skinned mesh.</summary>
    internal struct VSInput
    {
        /// <summary>The object-space position.</summary>
        [VertexInput("POSITION")]
        public Float3 Position;

        /// <summary>The object-space normal.</summary>
        [VertexInput("NORMAL")]
        public Float3 Normal;

        /// <summary>The primary texture coordinate.</summary>
        [VertexInput("TEXCOORD")]
        public Float2 TexCoord;

        /// <summary>The object-space tangent (xyz) and bitangent sign (w).</summary>
        [VertexInput("TANGENT")]
        public Float4 Tangent;

        /// <summary>The skinning bone indices.</summary>
        [VertexInput("BLENDINDICES")]
        public UInt4 Bones;

        /// <summary>The skinning bone weights.</summary>
        [VertexInput("BLENDWEIGHT")]
        public Float4 Weights;

        /// <summary>The per-vertex color (RGBA).</summary>
        [VertexInput("COLOR", Location = 6)]
        public Float4 Color;

        /// <summary>The secondary texture coordinate.</summary>
        [VertexInput("TEXCOORD", 1, Location = 7)]
        public Float2 TexCoord1;
    }

    /// <summary>The interpolants produced by <see cref="EvaluateVertexFactory"/>.</summary>
    internal struct VSOutput
    {
        /// <summary>The clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>The world-space position.</summary>
        public Float3 WorldPos;

        /// <summary>Interpolated per-vertex PS1 depth cue factor.</summary>
        public float FogFactor;

        /// <summary>The world-space normal.</summary>
        public Float3 WorldNormal;

        /// <summary>The world-space tangent (xyz) and bitangent sign (w).</summary>
        public Float4 WorldTangent;

        /// <summary>The primary texture coordinate.</summary>
        public Float2 TexCoord;

        /// <summary>Primary texture coordinate without perspective correction.</summary>
        [NoPerspective]
        public Float2 AffineTexCoord;

        /// <summary>The current frame's clip-space position.</summary>
        public Float4 CurrClip;

        /// <summary>The previous frame's clip-space position.</summary>
        public Float4 PrevClip;

        /// <summary>The per-vertex color (RGBA).</summary>
        public Float4 Color;

        /// <summary>The secondary texture coordinate.</summary>
        public Float2 TexCoord1;

        /// <summary>The resolved index into the per-frame <c>objectData</c> structured buffer.</summary>
        [NoInterpolation]
        public uint ObjectIndex;
    }

    /// <summary>The interpolants of the reflective shadow map pass.</summary>
    internal struct RsmVSOutput
    {
        /// <summary>The light clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>The world-space position.</summary>
        public Float3 WorldPos;

        /// <summary>The world-space normal.</summary>
        public Float3 WorldNormal;

        /// <summary>The primary texture coordinate.</summary>
        public Float2 TexCoord;
    }
}

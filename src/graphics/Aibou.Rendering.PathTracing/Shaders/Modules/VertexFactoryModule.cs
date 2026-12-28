using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.WaterOptics;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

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
        if (vertexId < vertexCount && obj.ActiveMorphCount == 1u)
        {
            uint page = obj.MorphPageBase;
            uint target = AsUInt(Transpose(objectData[page].PrevWorld)[0].x);
            float current = Transpose(objectData[page].World)[0].x;
            float previous = Transpose(objectData[page].World)[2].x;
            uint offset = (target * vertexCount + vertexId) * 2u;
            Float3 position = morphDeltas[offset].xyz;
            Float3 normal = morphDeltas[offset + 1u].xyz;
            delta.Position = position * current;
            delta.PreviousPosition = position * previous;
            delta.Normal = normal * current;
            delta.PreviousNormal = normal * previous;
        }
        else if (vertexId < vertexCount)
        {
            for (uint t = 0u; t < obj.ActiveMorphCount; t += 4u)
            {
                uint page = obj.MorphPageBase + t / 8u;
                int group = (int)((t & 7u) / 4u);
                UInt4 indices = AsUInt(Transpose(objectData[page].PrevWorld)[group]);
                Float4 currWeights = Transpose(objectData[page].World)[group];
                Float4 prevWeights = Transpose(objectData[page].World)[group + 2];
                int lanes = (int)Min(4u, obj.ActiveMorphCount - t);
                for (int channelIndex = 0; channelIndex < lanes; channelIndex++)
                {
                    uint offset = (indices[channelIndex] * vertexCount + vertexId) * 2u;
                    Float3 positionDelta = morphDeltas[offset].xyz;
                    Float3 normalDelta = morphDeltas[offset + 1u].xyz;
                    delta.Position += positionDelta * currWeights[channelIndex];
                    delta.PreviousPosition += positionDelta * prevWeights[channelIndex];
                    delta.Normal += normalDelta * currWeights[channelIndex];
                    delta.PreviousNormal += normalDelta * prevWeights[channelIndex];
                }
            }
        }
        return delta;
    }

    /// <summary>Optional object-space vertex displacement supplied by a material shader.</summary>
    [ShaderExtern("AibouDisplace", "AibouDisplace")]
    internal static Float3 Displace(
        Float3 restPosition,
        Float3 position,
        Float3 normal,
        Float2 texCoord,
        float time,
        Float4 custom0,
        Float4 custom1,
        Float4 custom2,
        Float4 custom3) => new Float3(0.0f);

    /// <summary>Applies the optional displacement after morphing and before skinning.</summary>
    internal static Float3 ApplyVertexModifier(
        Float3 restPosition,
        Float3 position,
        Float3 normal,
        Float2 texCoord,
        float time,
        Float4 custom0,
        Float4 custom1,
        Float4 custom2,
        Float4 custom3)
    {
        if (ShaderDefines.IsDefined("AIBOU_VERTEX_MODIFIER"))
        {
            position += Displace(restPosition, position, normal, texCoord, time, custom0, custom1, custom2, custom3);
        }

        return position;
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
        Float4x4 skin = currBones[boneBaseIndex + Min(b.x, last)] * w.x;
        if (w.y != 0f)
        {
            skin += currBones[boneBaseIndex + Min(b.y, last)] * w.y;
        }
        if (w.z != 0f || w.w != 0f)
        {
            skin += currBones[boneBaseIndex + Min(b.z, last)] * w.z;
            skin += currBones[boneBaseIndex + Min(b.w, last)] * w.w;
        }
        return skin;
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
        Float4x4 skin = prevBones[boneBaseIndex + Min(b.x, last)] * w.x;
        if (w.y != 0f)
        {
            skin += prevBones[boneBaseIndex + Min(b.y, last)] * w.y;
        }
        if (w.z != 0f || w.w != 0f)
        {
            skin += prevBones[boneBaseIndex + Min(b.z, last)] * w.z;
            skin += prevBones[boneBaseIndex + Min(b.w, last)] * w.w;
        }
        return skin;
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
    /// Transforms a mesh vertex into world and clip space, applying morph targets, optional object-space displacement, and skinning.
    /// </summary>
    /// <param name="input">The vertex attributes.</param>
    /// <param name="vertexId">The vertex index in the morph delta buffer.</param>
    /// <param name="instanceId">The zero-based instance index within the draw call.</param>
    /// <returns>The interpolants consumed by the scene pixel shaders.</returns>
    internal static VSOutput EvaluateVertexFactory(VSInput input, uint vertexId, uint instanceId)
    {
        return EvaluateVertexFactoryForObject(input, vertexId, drawConst.ObjectIndex + instanceId);
    }

    internal static VSOutput EvaluateVisibilityVertexFactory(VSInput input, uint vertexId, uint instanceId)
    {
        uint objectIndex = drawConst.ObjectIndex + instanceId;
        if ((drawConst.DrawFlags & VisibilityRemapDrawFlag) != 0u)
        {
            objectIndex = visibleObjectIndices[objectIndex];
        }
        return EvaluateVertexFactoryForObject(input, vertexId, objectIndex);
    }

    private static VSOutput EvaluateVertexFactoryForObject(VSInput input, uint vertexId, uint objectIndex)
    {
        VSOutput o = default;
        ObjectData obj = objectData[objectIndex];
        Float3 localPos = input.Position;
        Float3 prevLocalPos = drawConst.Padding1 != 0u ? input.Weights.xyz : localPos;
        Float3 localNormal = input.Normal;
        Float3 prevLocalNormal = localNormal;
        bool hasMotionHistory = obj.HasMotionHistory != 0u;
        if (ShaderDefines.IsDefined("AIBOU_MORPH"))
        {
            MorphDelta delta = EvaluateMorphs(obj, vertexId, drawConst.MorphVertexCount);
            localPos += delta.Position;
            prevLocalPos += delta.PreviousPosition;
            localNormal += delta.Normal;
            prevLocalNormal += delta.PreviousNormal;
        }
        localPos = ApplyVertexModifier(
            input.Position, localPos, Normalize(localNormal), input.TexCoord, frameConst.LocalLightCounts.z,
            obj.MaterialCustom[0], obj.MaterialCustom[1], obj.MaterialCustom[2], obj.MaterialCustom[3]);
        if (hasMotionHistory)
        {
            prevLocalPos = ApplyVertexModifier(
                input.Position, prevLocalPos, Normalize(prevLocalNormal), input.TexCoord, frameConst.LocalLightCounts.w,
                obj.MaterialCustom[0], obj.MaterialCustom[1], obj.MaterialCustom[2], obj.MaterialCustom[3]);
        }
        else
        {
            prevLocalPos = localPos;
            prevLocalNormal = localNormal;
        }

        Float4x4 skinCurr = IdentityMatrix();
        Float4x4 skinPrev = IdentityMatrix();
        if (ShaderDefines.IsDefined("AIBOU_SKINNED"))
        {
            if (drawConst.Padding1 == 0u)
            {
                uint boneCount = obj.BoneCount > 0u ? obj.BoneCount : drawConst.BoneCount;
                uint boneBase = obj.BoneCount > 0u ? obj.BoneBaseIndex : 0u;
                bool hasExtras = (obj.MotionHistoryPadding2 & 2u) != 0u;
                skinCurr = ComputeSkinCurrWithExtras(input.Bones, input.Weights, boneBase, boneCount, vertexId, hasExtras);
                if (hasMotionHistory)
                {
                    skinPrev = ComputeSkinPrevWithExtras(input.Bones, input.Weights, boneBase, boneCount, vertexId, hasExtras);
                }
                else
                {
                    skinPrev = skinCurr;
                }
            }
        }
        Float4 worldPos = Mul(Mul(skinCurr, new Float4(localPos, 1.0f)), obj.World);
        Float4 prevWorldPos = Mul(Mul(skinPrev, new Float4(prevLocalPos, 1.0f)), obj.PrevWorld);
        Float3 skinNormal = Mul(skinCurr, new Float4(Normalize(localNormal), 0.0f)).xyz;
        Float3 worldNormal = Normalize(Mul(new Float4(skinNormal, 0.0f), obj.World).xyz);
        Float3 skinTangent = Mul(skinCurr, new Float4(input.Tangent.xyz, 0.0f)).xyz;
        Float3 worldTangent = Normalize(Mul(new Float4(skinTangent, 0.0f), obj.World).xyz);
        Float2 texCoord = input.TexCoord;
        bool waterSurface = (obj.MotionHistoryPadding2 & 4u) != 0u;
        if (ShaderDefines.IsDefined("AIBOU_STANDARD_PBR"))
        {
            waterSurface = false;
        }
        if (ShaderDefines.IsDefined("AIBOU_SHADING_MTOON"))
        {
            waterSurface = false;
        }
        if (waterSurface)
        {
            Float4 water = LoadToonSubsurfaceProfile(obj.ExtraIndex);
            if (water.y > 0.0f)
            {
                Float2 phase = frameConst.FogParams.zw;
                float time = frameConst.LocalLightCounts.z * water.z;
                float previousTime = hasMotionHistory ? frameConst.LocalLightCounts.w * water.z : time;
                float height = WaterHeight(worldPos.xz, phase, time, water.x);
                float previousHeight = WaterHeight(prevWorldPos.xz, phase, previousTime, water.x);
                worldNormal = WaterNormal(worldPos.xz, phase, time, water.x);
                worldTangent = Normalize(new Float3(worldNormal.y, -worldNormal.x, 0.0f));
                worldPos.y += height;
                prevWorldPos.y += previousHeight;
                texCoord.x += height;
            }
        }
        o.Position = Mul(worldPos, frameConst.ViewProj);
        if (frameConst.VertexSnapResolution.x > 0.0f && frameConst.VertexSnapResolution.y > 0.0f && o.Position.w > 0.0001f)
        {
            Float2 ndc = o.Position.xy / o.Position.w;
            Float2 grid = frameConst.VertexSnapResolution.xy;
            o.Position.xy = (Floor((ndc * 0.5f + new Float2(0.5f)) * grid + new Float2(0.5f)) / grid * 2.0f - new Float2(1.0f)) * o.Position.w;
        }
        o.WorldPos = worldPos.xyz;
        o.RestPosition = input.Position;
        o.ObjectPosition = localPos;
        o.RestNormal = input.Normal;
        float viewDist = Length(worldPos.xyz - frameConst.CameraPos.xyz);
        o.FogFactor = frameConst.FogParams.y > frameConst.FogParams.x
            ? Saturate((viewDist - frameConst.FogParams.x) /
                Max(frameConst.FogParams.y - frameConst.FogParams.x, 0.001f)) : 0.0f;
        o.WorldNormal = worldNormal;
        o.WorldTangent = new Float4(worldTangent, input.Tangent.w);
        o.TexCoord = texCoord;
        o.AffineTexCoord = texCoord;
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

        /// <summary>The object-space mesh position before morphing and vertex modification.</summary>
        public Float3 RestPosition;

        /// <summary>The object-space position after morphing and vertex modification, before skinning.</summary>
        public Float3 ObjectPosition;

        /// <summary>The object-space mesh normal before morphing and skinning.</summary>
        public Float3 RestNormal;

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

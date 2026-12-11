using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>
/// Declares the vertex layouts and the skinning, morphing, and world transform shared by every built-in mesh pass, published
/// as the <c>Hlsl/Aibou/VertexFactory.hlsli</c> and <c>Wgsl/Aibou/VertexFactory.wgsli</c> include files.
/// </summary>
[ShaderModule(HlslPath = "Hlsl/Aibou/VertexFactory.hlsli", WgslPath = "Wgsl/Aibou/VertexFactory.wgsli")]
internal static partial class VertexFactoryModule
{
    /// <summary>
    /// Blends the current frame's skinning palette with up to four bone influences.
    /// </summary>
    /// <param name="b">The bone indices.</param>
    /// <param name="w">The bone weights.</param>
    /// <param name="boneCount">The number of bones in the palette; zero yields the identity matrix.</param>
    /// <returns>The blended skinning matrix.</returns>
    internal static Float4x4 ComputeSkinCurr(UInt4 b, Float4 w, uint boneCount)
    {
        if (boneCount == 0u)
        {
            return IdentityMatrix();
        }

        uint last = boneCount - 1u;
        return currBones[Min(b.x, last)] * w.x
            + currBones[Min(b.y, last)] * w.y
            + currBones[Min(b.z, last)] * w.z
            + currBones[Min(b.w, last)] * w.w;
    }

    /// <summary>
    /// Blends the previous frame's skinning palette with up to four bone influences.
    /// </summary>
    /// <param name="b">The bone indices.</param>
    /// <param name="w">The bone weights.</param>
    /// <param name="boneCount">The number of bones in the palette; zero yields the identity matrix.</param>
    /// <returns>The blended skinning matrix.</returns>
    internal static Float4x4 ComputeSkinPrev(UInt4 b, Float4 w, uint boneCount)
    {
        if (boneCount == 0u)
        {
            return IdentityMatrix();
        }

        uint last = boneCount - 1u;
        return prevBones[Min(b.x, last)] * w.x
            + prevBones[Min(b.y, last)] * w.y
            + prevBones[Min(b.z, last)] * w.z
            + prevBones[Min(b.w, last)] * w.w;
    }

    /// <summary>
    /// Transforms a mesh vertex into world and clip space, applying morph targets (<c>AIBOU_MORPH</c>) and skinning.
    /// </summary>
    /// <param name="input">The vertex attributes.</param>
    /// <returns>The interpolants consumed by the scene pixel shaders.</returns>
    internal static VSOutput EvaluateVertexFactory(VSInput input)
    {
        VSOutput o = default;
        Float3 localPos = input.Position;
        if (ShaderDefines.IsDefined("AIBOU_MORPH"))
        {
            localPos = localPos + input.Normal * (drawConst.Morph0 * 0.03f);
        }

        Float4x4 skinCurr = ComputeSkinCurr(input.Bones, input.Weights, drawConst.BoneCount);
        Float4x4 skinPrev = ComputeSkinPrev(input.Bones, input.Weights, drawConst.BoneCount);
        Float4 worldPos = Mul(Mul(skinCurr, new Float4(localPos, 1.0f)), frameConst.World);
        Float4 prevWorldPos = Mul(Mul(skinPrev, new Float4(localPos, 1.0f)), frameConst.PrevWorld);
        Float3 skinNormal = Mul(skinCurr, new Float4(input.Normal, 0.0f)).xyz;
        Float3 worldNormal = Normalize(Mul(new Float4(skinNormal, 0.0f), frameConst.World).xyz);
        Float3 skinTangent = Mul(skinCurr, new Float4(input.Tangent.xyz, 0.0f)).xyz;
        Float3 worldTangent = Normalize(Mul(new Float4(skinTangent, 0.0f), frameConst.World).xyz);
        o.Position = Mul(worldPos, frameConst.ViewProj);
        o.WorldPos = worldPos.xyz;
        o.WorldNormal = worldNormal;
        o.WorldTangent = new Float4(worldTangent, input.Tangent.w);
        o.TexCoord = input.TexCoord;
        o.CurrClip = o.Position;
        o.PrevClip = Mul(prevWorldPos, frameConst.PrevViewProj);
        o.Color = (input.Color.x == 0.0f && input.Color.y == 0.0f && input.Color.z == 0.0f && input.Color.w == 0.0f)
            ? new Float4(1.0f, 1.0f, 1.0f, 1.0f)
            : input.Color;
        o.TexCoord1 = input.TexCoord1;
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

        /// <summary>The world-space normal.</summary>
        public Float3 WorldNormal;

        /// <summary>The world-space tangent (xyz) and bitangent sign (w).</summary>
        public Float4 WorldTangent;

        /// <summary>The primary texture coordinate.</summary>
        public Float2 TexCoord;

        /// <summary>The current frame's clip-space position.</summary>
        public Float4 CurrClip;

        /// <summary>The previous frame's clip-space position.</summary>
        public Float4 PrevClip;

        /// <summary>The per-vertex color (RGBA).</summary>
        public Float4 Color;

        /// <summary>The secondary texture coordinate.</summary>
        public Float2 TexCoord1;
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

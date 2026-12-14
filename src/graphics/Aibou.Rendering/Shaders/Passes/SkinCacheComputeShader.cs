using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Pure-C# GPU compute shader that evaluates morph targets and 4-bone linear blend skinning once per frame
/// per unique deformed mesh, writing standard 104-byte <c>AibouVertex</c> records into the shared GPU skin cache
/// so all downstream shadow, depth, main, outline, and RSM passes read pre-skinned vertices with zero vertex-shader skinning ALU.
/// </summary>
[AibouShader("AibouSkinCache", LogicalPath = "SkinCache", Targets = ShaderTargets.All)]
internal static partial class SkinCacheComputeShader
{
    /// <summary>
    /// Scalar-packed 104-byte vertex record matching <c>AibouVertex</c> bit-for-bit on both HLSL and WGSL
    /// (avoids WGSL's 16-byte <c>vec3</c> storage alignment padding).
    /// </summary>
    internal struct SkinVertex
    {
        public float PosX;
        public float PosY;
        public float PosZ;
        public float NormX;
        public float NormY;
        public float NormZ;
        public float Uv0X;
        public float Uv0Y;
        public float TanX;
        public float TanY;
        public float TanZ;
        public float TanW;
        public uint BoneIndex0;
        public uint BoneIndex1;
        public uint BoneIndex2;
        public uint BoneIndex3;
        public float Weight0;
        public float Weight1;
        public float Weight2;
        public float Weight3;
        public float ColorR;
        public float ColorG;
        public float ColorB;
        public float ColorA;
        public float Uv1X;
        public float Uv1Y;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static SkinCacheConstants Constants;

    [ShaderBinding(0, 1, Register = 0)]
    private static GpuStructuredBuffer<SkinVertex> SrcVertices;

    [ShaderBinding(0, 2, Register = 1)]
    private static GpuStructuredBuffer<Float4x4> BoneMatrices;

    [ShaderBinding(0, 3, Register = 2)]
    private static GpuStructuredBuffer<Float4> MorphDeltas;

    [ShaderBinding(0, 4, Register = 0)]
    private static GpuRwStructuredBuffer<SkinVertex> DstVertices;

    /// <summary>Compute entry point deforming one vertex per thread.</summary>
    /// <param name="dtid">Global compute dispatch thread identifier.</param>
    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void SkinCacheCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint vid = dtid.x;
        if (vid >= Constants.VertexCount)
        {
            return;
        }

        SkinVertex v = SrcVertices[vid];
        Float3 pos = new Float3(v.PosX, v.PosY, v.PosZ);
        Float3 nrm = new Float3(v.NormX, v.NormY, v.NormZ);
        Float3 tan = new Float3(v.TanX, v.TanY, v.TanZ);

        // 1. Apply up to 8 active morph targets
        if (Constants.ActiveMorphCount > 0u && vid < Constants.MorphVertexCount)
        {
            uint count = Min(Constants.ActiveMorphCount, 8u);
            for (uint t = 0u; t < count; t++)
            {
                UInt4 indices = t < 4u ? Constants.MorphIndices0 : Constants.MorphIndices1;
                uint morphIndex = indices[(int)(t & 3u)];
                Float4 weights = t < 4u ? Constants.MorphWeights0 : Constants.MorphWeights1;
                float weight = weights[(int)(t & 3u)];
                uint offset = (morphIndex * Constants.MorphVertexCount + vid) * 2u;
                pos = pos + MorphDeltas[offset].xyz * weight;
                nrm = nrm + MorphDeltas[offset + 1u].xyz * weight;
            }
        }

        // 2. Apply 4-bone linear blend skinning
        if (Constants.BoneCount > 0u)
        {
            uint last = Constants.BoneCount - 1u;
            uint baseIdx = Constants.BoneBaseIndex;
            Float4x4 skin = BoneMatrices[baseIdx + Min(v.BoneIndex0, last)] * v.Weight0
                + BoneMatrices[baseIdx + Min(v.BoneIndex1, last)] * v.Weight1
                + BoneMatrices[baseIdx + Min(v.BoneIndex2, last)] * v.Weight2
                + BoneMatrices[baseIdx + Min(v.BoneIndex3, last)] * v.Weight3;

            pos = Mul(skin, new Float4(pos, 1.0f)).xyz;
            nrm = Normalize(Mul(skin, new Float4(Normalize(nrm), 0.0f)).xyz);
            tan = Normalize(Mul(skin, new Float4(tan, 0.0f)).xyz);
        }
        else
        {
            nrm = Normalize(nrm);
        }

        v.PosX = pos.x;
        v.PosY = pos.y;
        v.PosZ = pos.z;
        v.NormX = nrm.x;
        v.NormY = nrm.y;
        v.NormZ = nrm.z;
        v.TanX = tan.x;
        v.TanY = tan.y;
        v.TanZ = tan.z;

        DstVertices[Constants.DstVertexOffset + vid] = v;
    }
}

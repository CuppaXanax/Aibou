using Aibou.Shaders;
using Aibou.Rendering.Shaders.Modules.Lighting;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Deterministically packs each cluster's matching light indices into a bounded 16-bit stream.
/// </summary>
[AibouShader(Name = "AibouClusterCull")]
internal static partial class ClusterCullShader
{
    private const uint PackedLightIndicesPerWord = 2u;
    private const uint PackedLightIndexWordsPerCluster =
        LocalLightsModule.MaxLocalLights / PackedLightIndicesPerWord;

    internal struct ClusterAabb
    {
        public Float4 MinPoint;
        public Float4 MaxPoint;
    }

    internal struct ClusterCullConstants
    {
        public Float4x4 View;
        public UInt4 Dims;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ClusterCullConstants Constants;

    [ShaderBinding(0, 1, Register = 0)]
    private static GpuStructuredBuffer<ClusterAabb> ClusterAabbs;

    [ShaderBinding(0, 2, Register = 1)]
    private static GpuStructuredBuffer<LocalLightData> LocalLights;

    [ShaderBinding(0, 3, Register = 0)]
    private static GpuRwStructuredBuffer<UInt2> LightGridUav;

    [ShaderBinding(0, 4, Register = 1)]
    private static GpuRwStructuredBuffer<uint> ClusterLightIndicesUav;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void ClusterCullCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint ci = dtid.x;
        uint totalClusters = Constants.Dims.w;
        if (ci >= totalClusters)
        {
            return;
        }

        ClusterAabb aabb = ClusterAabbs[ci];
        uint lightCount = Min(Constants.Dims.x, LocalLightsModule.MaxLocalLights);
        uint baseOffset = ci * PackedLightIndexWordsPerCluster;
        uint count = 0u;
        uint firstLightInWord = 0u;

        for (uint li = 0u; li < lightCount; li++)
        {
            LocalLightData light = LocalLights[li];
            float range = light.PositionAndRange.w;
            if (range <= 0.0f)
            {
                continue;
            }

            Float3 viewPos = Mul(new Float4(light.PositionAndRange.xyz, 1.0f), Constants.View).xyz;
            Float3 closest = Clamp(viewPos, aabb.MinPoint.xyz, aabb.MaxPoint.xyz);
            Float3 delta = viewPos - closest;
            float distSq = Dot(delta, delta);
            if (distSq <= range * range)
            {
                if ((count % PackedLightIndicesPerWord) == 0u)
                {
                    firstLightInWord = li;
                }
                else
                {
                    ClusterLightIndicesUav[baseOffset + count / PackedLightIndicesPerWord] =
                        firstLightInWord | (li << 16);
                }

                count += 1u;
            }
        }

        if ((count % PackedLightIndicesPerWord) != 0u)
        {
            ClusterLightIndicesUav[baseOffset + count / PackedLightIndicesPerWord] = firstLightInWord;
        }

        LightGridUav[ci] = new UInt2(baseOffset, count);
    }
}

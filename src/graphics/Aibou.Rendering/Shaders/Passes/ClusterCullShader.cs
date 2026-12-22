using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Deterministically assigns active local point and spot lights to each 3D froxel cluster without atomics.
/// </summary>
[AibouShader(Name = "AibouClusterCull")]
internal static partial class ClusterCullShader
{
    private const uint MaxLightsPerCluster = 128u;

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
    private static GpuRwStructuredBuffer<uint> LightIndexListUav;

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
        uint lightCount = Constants.Dims.x;
        uint baseOffset = ci * MaxLightsPerCluster;
        uint count = 0u;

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
                // Publish the full count so consumers can distinguish overflow from an exact fit.
                if (count < MaxLightsPerCluster)
                {
                    LightIndexListUav[baseOffset + count] = li;
                }
                count += 1u;
            }
        }

        LightGridUav[ci] = new UInt2(baseOffset, count);
    }
}

using Aibou.Shaders;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Virtualized geometry DAG LOD-cut, frustum cull, and hybrid HW/SW rasterizer routing compute shader (HLSL SM 6.6 only).
/// </summary>
[AibouShader(Name = "AibouDagCull", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class DagCullShader
{
    [ShaderBinding(0, 0)]
    private static GpuStructuredBuffer<ClusterNode> Clusters;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.PageFlagsBindlessIdx")]
    private static GpuStructuredBuffer<uint> PageFlags;

    [ShaderBinding(2, 0)]
    private static GpuRwStructuredBuffer<uint> VisibleClustersUav;

    [ShaderBinding(2, 1)]
    private static GpuRwStructuredBuffer<uint> IndirectArgsUav;

    [ConstantBuffer]
    [ShaderBinding(3, 1)]
    private static VisibilityConstants Constants;

    private static float ProjectedPixelError(Float3 center, float radius, float worldError)
    {
        if (Constants.IsOrthographic != 0u)
        {
            return worldError * Constants.ProjScaleY;
        }

        float dist = ShaderMath.Max(0.25f, ShaderMath.Length(Constants.CameraPos.xyz - center) - radius);
        return (worldError * Constants.ProjScaleY) / dist;
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void DagCullCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint clusterIdx = dtid.x;
        if (clusterIdx >= Constants.ClusterCount)
        {
            return;
        }

        ClusterNode c = Clusters[clusterIdx];

        // 0. Page residency check & coarse-parent fallback when geometry streaming is enabled.
        bool allChildrenResident = true;
        if (Constants.UsePageStreaming != 0u)
        {
            uint flags = PageFlags[c.Reserved];
            if ((flags & 1u) == 0u)
            {
                return;
            }

            allChildrenResident = (flags & 2u) != 0u;
        }

        // 1. Monotonic shared-group screen-space pixel-error DAG cut (with coarse-parent streaming fallback).
        float selfPx = ProjectedPixelError(c.BoundsCenter, c.BoundsRadius, c.SelfError);
        float parentPx = c.ParentError >= 1e30f ? 1e30f : ProjectedPixelError(c.ParentBoundsCenter, c.ParentBoundsRadius, c.ParentError);
        bool cutAccept = (selfPx <= Constants.ErrorThresholdPixels) || (Constants.UsePageStreaming != 0u && !allChildrenResident);
        if (!(cutAccept && parentPx > Constants.ErrorThresholdPixels))
        {
            return;
        }

        // 2. Exact clip-space frustum sphere cull using sqrt(Pii^2 + 1) per-axis margins.
        Float4 clipCenter = ShaderMath.Mul(new Float4(c.BoundsCenter, 1.0f), Constants.ViewProj);
        if (clipCenter.w < -c.BoundsRadius)
        {
            return;
        }

        if (ShaderMath.Abs(clipCenter.x) > clipCenter.w + c.BoundsRadius * Constants.FrustumScaleX)
        {
            return;
        }

        if (ShaderMath.Abs(clipCenter.y) > clipCenter.w + c.BoundsRadius * Constants.FrustumScaleY)
        {
            return;
        }

        // 3. Hybrid HW / SW rasterizer routing based on projected average triangle edge length (pixels).
        bool isOrthographic = Constants.IsOrthographic != 0u;
        float projectedDiameterPixels = 2.0f * c.BoundsRadius * Constants.ProjScaleY;
        bool nearCamera = isOrthographic
            ? ShaderMath.Length(Constants.CameraPos.xyz - c.BoundsCenter) < (c.BoundsRadius * 1.5f)
            : clipCenter.w < (c.BoundsRadius * 1.5f);
        if (!isOrthographic)
        {
            float dist = ShaderMath.Max(0.25f, ShaderMath.Length(Constants.CameraPos.xyz - c.BoundsCenter) - c.BoundsRadius);
            projectedDiameterPixels /= dist;
        }

        float avgTriEdgePx = projectedDiameterPixels / ShaderMath.Max(1.0f, ShaderMath.Sqrt((float)c.TriangleCount));
        bool useHw = (Constants.HwRasterThresholdPx < 1e7f) && (nearCamera || avgTriEdgePx >= Constants.HwRasterThresholdPx);

        if (useHw)
        {
            GpuInterlocked.Add(ref IndirectArgsUav[5], 1u, out uint hwSlot);
            if (hwSlot < Constants.ClusterCount)
            {
                VisibleClustersUav[Constants.ClusterCount + hwSlot] = clusterIdx;
            }
        }
        else
        {
            GpuInterlocked.Add(ref IndirectArgsUav[0], 1u, out uint slot);
            if (slot < 65535u)
            {
                VisibleClustersUav[slot] = clusterIdx;
            }
            else
            {
                GpuInterlocked.Min(ref IndirectArgsUav[0], 65535u);
            }
        }
    }

    /// <summary>GPU DAG cluster node (64 bytes, mirrors <c>VirtualClusterNode</c>).</summary>
    internal struct ClusterNode
    {
        public Float3 BoundsCenter;
        public float BoundsRadius;
        public Float3 ParentBoundsCenter;
        public float ParentBoundsRadius;
        public uint IndexOffset;
        public uint TriangleCount;
        public float SelfError;
        public float ParentError;
        public uint LodLevel;
        public uint GroupId;
        public uint MaterialSlot;
        public uint Reserved;
    }
}

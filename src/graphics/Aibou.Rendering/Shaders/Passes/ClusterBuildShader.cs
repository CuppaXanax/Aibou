using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Builds view-space axis-aligned bounding boxes for the 3D froxel cluster grid.
/// </summary>
[AibouShader(Name = "AibouClusterBuild", Targets = ShaderTargets.Hlsl)]
internal static partial class ClusterBuildShader
{
    internal struct ClusterAabb
    {
        public Float4 MinPoint;
        public Float4 MaxPoint;
    }

    internal struct ClusterBuildConstants
    {
        public Float4x4 InvProj;
        public Float4 ZParams;
        public UInt4 Dims;
        public float CameraNear;
        public float CameraFar;
        public Float2 Pad;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ClusterBuildConstants Constants;

    [ShaderBinding(0, 0)]
    private static GpuRwStructuredBuffer<ClusterAabb> ClusterAabbsUav;

    private static Float3 ScreenNdcToViewRay(float ndcX, float ndcY)
    {
        Float4 p = Mul(new Float4(ndcX, ndcY, 1.0f, 1.0f), Constants.InvProj);
        return p.xyz / p.w;
    }

    private static Float3 IntersectViewDepth(Float3 viewRay, float depth)
    {
        float t = -depth / viewRay.z;
        return viewRay * t;
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void ClusterBuildCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint ci = dtid.x;
        uint totalClusters = Constants.Dims.w;
        if (ci >= totalClusters)
        {
            return;
        }

        uint dimX = Constants.Dims.x;
        uint dimY = Constants.Dims.y;
        uint dimZ = Constants.Dims.z;

        uint sliceSize = dimX * dimY;
        uint tz = ci / sliceSize;
        uint rem = ci - tz * sliceSize;
        uint ty = rem / dimX;
        uint tx = rem - ty * dimX;

        float u0 = (float)tx / (float)dimX;
        float u1 = (float)(tx + 1u) / (float)dimX;
        float v0 = (float)ty / (float)dimY;
        float v1 = (float)(ty + 1u) / (float)dimY;

        float ndcX0 = u0 * 2.0f - 1.0f;
        float ndcX1 = u1 * 2.0f - 1.0f;
        float ndcY0 = 1.0f - v1 * 2.0f;
        float ndcY1 = 1.0f - v0 * 2.0f;

        float zNear = Constants.ZParams.z;
        float zFar = Constants.ZParams.w;
        float ratio = zFar / zNear;
        float sliceNear = zNear * Pow(ratio, (float)tz / (float)dimZ);
        float sliceFar = zNear * Pow(ratio, (float)(tz + 1u) / (float)dimZ);
        if (tz == 0u)
        {
            sliceNear = Min(sliceNear, Constants.CameraNear);
        }

        if (tz == dimZ - 1u)
        {
            sliceFar = Max(sliceFar, Constants.CameraFar);
        }

        Float3 r00 = ScreenNdcToViewRay(ndcX0, ndcY0);
        Float3 r10 = ScreenNdcToViewRay(ndcX1, ndcY0);
        Float3 r01 = ScreenNdcToViewRay(ndcX0, ndcY1);
        Float3 r11 = ScreenNdcToViewRay(ndcX1, ndcY1);

        Float3 c0 = IntersectViewDepth(r00, sliceNear);
        Float3 c1 = IntersectViewDepth(r10, sliceNear);
        Float3 c2 = IntersectViewDepth(r01, sliceNear);
        Float3 c3 = IntersectViewDepth(r11, sliceNear);
        Float3 c4 = IntersectViewDepth(r00, sliceFar);
        Float3 c5 = IntersectViewDepth(r10, sliceFar);
        Float3 c6 = IntersectViewDepth(r01, sliceFar);
        Float3 c7 = IntersectViewDepth(r11, sliceFar);

        Float3 minP = Min(Min(Min(c0, c1), Min(c2, c3)), Min(Min(c4, c5), Min(c6, c7)));
        Float3 maxP = Max(Max(Max(c0, c1), Max(c2, c3)), Max(Max(c4, c5), Max(c6, c7)));

        ClusterAabb aabb;
        aabb.MinPoint = new Float4(minP, 0.0f);
        aabb.MaxPoint = new Float4(maxP, 0.0f);
        ClusterAabbsUav[ci] = aabb;
    }
}

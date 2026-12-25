using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Builds view-space axis-aligned bounding boxes for the 3D froxel cluster grid.
/// </summary>
[AibouShader(Name = "AibouClusterBuild")]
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

    [ShaderBinding(0, 1, Register = 0)]
    private static GpuRwStructuredBuffer<ClusterAabb> ClusterAabbsUav;

    private static Float3 ScreenNdcToViewAtDepth(float ndcX, float ndcY, float depth)
    {
        Float4 nearH = Mul(new Float4(ndcX, ndcY, 0.0f, 1.0f), Constants.InvProj);
        Float4 farH = Mul(new Float4(ndcX, ndcY, 1.0f, 1.0f), Constants.InvProj);
        Float3 nearP = nearH.xyz / nearH.w;
        Float3 farP = farH.xyz / farH.w;
        float zSpan = farP.z - nearP.z;
        float t = Abs(zSpan) > 1e-6f ? (-depth - nearP.z) / zSpan : 0.0f;
        return nearP + (farP - nearP) * t;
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

        Float3 c0 = ScreenNdcToViewAtDepth(ndcX0, ndcY0, sliceNear);
        Float3 c1 = ScreenNdcToViewAtDepth(ndcX1, ndcY0, sliceNear);
        Float3 c2 = ScreenNdcToViewAtDepth(ndcX0, ndcY1, sliceNear);
        Float3 c3 = ScreenNdcToViewAtDepth(ndcX1, ndcY1, sliceNear);
        Float3 c4 = ScreenNdcToViewAtDepth(ndcX0, ndcY0, sliceFar);
        Float3 c5 = ScreenNdcToViewAtDepth(ndcX1, ndcY0, sliceFar);
        Float3 c6 = ScreenNdcToViewAtDepth(ndcX0, ndcY1, sliceFar);
        Float3 c7 = ScreenNdcToViewAtDepth(ndcX1, ndcY1, sliceFar);

        Float3 minP = Min(Min(Min(c0, c1), Min(c2, c3)), Min(Min(c4, c5), Min(c6, c7)));
        Float3 maxP = Max(Max(Max(c0, c1), Max(c2, c3)), Max(Max(c4, c5), Max(c6, c7)));

        ClusterAabb aabb;
        aabb.MinPoint = new Float4(minP, 0.0f);
        aabb.MaxPoint = new Float4(maxP, 0.0f);
        ClusterAabbsUav[ci] = aabb;
    }
}

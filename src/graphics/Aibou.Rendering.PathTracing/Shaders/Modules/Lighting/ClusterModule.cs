using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// Declares 3D froxel cluster addressing and logarithmic depth slicing helpers shared by clustered forward shading.
/// </summary>
[ShaderModule("Aibou/Lighting/Clusters")]
internal static partial class ClusterModule
{
    /// <summary>
    /// Computes the logarithmic depth slice index for a positive linear view-space depth.
    /// </summary>
    /// <param name="viewDepth">The positive linear view-space depth.</param>
    /// <returns>The clamped slice index in <c>[0, ClusterDims.z - 1]</c>.</returns>
    internal static uint ComputeClusterSlice(float viewDepth)
    {
        float z = Max(viewDepth, lightingConst.ClusterZParams.z);
        float sliceF = Floor(Log(z) * lightingConst.ClusterZParams.x + lightingConst.ClusterZParams.y);
        float maxSlice = (float)(lightingConst.ClusterDims.z - 1u);
        return (uint)Clamp(sliceF, 0.0f, maxSlice);
    }

    /// <summary>
    /// Computes the flat cluster buffer index for a world-space fragment position in the active view.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded fragment.</param>
    /// <returns>The flat cluster index into <c>lightGrid</c>.</returns>
    internal static uint ComputeClusterIndex(Float3 worldPos)
    {
        Float4 clip = Mul(new Float4(worldPos, 1.0f), frameConst.ViewProj);
        Float2 ndc = clip.xy / Max(Abs(clip.w), 1e-6f);
        Float2 uv = new Float2(ndc.x * 0.5f + 0.5f, 0.5f - ndc.y * 0.5f);

        uint dimX = lightingConst.ClusterDims.x;
        uint dimY = lightingConst.ClusterDims.y;
        uint tx = (uint)Clamp(Floor(uv.x * (float)dimX), 0.0f, (float)(dimX - 1u));
        uint ty = (uint)Clamp(Floor(uv.y * (float)dimY), 0.0f, (float)(dimY - 1u));

        float viewDepth = Max(Dot(worldPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz), 0.001f);
        uint tz = ComputeClusterSlice(viewDepth);

        return tx + ty * dimX + tz * dimX * dimY;
    }
}

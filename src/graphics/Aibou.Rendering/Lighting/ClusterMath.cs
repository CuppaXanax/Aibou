using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Shared 3D froxel cluster grid dimensions and logarithmic Z-slicing helpers mirroring the GPU cluster module.
/// </summary>
internal static class ClusterMath
{
    /// <summary>Number of horizontal screen-space cluster tiles.</summary>
    public const uint GridX = 16u;

    /// <summary>Number of vertical screen-space cluster tiles.</summary>
    public const uint GridY = 9u;

    /// <summary>Number of logarithmic depth slices.</summary>
    public const uint GridZ = 24u;

    /// <summary>Total number of clusters in the 3D froxel grid (16 x 9 x 24 = 3,456).</summary>
    public const uint TotalClusters = GridX * GridY * GridZ;

    /// <summary>Number of 16-bit light indices packed into each 32-bit word.</summary>
    public const uint PackedLightIndicesPerWord = 2u;

    /// <summary>Number of 32-bit words needed to store the maximum local-light indices for one cluster.</summary>
    public const uint PackedLightIndexWordsPerCluster =
        RenderScene.MaxLocalLights / (int)PackedLightIndicesPerWord;

    /// <summary>Exact byte size of the bounded packed clustered-light index buffer.</summary>
    public const ulong PackedClusterLightIndexBufferBytes =
        (ulong)TotalClusters * PackedLightIndexWordsPerCluster * sizeof(uint);

    /// <summary>Default number of shared local shadow atlas slots, preserving the original 4 x 4 atlas layout.</summary>
    public const int MaxLocalShadowSlots = 16;

    /// <summary>Maximum budget supported by the local-light staging and atlas layout.</summary>
    public const int MaxSupportedLocalShadowSlots = 1024;

    /// <summary>Number of consecutive atlas tiles required by one point-light shadow cube.</summary>
    public const int PointShadowFaceCount = 6;

    /// <summary>Maximum number of complete point-shadow cubes supported by the slot budget.</summary>
    public const int MaxShadowedPointLights = MaxSupportedLocalShadowSlots / PointShadowFaceCount;

    /// <summary>Gets the square tile-grid width needed for a slot budget.</summary>
    public static int GetLocalShadowGridSize(int slotBudget) =>
        (int)MathF.Ceiling(MathF.Sqrt(System.Math.Clamp(slotBudget, 1, MaxSupportedLocalShadowSlots)));

    /// <summary>
    /// Computes the logarithmic depth-slicing scale, bias, and clamped near/far range for the cluster grid.
    /// </summary>
    /// <param name="cameraNear">Camera near clip plane distance.</param>
    /// <param name="cameraFar">Camera far clip plane distance.</param>
    /// <param name="clusterMaxDistance">Configured maximum clustering distance.</param>
    /// <param name="near">Effective positive near distance.</param>
    /// <param name="far">Effective positive far distance strictly greater than <paramref name="near"/>.</param>
    /// <param name="sliceScale">Logarithmic slice scale factor <c>GridZ / ln(far / near)</c>.</param>
    /// <param name="sliceBias">Logarithmic slice bias <c>-GridZ * ln(near) / ln(far / near)</c>.</param>
    public static void ComputeZParams(
        float cameraNear,
        float cameraFar,
        float clusterMaxDistance,
        out float near,
        out float far,
        out float sliceScale,
        out float sliceBias)
    {
        near = MathF.Max(cameraNear, 0.01f);
        float maxFar = MathF.Min(cameraFar, MathF.Max(clusterMaxDistance, near + 0.1f));
        far = MathF.Max(maxFar, near + 0.1f);
        float invLogRatio = GridZ / MathF.Log(far / near);
        sliceScale = invLogRatio;
        sliceBias = -MathF.Log(near) * invLogRatio;
    }

    /// <summary>
    /// Maps a positive linear view-space depth to its logarithmic cluster Z slice index in <c>[0, GridZ - 1]</c>.
    /// </summary>
    /// <param name="viewDepth">Positive linear view-space depth.</param>
    /// <param name="near">Effective near distance from <see cref="ComputeZParams"/>.</param>
    /// <param name="sliceScale">Logarithmic slice scale from <see cref="ComputeZParams"/>.</param>
    /// <param name="sliceBias">Logarithmic slice bias from <see cref="ComputeZParams"/>.</param>
    /// <returns>Clamped cluster Z slice index in <c>[0, 23]</c>.</returns>
    public static uint ComputeSlice(float viewDepth, float near, float sliceScale, float sliceBias)
    {
        float z = MathF.Max(viewDepth, near);
        float f = MathF.Floor(MathF.Log(z) * sliceScale + sliceBias);
        int slice = (int)f;
        if (slice < 0)
        {
            return 0u;
        }

        if (slice >= (int)GridZ)
        {
            return GridZ - 1u;
        }

        return (uint)slice;
    }

    /// <summary>
    /// Computes the near and far linear view-space depths bounding a logarithmic cluster slice.
    /// </summary>
    /// <param name="slice">Slice index in <c>[0, GridZ - 1]</c>.</param>
    /// <param name="near">Effective near distance.</param>
    /// <param name="far">Effective far distance.</param>
    /// <param name="sliceNear">Near boundary depth of the slice.</param>
    /// <param name="sliceFar">Far boundary depth of the slice.</param>
    public static void ComputeSliceBounds(uint slice, float near, float far, out float sliceNear, out float sliceFar)
    {
        float ratio = far / near;
        sliceNear = near * MathF.Pow(ratio, slice / (float)GridZ);
        sliceFar = near * MathF.Pow(ratio, (slice + 1u) / (float)GridZ);
    }

    /// <summary>
    /// Computes the flat cluster buffer index from 3D cluster coordinates.
    /// </summary>
    /// <param name="x">Horizontal tile coordinate in <c>[0, 15]</c>.</param>
    /// <param name="y">Vertical tile coordinate in <c>[0, 8]</c>.</param>
    /// <param name="z">Depth slice coordinate in <c>[0, 23]</c>.</param>
    /// <returns>Flat index in <c>[0, 3455]</c>.</returns>
    public static uint FlattenIndex(uint x, uint y, uint z) =>
        x + y * GridX + z * GridX * GridY;

    /// <summary>
    /// Computes the deterministic shadow priority score for a spot light.
    /// </summary>
    /// <param name="cameraPos">Camera world-space position.</param>
    /// <param name="lightPos">Spot light world-space position.</param>
    /// <param name="intensity">Spot light intensity.</param>
    /// <param name="range">Spot light attenuation range.</param>
    /// <returns>Priority score <c>intensity * range^2 / max(dist^2, 1)</c>.</returns>
    public static float ComputeSpotShadowScore(Vector3 cameraPos, Vector3 lightPos, float intensity, float range)
    {
        float distSq = Vector3.DistanceSquared(cameraPos, lightPos);
        return intensity * range * range / MathF.Max(distSq, 1.0f);
    }

    /// <summary>
    /// Computes the deterministic shadow priority score for a point light.
    /// </summary>
    /// <param name="cameraPos">Camera world-space position.</param>
    /// <param name="lightPos">Point light world-space position.</param>
    /// <param name="intensity">Point light intensity.</param>
    /// <param name="range">Point light attenuation range.</param>
    /// <returns>Priority score <c>intensity * range^2 / max(dist^2, 1)</c>.</returns>
    public static float ComputePointShadowScore(Vector3 cameraPos, Vector3 lightPos, float intensity, float range)
    {
        float distSq = Vector3.DistanceSquared(cameraPos, lightPos);
        return intensity * range * range / MathF.Max(distSq, 1.0f);
    }

    /// <summary>Gets the direction for a point-shadow cube face in +X, -X, +Y, -Y, +Z, -Z order.</summary>
    public static Vector3 GetPointShadowFaceDirection(int face) => face switch
    {
        0 => Vector3.UnitX,
        1 => -Vector3.UnitX,
        2 => Vector3.UnitY,
        3 => -Vector3.UnitY,
        4 => Vector3.UnitZ,
        5 => -Vector3.UnitZ,
        _ => throw new ArgumentOutOfRangeException(nameof(face))
    };

    /// <summary>Gets a stable up vector for a point-shadow cube face in +X, -X, +Y, -Y, +Z, -Z order.</summary>
    public static Vector3 GetPointShadowFaceUp(int face) => face switch
    {
        0 or 1 or 4 or 5 => Vector3.UnitY,
        2 => -Vector3.UnitZ,
        3 => Vector3.UnitZ,
        _ => throw new ArgumentOutOfRangeException(nameof(face))
    };

    /// <summary>
    /// Clamps the local shadow atlas dimension to at least 64 pixels and rounds it down to a multiple of 4.
    /// </summary>
    /// <param name="requestedSize">The configured atlas width and height in pixels.</param>
    /// <returns>The normalized atlas dimension (at least 64 and divisible by 4).</returns>
    public static uint NormalizeLocalShadowAtlasSize(uint requestedSize) =>
        (System.Math.Max(64u, requestedSize) / 4u) * 4u;
}

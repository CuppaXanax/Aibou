namespace Aibou.Navigation;

/// <summary>
/// Configuration parameters controlling navigation mesh voxelization and polygon generation.
/// </summary>
/// <param name="CellSize">Horizontal voxel size in world meters (smaller = more accurate, slower bake).</param>
/// <param name="CellHeight">Vertical voxel size in world meters.</param>
/// <param name="AgentHeight">Minimum ceiling clearance required for agents to walk beneath geometry, in meters.</param>
/// <param name="AgentRadius">Agent collision radius used to erode walkable edges away from walls, in meters.</param>
/// <param name="AgentMaxClimb">Maximum ledge/step height an agent can climb, in meters.</param>
/// <param name="AgentMaxSlopeDegrees">Maximum walkable slope angle in degrees (0–89).</param>
/// <param name="RegionMinArea">Minimum number of cells allowed to form isolated island regions.</param>
/// <param name="RegionMergeArea">Regions with fewer cells than this will be merged into larger neighbors.</param>
/// <param name="EdgeMaxLength">Maximum allowed length for contour edges along the mesh border, in meters.</param>
/// <param name="EdgeMaxError">Maximum distance a simplified contour's border edges may deviate from raw contours.</param>
/// <param name="MaxVertsPerPoly">Maximum number of vertices per navigation polygon (3–6).</param>
/// <param name="DetailSampleDist">Sampling distance used when generating the height detail mesh, in meters.</param>
/// <param name="DetailSampleMaxError">Maximum height deviation allowed for the detail mesh, in meters.</param>
public readonly record struct NavMeshBakeSettings(
    float CellSize = 0.3f,
    float CellHeight = 0.2f,
    float AgentHeight = 2.0f,
    float AgentRadius = 0.6f,
    float AgentMaxClimb = 0.9f,
    float AgentMaxSlopeDegrees = 45.0f,
    int RegionMinArea = 8,
    int RegionMergeArea = 20,
    float EdgeMaxLength = 12.0f,
    float EdgeMaxError = 1.3f,
    int MaxVertsPerPoly = 6,
    float DetailSampleDist = 6.0f,
    float DetailSampleMaxError = 1.0f)
{
    /// <summary>Initializes a new <see cref="NavMeshBakeSettings"/> with standard humanoid defaults.</summary>
    public NavMeshBakeSettings()
        : this(0.3f, 0.2f, 2.0f, 0.6f, 0.9f, 45.0f, 8, 20, 12.0f, 1.3f, 6, 6.0f, 1.0f)
    {
    }

    /// <summary>Gets standard humanoid-scale navigation mesh bake settings.</summary>
    public static NavMeshBakeSettings Default => new();
}

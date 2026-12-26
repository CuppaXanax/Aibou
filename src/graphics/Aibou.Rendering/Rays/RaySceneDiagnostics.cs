namespace Aibou.Rendering.Rays;

/// <summary>Reports how the hardware ray-tracing scene represented the active render scene in the latest updated frame.</summary>
/// <remarks>
/// Every active instance is either counted in <see cref="Instances"/> or in one of the omission counts. The approximation
/// counts describe instances that are present in ray effects but do not match their raster appearance exactly.
/// </remarks>
public readonly record struct RaySceneDiagnostics
{
    /// <summary>Gets the number of instances that ray effects can hit.</summary>
    public int Instances { get; init; }

    /// <summary>Gets the number of instanced triangles that ray effects can hit.</summary>
    public long Triangles { get; init; }

    /// <summary>Gets the number of instances omitted because their mesh is not uploaded yet or has no triangles.</summary>
    public int OmittedMeshUnavailable { get; init; }

    /// <summary>Gets the number of instances omitted because an acceleration structure could not be created.</summary>
    public int OmittedAccelerationStructureUnavailable { get; init; }

    /// <summary>Gets the number of instances traced in their rest pose because no deformation data was available.</summary>
    public int RestPoseInstances { get; init; }

    /// <summary>
    /// Gets the number of instances whose authored graph, surface evaluator, coverage, or lighting is approximated by the
    /// built-in material parameters and textures of the same lighting model.
    /// </summary>
    public int ApproximatedSurfaces { get; init; }

    /// <summary>Gets the number of instances traced without the displacement their vertex shader applies.</summary>
    public int IgnoredVertexModifiers { get; init; }

    /// <summary>Gets the number of virtual-geometry instances traced with a cut coarser than their leaf clusters.</summary>
    public int CoarseVirtualGeometry { get; init; }

    /// <summary>Gets the number of animated acceleration structures updated in place this frame.</summary>
    public int RefitCount { get; init; }

    /// <summary>Gets the number of acceleration structures built this frame.</summary>
    public int BuildCount { get; init; }

    /// <summary>Gets whether every active instance is present without a known approximation.</summary>
    public bool IsExact => OmittedMeshUnavailable + OmittedAccelerationStructureUnavailable + RestPoseInstances +
        ApproximatedSurfaces + IgnoredVertexModifiers + CoarseVirtualGeometry == 0;
}

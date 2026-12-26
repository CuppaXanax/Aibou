namespace Aibou.Rendering.RenderGraph;

/// <summary>Describes the outcome of an opt-in render-graph resource inspection.</summary>
public enum RenderGraphInspectionStatus
{
    /// <summary>The requested resource data was read successfully.</summary>
    Success,
    /// <summary>The named resource was not declared or used in the captured frame.</summary>
    ResourceNotFound,
    /// <summary>The resource format or texture layout is not supported by this inspector.</summary>
    UnsupportedResource,
    /// <summary>The backend could not read back this resource.</summary>
    ReadbackUnavailable,
    /// <summary>The resource exceeds the configured inspection byte limit.</summary>
    ByteLimitExceeded,
    /// <summary>A later resource reused the same transient allocation before frame completion.</summary>
    TransientAllocationReused,
    /// <summary>The requested frame was replaced before its content was captured.</summary>
    SnapshotExpired
}

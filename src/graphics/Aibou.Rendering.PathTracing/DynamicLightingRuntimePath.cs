namespace Aibou.Rendering.Dynamic;

/// <summary>Selected lighting path when dynamic lighting is requested.</summary>
public enum DynamicLightingRuntimePath
{
    /// <summary>Dynamic lighting is disabled.</summary>
    Disabled,
    /// <summary>GPU ray-query transport is active.</summary>
    GpuPathTracing,
    /// <summary>GPU transport is unavailable; standard raster lighting remains active.</summary>
    RasterLightingFallback,
    /// <summary>GPU compute traversal provides dynamic transport without hardware ray queries.</summary>
    GpuComputeTraversal
}

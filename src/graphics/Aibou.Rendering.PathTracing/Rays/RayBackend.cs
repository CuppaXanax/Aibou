namespace Aibou.Rendering.Rays;

/// <summary>Traversal policy for standalone geometry queries.</summary>
public enum RayBackend
{
    /// <summary>Use the CPU BVH without a graphics device.</summary>
    Cpu,
    /// <summary>Use inline hardware queries when available, otherwise report the reason and use the CPU.</summary>
    PreferHardware,
    /// <summary>Require hardware queries. Missing capabilities or a missing archived program are errors.</summary>
    Hardware
}

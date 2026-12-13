namespace Aibou.Rendering;

/// <summary>
/// Specifies per-view rendering options for a <see cref="RenderView"/>.
/// </summary>
[Flags]
public enum RenderViewFlags : uint
{
    /// <summary>The none option.</summary>
    None = 0,
    /// <summary>The no motion vectors option.</summary>
    NoMotionVectors = 1u << 0,
    /// <summary>The oblique projection option.</summary>
    ObliqueProjection = 1u << 1,
    /// <summary>The stencil test equal option.</summary>
    StencilTestEqual = 1u << 2
}

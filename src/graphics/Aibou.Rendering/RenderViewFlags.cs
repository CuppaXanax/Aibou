namespace Aibou.Rendering;

/// <summary>
/// Specifies per-view rendering options for a <see cref="RenderView"/>.
/// </summary>
[Flags]
public enum RenderViewFlags : uint
{
    None = 0,
    NoMotionVectors = 1u << 0,
    ObliqueProjection = 1u << 1,
    StencilTestEqual = 1u << 2
}

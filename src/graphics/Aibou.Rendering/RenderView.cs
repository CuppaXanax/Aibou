using System.Numerics;
using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>
/// Describes a single camera view rendered during the main geometry pass, including viewport, culling mask, and stencil test configuration.
/// </summary>
public struct RenderView
{
    public Matrix4x4 View;
    public Matrix4x4 Proj;
    public Matrix4x4 ViewProj;
    public Matrix4x4 PrevViewProj;
    public Vector3 Position;
    public RhiViewport Viewport;
    public byte StencilRef;
    public uint CullMask;
    public RenderViewFlags Flags;

    /// <summary>
    /// Creates a <see cref="RenderView"/> derived from a <see cref="CameraState"/>.
    /// </summary>
    public static RenderView FromCamera(in CameraState camera) => new()
    {
        View = camera.ViewMatrix,
        Proj = camera.ProjectionMatrix,
        ViewProj = camera.ViewProjectionMatrix,
        PrevViewProj = camera.PreviousViewProjectionMatrix,
        Position = camera.Position,
        Viewport = new RhiViewport(0f, 0f, camera.ViewportWidth, camera.ViewportHeight),
        StencilRef = 0,
        CullMask = uint.MaxValue,
        Flags = RenderViewFlags.None
    };
}

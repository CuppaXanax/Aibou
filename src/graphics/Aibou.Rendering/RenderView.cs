using System.Numerics;
using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>
/// Describes a single camera view rendered during the main geometry pass, including viewport, culling mask, and stencil test configuration.
/// </summary>
public struct RenderView
{
    /// <summary>The view.</summary>
    public Matrix4x4 View;
    /// <summary>The proj.</summary>
    public Matrix4x4 Proj;
    /// <summary>The view proj.</summary>
    public Matrix4x4 ViewProj;
    /// <summary>The prev view proj.</summary>
    public Matrix4x4 PrevViewProj;
    /// <summary>The position.</summary>
    public Vector3 Position;
    /// <summary>The viewport.</summary>
    public RhiViewport Viewport;
    /// <summary>The stencil ref.</summary>
    public byte StencilRef;
    /// <summary>The cull mask.</summary>
    public uint CullMask;
    /// <summary>The flags.</summary>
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

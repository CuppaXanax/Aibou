using System.Numerics;
using Aibou.Core.Math;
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
    /// <summary>Gets the view-space bounds represented by this view.</summary>
    public BoundingBox ViewBounds;

    /// <summary>Gets the active presentation rectangle.</summary>
    public readonly RenderPresentation Presentation => new(
        (uint)MathF.Max(0, Viewport.Width), (uint)MathF.Max(0, Viewport.Height),
        (uint)MathF.Max(0, Viewport.Width), (uint)MathF.Max(0, Viewport.Height));

    /// <summary>
    /// Creates a <see cref="RenderView"/> derived from a <see cref="CameraState"/>.
    /// </summary>
    public static RenderView FromCamera(in CameraState camera)
    {
        float aspect = camera.ViewportHeight == 0 ? 1f : (float)camera.ViewportWidth / camera.ViewportHeight;
        float farY = camera.FarPlane * MathF.Tan(camera.FovYRadians * 0.5f);
        float farX = farY * aspect;
        return new RenderView
        {
            View = camera.ViewMatrix,
            Proj = camera.ProjectionMatrix,
            ViewProj = camera.ViewProjectionMatrix,
            PrevViewProj = camera.PreviousViewProjectionMatrix,
            Position = camera.Position,
            Viewport = new RhiViewport(0f, 0f, camera.ViewportWidth, camera.ViewportHeight),
            StencilRef = 0,
            CullMask = uint.MaxValue,
            Flags = RenderViewFlags.None,
            ViewBounds = new BoundingBox(new Vector3(-farX, -farY, camera.NearPlane),
                new Vector3(farX, farY, camera.FarPlane))
        };
    }
}

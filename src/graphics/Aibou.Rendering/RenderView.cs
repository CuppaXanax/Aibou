using System.Numerics;
using Aibou.Core.Math;
using Aibou.RHI;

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
    /// <summary>The unjittered view projection, intended for stable culling and reconstruction.</summary>
    public Matrix4x4 UnjitteredViewProj;
    /// <summary>The NDC culling margin needed to include this view's projection jitter.</summary>
    public Vector2 CullingJitterMarginNdc;
    /// <summary>The prev view proj.</summary>
    public Matrix4x4 PrevViewProj;
    /// <summary>The position.</summary>
    public Vector3 Position;
    /// <summary>The viewport.</summary>
    public RHIViewport Viewport;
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
        Vector4 nearBounds = CameraMath.GetViewSpaceBoundsAtDepth(in camera, camera.NearPlane);
        Vector4 farBounds = CameraMath.GetViewSpaceBoundsAtDepth(in camera, camera.FarPlane);
        return new RenderView
        {
            View = camera.ViewMatrix,
            Proj = camera.ProjectionMatrix,
            ViewProj = camera.ViewProjectionMatrix,
            UnjitteredViewProj = camera.UnjitteredViewProjectionMatrix,
            CullingJitterMarginNdc = new Vector2(MathF.Abs(camera.JitterOffset.X) * 2f, MathF.Abs(camera.JitterOffset.Y) * 2f),
            PrevViewProj = camera.PreviousViewProjectionMatrix,
            Position = camera.Position,
            Viewport = new RHIViewport(0f, 0f, camera.ViewportWidth, camera.ViewportHeight),
            StencilRef = 0,
            CullMask = uint.MaxValue,
            Flags = RenderViewFlags.None,
            ViewBounds = new BoundingBox(
                new Vector3(MathF.Min(nearBounds.X, farBounds.X), MathF.Min(nearBounds.Z, farBounds.Z), -camera.FarPlane),
                new Vector3(MathF.Max(nearBounds.Y, farBounds.Y), MathF.Max(nearBounds.W, farBounds.W), -camera.NearPlane))
        };
    }
}

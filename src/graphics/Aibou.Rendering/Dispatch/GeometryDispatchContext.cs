using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Materials;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.Rendering.Dispatch;

internal abstract class GeometryDispatchContext
{
    protected readonly RendererSubsystem _renderer;
    protected readonly RendererOptions _options;
    protected readonly IContentManager? _content;
    protected readonly FrameObjectUploader _frameUploader;
    protected readonly DrawBatchEncoder _encoder;
    protected MaterialRegistry? MaterialRegistry => _renderer.Materials;
    protected ShaderLibrary? ShaderLibrary => _renderer.ShaderLibrary;

    protected GeometryDispatchContext(
        RendererSubsystem renderer,
        RendererOptions options,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder)
    {
        _renderer = renderer;
        _options = options;
        _content = content;
        _frameUploader = frameUploader;
        _encoder = encoder;
    }

    protected float GetProjectedSphereRadiusPixels(
        AibouMesh mesh,
        in RenderInstance inst,
        in RenderView view,
        MaterialInstance? material)
    {
        float localRadius = DrawBatchEncoder.GetExpandedLocalBoundsRadius(mesh, in inst, material);
        if (localRadius <= 0f)
        {
            return float.PositiveInfinity;
        }

        float projM22 = MathF.Abs(view.Proj.M22);
        if (projM22 <= 1e-6f)
        {
            return float.PositiveInfinity;
        }

        float scale = DrawBatchEncoder.RequiresVertexModifier(material)
            ? DrawBatchEncoder.GetConservativeWorldScale(in inst.WorldMatrix)
            : DrawBatchEncoder.GetWorldScale(in inst.WorldMatrix);
        float radius = localRadius * scale;

        float viewportHeight = view.Viewport.Height > 0f ? view.Viewport.Height : _options.RenderHeight;
        bool isOrtho = MathF.Abs(view.Proj.M44 - 1f) < 1e-4f && MathF.Abs(view.Proj.M34) < 1e-4f;
        if (isOrtho)
        {
            return radius * projM22 * viewportHeight * 0.5f;
        }

        Vector3 center = Vector3.Transform(mesh.Bounds.Center, inst.WorldMatrix);
        Vector3 viewCenter = Vector3.Transform(center, view.View);
        float depth = MathF.Abs(viewCenter.Z) - radius;
        if (depth <= 1e-4f)
        {
            return float.PositiveInfinity;
        }

        return radius * projM22 * viewportHeight / (2f * depth);
    }

    protected bool ShouldUseClusteredForView(RenderGraphContext ctx, in RenderView view) =>
        _options.EnableClusteredLighting &&
        _frameUploader.ClusteredLightingReady &&
        (view.Flags & RenderViewFlags.ObliqueProjection) == 0 &&
        view.ViewProj == ctx.Scene.Camera.ViewProjectionMatrix;
}

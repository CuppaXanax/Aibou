using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering;

/// <summary>Enables virtual-geometry scene preparation and contributes visibility-buffer shaders.</summary>
public sealed class VirtualGeometryRendererFeature : IRendererFeature
{
    private readonly IRenderPass[] _passes;

    /// <summary>Creates a virtual-geometry feature with optional additional render passes.</summary>
    public VirtualGeometryRendererFeature(params IRenderPass[] passes)
    {
        ArgumentNullException.ThrowIfNull(passes);
        if (passes.Any(static pass => pass is null))
        {
            throw new ArgumentException("Render passes cannot contain null entries.", nameof(passes));
        }
        _passes = passes.ToArray();
    }

    /// <inheritdoc />
    public string Name => "VirtualGeometry";

    /// <inheritdoc />
    public void ConfigurePasses(RendererFeaturePassContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (IRenderPass pass in _passes)
        {
            context.AddPass(pass);
        }
    }

    /// <inheritdoc />
    public void OnBeforeFrame(RendererSubsystem renderer, RenderScene scene, ulong frameIndex)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(scene);
        renderer.PrepareFeatureFrameData(scene, frameIndex);
    }

    /// <inheritdoc />
    public void CollectShaderRequests(RHIShaderTarget target, IList<ShaderCompileRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        Add(VisBufferShader.Module, VisBufferShader.Entries.ClearVisCS, "ClearVisCS");
        Add(DagCullShader.Module, DagCullShader.Entries.DagCullCS, "DagCullCS");
        Add(VisBufferShader.Module, VisBufferShader.Entries.DagSwRasterCS, "DagSwRasterCS");
        Add(VisBufferShader.Module, VisBufferShader.Entries.HwVisVS, "HwVisVS");
        Add(VisBufferShader.Module, VisBufferShader.Entries.HwVisPS, "HwVisPS");
        Add(VisBufferShader.Module, VisBufferShader.Entries.ResolveVS, "VisResolveVS");
        Add(VisBufferShader.Module, VisBufferShader.Entries.ResolvePS, "VisResolvePS");
        Add(PagedVisibilityShader.Module, PagedVisibilityShader.Entries.PageVS, "PagedVisibilityVS");
        Add(PagedVisibilityShader.Module, PagedVisibilityShader.Entries.PagePS, "PagedVisibilityPS");
        Add(PagedVisibilityShader.Module, PagedVisibilityShader.Entries.ShadeVS, "PagedVisibilityShadeVS");
        Add(PagedVisibilityShader.Module, PagedVisibilityShader.Entries.ShadePS, "PagedVisibilityShadePS");

        void Add(GeneratedShaderModule module, ShaderEntryReference entry, string name) =>
            requests.Add(module.CreateShaderCompileRequest(target, entry, name));
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

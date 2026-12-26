using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Core;
using Aibou.Rendering.Skinning;
using Aibou.Rhi;

namespace Aibou.Rendering;

internal sealed class RendererResourceSet : IDisposable
{
    internal const int FrameSlotCount = 3;

    private readonly IRhiDevice _device;
    private readonly RendererOptions _options;
    private readonly RendererSubsystem _renderer;
    private bool _disposed;

    internal GpuResourceUploader Uploader { get; }
    internal BonePaletteAllocator? Bones { get; }
    internal SceneDrawDispatcher? Draws { get; }
    internal GpuSkinCache? SkinCache { get; private set; }

    internal RendererResourceSet(
        RendererSubsystem renderer,
        IRhiDevice device,
        RendererOptions options,
        RenderScene scene,
        IContentManager? content,
        IDeformationProvider? deformationProvider)
    {
        _renderer = renderer;
        _device = device;
        _options = options;
        Uploader = new GpuResourceUploader(device, content);
        if (options.UseDefault3DPasses)
        {
            Bones = new BonePaletteAllocator(device, options.MaxSkinnedPalettesPerFrame, options.MaxBoneMatricesPerFrame);
            Draws = new SceneDrawDispatcher(renderer, device, options, scene, content, deformationProvider,
                Uploader, Bones, System.Math.Max(256, options.MaxDrawsPerFrame));
        }
    }

    internal void Initialize()
    {
        try
        {
            Uploader.Initialize();
            Bones?.Initialize();
            Draws?.Initialize();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal GpuSkinCache? CreateSkinCache(IShaderCompiler compiler)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SkinCache = new GpuSkinCache(
            _device, _renderer.EffectiveCapabilities, compiler, _options.SkinCacheVertexCapacity,
            _options.MeshFirstUse, _options.MaxSceneInstances);
        SkinCache.Initialize();
        return SkinCache;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "A renderer owns independent GPU resources; dispose every resource even if one backend teardown fails.")]
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? firstFailure = null;
        Dispose(SkinCache);
        Dispose(Draws);
        Dispose(Bones);
        Dispose(Uploader);
        if (firstFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        void Dispose(IDisposable? resource)
        {
            if (resource is null)
            {
                return;
            }

            try
            { resource.Dispose(); }
            catch (Exception ex) { firstFailure ??= ex; }
        }
    }
}

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Platform;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering;

/// <summary>Host-builder extensions for registering render graphs, renderer passes, and shader source overrides.</summary>
public static class RendererHostExtensions
{
    /// <summary>
    /// Registers the bare <see cref="RenderGraph.RenderGraph"/> frame runner without built-in 3D passes, shaders, or buffers.
    /// Ideal for 2D renderers, custom voxel renderers, or bespoke pass pipelines.
    /// </summary>
    public static AibouHostBuilder AddRenderGraph(this AibouHostBuilder builder, Action<RendererOptions>? configure = null)
    {
        var opts = new RendererOptions { UseDefault3DPasses = false };
        configure?.Invoke(opts);
        opts.UseDefault3DPasses = false;
        return RegisterRenderer(builder, opts);
    }

    /// <summary>
    /// Registers the standard 3D PBR/NPR pass stack (shadow map, geometry + motion vectors, and post-processing) on top of the render graph.
    /// </summary>
    public static AibouHostBuilder AddStandard3DRenderer(this AibouHostBuilder builder, Action<RendererOptions>? configure = null)
    {
        var opts = new RendererOptions { UseDefault3DPasses = true };
        configure?.Invoke(opts);
        return RegisterRenderer(builder, opts);
    }

    /// <summary>Registers the standard 3D renderer and its default pass stack.</summary>
    public static AibouHostBuilder AddRenderer(this AibouHostBuilder builder, Action<RendererOptions>? configure = null) =>
        AddStandard3DRenderer(builder, configure);

    private static AibouHostBuilder RegisterRenderer(AibouHostBuilder builder, RendererOptions opts)
    {
        builder.AddSingleton(opts);
        builder.AddSubsystem(sp => new RendererSubsystem(
            opts,
            sp.GetRequiredService<IRhiDevice>(),
            sp.GetService<IShaderCompiler>(),
            sp.GetService<IContentManager>(),
            sp.GetService<IDeformationProvider>(),
            sp.GetService<IShaderSourceProvider>(),
            sp.GetService<IShaderGraphEmitter>()));
        builder.AddSubsystem(
            sp => new RenderPresentationSubsystem(
                sp.GetRequiredService<RendererSubsystem>(),
                sp.GetService<IPlatformSubsystem>()),
            "Default",
            executionOrder: -99);
        builder.AddSingleton<IAibouRunCheck>(sp => new RendererRunCheck(
            sp.GetRequiredService<RendererSubsystem>(),
            sp.GetService<Passes.UiOverlayPass>()));
        return builder;
    }

    /// <summary>
    /// Registers an <see cref="IShaderSourceProvider"/> override consulted before embedded engine shaders.
    /// </summary>
    public static AibouHostBuilder AddShaderSourceOverrides(this AibouHostBuilder builder, IShaderSourceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        builder.AddSingleton(provider);
        return builder;
    }

    /// <summary>
    /// Registers a <see cref="ContentShaderSourceProvider"/> backed by <paramref name="contentProvider"/> to override embedded engine shaders.
    /// </summary>
    /// <remarks>
    /// <see cref="ContentShaderSourceProvider.TryReadSource"/> serves only preloaded entries from its cache.
    /// Call <see cref="ContentShaderSourceProvider.RefreshAsync"/> on the registered provider before initializing the renderer so synchronous shader preprocessing sees overridden files.
    /// </remarks>
    public static AibouHostBuilder AddShaderSourceOverrides(
        this AibouHostBuilder builder,
        IContentProvider contentProvider,
        string rootPrefix = "shaders/")
    {
        ArgumentNullException.ThrowIfNull(contentProvider);
        var provider = new ContentShaderSourceProvider(contentProvider, rootPrefix);
        builder.AddSingleton(provider);
        builder.AddSingleton<IShaderSourceProvider>(provider);
        return builder;
    }

    /// <summary>Registers a factory for a render pass singleton.</summary>
    public static AibouHostBuilder AddRenderPass<TPass>(this AibouHostBuilder builder, Func<IAibouServiceProvider, TPass> factory)
        where TPass : class, IRenderPass
    {
        builder.AddSingleton<IRenderPass>(factory);
        return builder;
    }

    /// <summary>
    /// Registers <see cref="Passes.UiOverlayPass"/> both as an injectable singleton and as an <see cref="RenderPassStage.Overlay"/> render pass.
    /// </summary>
    public static AibouHostBuilder AddUiOverlay(this AibouHostBuilder builder)
    {
        builder.AddSingleton(sp => new Passes.UiOverlayPass(
            sp.GetRequiredService<IRhiDevice>(),
            sp.GetService<RendererOptions>()?.MaxUiQuadsPerFrame ?? Passes.UiOverlayPass.MaxQuads,
            sp.GetService<IShaderCompiler>(),
            sp.GetService<IShaderSourceProvider>()));
        builder.AddSingleton<IRenderPass>(sp => sp.GetRequiredService<Passes.UiOverlayPass>());
        return builder;
    }

    /// <summary>
    /// Registers a <see cref="Sprites.SpriteBatch"/> singleton and its <see cref="Passes.SpriteBatchPass"/> render pass at stage <c>Overlay - 50</c>.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="maxSprites">The maximum number of sprites that may be queued per frame.</param>
    public static AibouHostBuilder AddSpriteBatch(this AibouHostBuilder builder, int maxSprites = Sprites.SpriteBatch.DefaultMaxSprites)
    {
        var batch = new Sprites.SpriteBatch(maxSprites);
        builder.AddSingleton(batch);
        builder.AddSingleton(sp => new Passes.SpriteBatchPass(
            sp.GetRequiredService<IRhiDevice>(),
            sp.GetRequiredService<Sprites.SpriteBatch>(),
            sp.GetService<IShaderCompiler>(),
            sp.GetService<IShaderSourceProvider>()));
        builder.AddSingleton<IRenderPass>(sp => sp.GetRequiredService<Passes.SpriteBatchPass>());
        return builder;
    }
}

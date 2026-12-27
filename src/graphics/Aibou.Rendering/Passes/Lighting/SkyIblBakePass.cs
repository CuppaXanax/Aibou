using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Bakes a five-level roughness specular environment atlas from the active HDR environment or procedural sky.
/// </summary>
internal sealed class SkyIblBakePass : IRenderPass, IManagedPipelinePass
{
    public const uint TileSize = 64;
    public const uint LevelCount = 5;
    public const uint AtlasWidth = TileSize * LevelCount;
    public const uint AtlasHeight = TileSize;

    private RenderGraphResourceId _iblAtlas;

    public string Name => "SkyIblBakePass";
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public RenderPassScope Scope => RenderPassScope.BeforeViews;
    public int Order => -10;

    public void Setup(RenderGraphBuilder builder)
    {
        _iblAtlas = builder.DeclareTransientTexture("IblAtlas", new RHITextureDesc(
            AtlasWidth,
            AtlasHeight,
            RHIFormat.R16G16B16A16_Float,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
            DebugName: "IblAtlas"));
        builder.UseTexture(_iblAtlas, RHIResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var atlas = ctx.GetTexture(_iblAtlas);
        ExecuteIblBake(ctx, atlas);
    }
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _iblBakePipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_iblBakePipeline = _iblBakePipeline;
        CompiledGraphicsShaderProgram iblBake = BuiltInShaders.Lighting.CompileGraphicsProgram(
            device, compiler, BuiltInShaders.LightingPrograms.IblBake,
            sourceProvider: renderer.ShaderLibrary?.SourceProvider);
        _iblBakePipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = iblBake.VertexShader.Bytecode,
            PixelShaderBytecode = iblBake.PixelShader.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Fullscreen,
            VertexEntryPoint = iblBake.VertexEntryPoint,
            PixelEntryPoint = iblBake.PixelEntryPoint,
            DebugName = "IblBakePSO"
        });
        if (old_iblBakePipeline.IsValid)
        {
            device.DestroyPipeline(old_iblBakePipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_iblBakePipeline.IsValid)
        {
            device.DestroyPipeline(_iblBakePipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteIblBake(RenderGraphContext ctx, RHITextureHandle iblAtlas)
    {
        var environmentPixels = ctx.Renderer.HdrEnvironmentGpu;
        if (!ctx.Renderer.LightingBuilder.IblDirty)
        {
            return;
        }

        var cmd = ctx.CommandList;
        _mrtScratch[0] = iblAtlas;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetPipeline(_iblBakePipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);

        const uint tileSize = SkyIblBakePass.TileSize;
        for (uint level = 0; level < SkyIblBakePass.LevelCount; level++)
        {
            uint ox = level * tileSize;
            cmd.SetViewport(new RHIViewport(ox, 0, tileSize, tileSize));
            cmd.SetScissor(new RHIScissorRect((int)ox, 0, (int)(ox + tileSize), (int)tileSize));

            var rc = new IblBakeRootConstants
            {
                Level = level,
                TileSize = tileSize,
                SampleCount = 64u,
                Roughness = level / (float)(SkyIblBakePass.LevelCount - 1),
                InvTileSize = 1.0f / tileSize,
                EnvironmentBufferIndex = environmentPixels.BufferIndex,
                EnvironmentWidth = environmentPixels.Width,
                EnvironmentHeight = environmentPixels.Height,
                EnvironmentRotation = ctx.Scene.EnvironmentRotationRadians,
                EnvironmentScale = ctx.Scene.EnvironmentScale
            };
            MemoryMarshal.Cast<IblBakeRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
            cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 28));
            cmd.DrawInstanced(3);
            ctx.Renderer.IncrementDrawCalls();
        }

        ctx.Renderer.LightingBuilder.IblDirty = false;
    }

}

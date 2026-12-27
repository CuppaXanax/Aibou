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
/// Updates the ping-pong SH-L1 irradiance probe atlas by injecting virtual point lights sampled from the reflective shadow map.
/// </summary>
internal sealed class ProbeGiUpdatePass(RendererSubsystem renderer) : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.BeforeViews;

    private RenderGraphResourceId _rsmAlbedo;
    private RenderGraphResourceId _rsmNormal;
    private RenderGraphResourceId _rsmPosition;
    private RenderGraphResourceId _probesA;
    private RenderGraphResourceId _probesB;

    public string Name => "ProbeGiUpdatePass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => 20;

    public void Setup(RenderGraphBuilder builder)
    {
        _rsmAlbedo = builder.FindTexture("RsmAlbedo");
        _rsmNormal = builder.FindTexture("RsmNormal");
        _rsmPosition = builder.FindTexture("RsmPosition");

        uint atlasW = System.Math.Max(6u, renderer.GiAtlasWidth);
        uint atlasH = System.Math.Max(4u, renderer.GiAtlasHeight);
        var descA = new RHITextureDesc(atlasW, atlasH, RHIFormat.R16G16B16A16_Float, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: ProbeAtlasNames.A);
        var descB = new RHITextureDesc(atlasW, atlasH, RHIFormat.R16G16B16A16_Float, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: ProbeAtlasNames.B);

        _probesA = builder.DeclareTransientTexture(ProbeAtlasNames.A, descA);
        _probesB = builder.DeclareTransientTexture(ProbeAtlasNames.B, descB);

        if (!renderer.UpdateGiThisFrame)
        {
            return;
        }

        builder.UseTexture(_rsmAlbedo, RHIResourceState.ShaderResource);
        builder.UseTexture(_rsmNormal, RHIResourceState.ShaderResource);
        builder.UseTexture(_rsmPosition, RHIResourceState.ShaderResource);

        if (renderer.GiParity == 0)
        {
            builder.UseTexture(_probesB, RHIResourceState.ShaderResource);
            builder.UseTexture(_probesA, RHIResourceState.RenderTarget);
        }
        else
        {
            builder.UseTexture(_probesA, RHIResourceState.ShaderResource);
            builder.UseTexture(_probesB, RHIResourceState.RenderTarget);
        }
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (!ctx.Renderer.UpdateGiThisFrame)
        {
            return;
        }

        var rsmAlbedo = ctx.GetTexture(_rsmAlbedo);
        var rsmNormal = ctx.GetTexture(_rsmNormal);
        var rsmPosition = ctx.GetTexture(_rsmPosition);
        var prev = renderer.GiParity == 0 ? ctx.GetTexture(_probesB) : ctx.GetTexture(_probesA);
        var curr = renderer.GiParity == 0 ? ctx.GetTexture(_probesA) : ctx.GetTexture(_probesB);

        ExecuteProbeGiUpdate(ctx, rsmAlbedo, rsmNormal, rsmPosition, prev, curr);
    }
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _giUpdatePipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];
    private Half[] _bakedUploadScratch = [];

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_giUpdatePipeline = _giUpdatePipeline;
        CompiledGraphicsShaderProgram giUpdate = BuiltInShaders.Lighting.CompileGraphicsProgram(
            device, compiler, BuiltInShaders.LightingPrograms.GiUpdate,
            sourceProvider: renderer.ShaderLibrary?.SourceProvider);
        _giUpdatePipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = giUpdate.VertexShader.Bytecode,
            PixelShaderBytecode = giUpdate.PixelShader.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Fullscreen,
            VertexEntryPoint = giUpdate.VertexEntryPoint,
            PixelEntryPoint = giUpdate.PixelEntryPoint,
            DebugName = "ProbeGiUpdatePSO"
        });
        if (old_giUpdatePipeline.IsValid)
        {
            device.DestroyPipeline(old_giUpdatePipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_giUpdatePipeline.IsValid)
        {
            device.DestroyPipeline(_giUpdatePipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteProbeGiUpdate(
        RenderGraphContext ctx,
        RHITextureHandle rsmAlbedo,
        RHITextureHandle rsmNormal,
        RHITextureHandle rsmPosition,
        RHITextureHandle prevAtlas,
        RHITextureHandle currAtlas)
    {
        uint atlasW = System.Math.Max(6u, ctx.Renderer.LightingBuilder.GiAtlasWidth);
        uint atlasH = System.Math.Max(4u, ctx.Renderer.LightingBuilder.GiAtlasHeight);
        if (ctx.Scene.BakedProbeVolume is { } baked &&
            baked.AtlasWidth == (int)atlasW &&
            baked.AtlasHeight == (int)atlasH)
        {
            int halfCount = checked(baked.AtlasWidth * baked.AtlasHeight * 4);
            if (_bakedUploadScratch.Length != halfCount)
            {
                _bakedUploadScratch = new Half[halfCount];
            }

            baked.PackRgba16F(_bakedUploadScratch);
            ctx.Device.UploadTexture2D(currAtlas, MemoryMarshal.AsBytes(_bakedUploadScratch.AsSpan()), atlasW, atlasH);
            return;
        }

        uint rsmSize = System.Math.Max(32u, ctx.Renderer.Options.RsmSize);
        const uint samplesPerProbe = 64u;

        var cmd = ctx.CommandList;
        _mrtScratch[0] = currAtlas;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, atlasW, atlasH));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)atlasW, (int)atlasH));
        cmd.SetPipeline(_giUpdatePipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);
        cmd.SetTexture(0, rsmAlbedo);
        cmd.SetTexture(1, rsmNormal);
        cmd.SetTexture(2, rsmPosition);
        cmd.SetTexture(3, prevAtlas);

        float spacing = System.Math.Max(0.1f, ctx.Scene.GiVolume.Spacing);
        float sampleArea = ctx.Renderer.LightingBuilder.RsmTexelArea * ((float)(rsmSize * rsmSize) / samplesPerProbe);
        bool firstFrame = ctx.Renderer.GiFrameCount == 0;

        var rc = new GiUpdateRootConstants
        {
            PrevAtlasIdx = firstFrame ? uint.MaxValue : ctx.Renderer.RHIDevice.GetBindlessIndex(prevAtlas).Index,
            FrameIndex = (uint)ctx.FrameIndex,
            SamplesPerProbe = samplesPerProbe,
            Flags = firstFrame ? 1u : 0u,
            Hysteresis = firstFrame ? 1.0f : 0.1f,
            TexelArea = sampleArea,
            MinDist2 = spacing * spacing,
            SunIntensity = System.Math.Max(0.0f, ctx.Scene.SunLight.Intensity)
        };
        MemoryMarshal.Cast<GiUpdateRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

}

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Evaluates half-resolution horizon-based Ground Truth Ambient Occlusion from the world-normal and linear-depth buffer.
/// </summary>
internal sealed class AmbientOcclusionPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _aoRaw;

    public string Name => "AmbientOcclusionPass";
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public int Order => 0;

    public void Setup(RenderGraphBuilder builder)
    {
        uint halfW = System.Math.Max(1u, builder.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, builder.RenderHeight / 2u);
        _normalDepth = builder.FindTexture("NormalDepth");
        _aoRaw = builder.DeclareTransientTexture("AoRaw", new RhiTextureDesc(
            halfW, halfH, RhiFormat.R16G16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "AoRaw"));

        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_aoRaw, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        ExecuteGtao(ctx, ctx.GetTexture(_normalDepth), ctx.GetTexture(_aoRaw));
    }
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _gtaoPipeline;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_gtaoPipeline = _gtaoPipeline;
        string lightingSrc = renderer.ShaderLibrary is not null &&
            renderer.ShaderLibrary.SourceProvider.TryReadSource(BuiltInShaders.LightingHlslPath, out string resolvedLighting)
                ? resolvedLighting : BuiltInShaders.LightingHlsl;
        var lightingVs = compiler.Compile(new ShaderCompileRequest("AibouLightingVS", BuiltInShaders.SelectSource(device, lightingSrc, BuiltInShaders.LightingWgsl), "LightingVS", ShaderStage.Vertex));
        var gtaoPs = compiler.Compile(new ShaderCompileRequest("AibouGtaoPS", BuiltInShaders.SelectSource(device, lightingSrc, BuiltInShaders.LightingWgsl), "GtaoPS", ShaderStage.Pixel));
        _gtaoPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = gtaoPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "GtaoPS",
            DebugName = "GtaoPSO"
        });
        if (old_gtaoPipeline.IsValid)
        {
            device.DestroyPipeline(old_gtaoPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_gtaoPipeline.IsValid)
        {
            device.DestroyPipeline(_gtaoPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteGtao(RenderGraphContext ctx, RhiTextureHandle normalDepth, RhiTextureHandle aoRaw)
    {
        uint halfW = System.Math.Max(1u, ctx.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, ctx.RenderHeight / 2u);

        var cmd = ctx.CommandList;
        _mrtScratch[0] = aoRaw;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, halfW, halfH));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)halfW, (int)halfH));
        cmd.SetPipeline(_gtaoPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);
        cmd.SetTexture(0, normalDepth);

        ref readonly var cam = ref ctx.Scene.Camera;
        float aspect = cam.ViewportHeight > 0 ? (float)cam.ViewportWidth / cam.ViewportHeight : 16f / 9f;
        float tanHalfFovY = MathF.Tan(cam.FovYRadians * 0.5f);
        float tanHalfFovX = tanHalfFovY * aspect;
        float p00 = 1.0f / System.Math.Max(tanHalfFovX, 1e-4f);

        Matrix4x4 view = cam.ViewMatrix;
        var rc = new GtaoRootConstants
        {
            NormalDepthIdx = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            FrameIndex = (uint)ctx.FrameIndex,
            InvHalfRes = new Vector2(1.0f / halfW, 1.0f / halfH),
            ProjInfo = new Vector4(tanHalfFovX, tanHalfFovY, p00 * 0.5f * halfW, 0f),
            ViewRow0 = new Vector4(view.M11, view.M21, view.M31, 0f),
            ViewRow1 = new Vector4(view.M12, view.M22, view.M32, 0f),
            ViewRow2 = new Vector4(view.M13, view.M23, view.M33, 0f),
            Params = new Vector4(1.0f, 2.0f, ctx.Renderer.Options.ShadowDistance, 0.35f)
        };
        MemoryMarshal.Cast<GtaoRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

}

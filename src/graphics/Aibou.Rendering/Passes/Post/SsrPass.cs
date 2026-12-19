using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Raymarches screen-space reflections against linear view depth and blends them into HDR color before TAA, DoF, and Bloom.
/// </summary>
internal sealed class SsrPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _target;

    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _ssrPipeline;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[1];
    private readonly uint[] _rootConstScratch = new uint[20];

    /// <summary>The graph pass name.</summary>
    public string Name => "SsrPass";

    /// <summary>The post-process stage.</summary>
    public RenderPassStage Stage => RenderPassStage.PostProcess;

    /// <summary>Runs first in the HDR post-process chain before TAA.</summary>
    public int Order => -60;

    /// <summary>Declares the HDR color input, normal-depth input, and SSR output target.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture("HdrColor");
        _normalDepth = builder.FindTexture("NormalDepth");
        _target = builder.DeclareTransientTexture("SsrColor",
            new RhiTextureDesc(builder.RenderWidth, builder.RenderHeight, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "SsrColor"));

        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
    }

    /// <summary>Executes the screen-space reflection pass.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ExecuteSsr(ctx, ctx.GetTexture(_source), ctx.GetTexture(_normalDepth), ctx.GetTexture(_target));

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var oldPipeline = _ssrPipeline;
        string source = renderer.ShaderLibrary is not null &&
            renderer.ShaderLibrary.SourceProvider.TryReadSource("Hlsl/Passes/Ssr.hlsl", out string resolved)
            ? resolved : SsrShader.Hlsl;
        var vs = compiler.Compile(new ShaderCompileRequest("AibouSsrVS", BuiltInShaders.SelectSource(device, source, SsrShader.Wgsl), "SsrVS", ShaderStage.Vertex));
        var ps = compiler.Compile(new ShaderCompileRequest("AibouSsrPS", BuiltInShaders.SelectSource(device, source, SsrShader.Wgsl), "SsrPS", ShaderStage.Pixel));
        _ssrPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = "SsrVS",
            PixelEntryPoint = "SsrPS",
            DebugName = "SsrPSO"
        });
        if (oldPipeline.IsValid)
        {
            device.DestroyPipeline(oldPipeline);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_ssrPipeline.IsValid)
        {
            device.DestroyPipeline(_ssrPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteSsr(RenderGraphContext ctx, RhiTextureHandle source, RhiTextureHandle normalDepth, RhiTextureHandle target)
    {
        uint w = ctx.RenderWidth;
        uint h = ctx.RenderHeight;
        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, w, h));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
        cmd.SetPipeline(_ssrPipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, normalDepth);

        ref readonly var cam = ref ctx.Scene.Camera;
        Matrix4x4 view = cam.ViewMatrix;
        Matrix4x4 proj = cam.UnjitteredProjectionMatrix == default ? cam.ProjectionMatrix : cam.UnjitteredProjectionMatrix;

        var rc = new SsrRootConstants
        {
            ColorTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(source).Index,
            DepthTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            Intensity = Math.Clamp(ctx.Renderer.Options.SsrIntensity, 0f, 1f),
            MaxDistance = MathF.Max(0.1f, ctx.Renderer.Options.SsrMaxDistance),
            Thickness = MathF.Max(0.01f, ctx.Renderer.Options.SsrThickness),
            InvWidth = 1.0f / System.Math.Max(1u, w),
            InvHeight = 1.0f / System.Math.Max(1u, h),
            ViewCol0ProjX = new Vector4(view.M11, view.M21, view.M31, proj.M11),
            ViewCol1ProjY = new Vector4(view.M12, view.M22, view.M32, proj.M22),
            ViewCol2Far = new Vector4(view.M13, view.M23, view.M33, MathF.Max(1f, cam.FarPlane))
        };
        MemoryMarshal.Cast<SsrRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 20));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }
}

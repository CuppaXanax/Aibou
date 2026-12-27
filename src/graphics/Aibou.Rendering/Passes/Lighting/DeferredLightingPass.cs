using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Passes;

internal sealed class DeferredLightingPass : IRenderPass, IManagedPipelinePass
{
    internal static readonly string[] MaterialTargets = ["GBufferBaseMetal", "GBufferViewRoughness", "GBufferIncident"];
    private readonly RenderGraphResourceId[] _inputs = new RenderGraphResourceId[MaterialTargets.Length + 1];
    private readonly RhiTextureHandle[] _gbufferTextures = new RhiTextureHandle[MaterialTargets.Length + 1];
    private RenderGraphResourceId _hdr;
    private RenderGraphResourceId _indirect;
    private RenderGraphResourceId _shadow;
    private RenderGraphResourceId _ibl;
    private RenderGraphResourceId _giA;
    private RenderGraphResourceId _giB;
    private RenderGraphResourceId _localShadow;
    private RenderGraphResourceId _depthCopy;
    private RenderGraphResourceId _hairShadow;
    private RenderGraphResourceId _depthNoHair;
    private bool _hasIbl;
    private bool _hasGi;
    private bool _hasLocalShadow;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;
    private RhiPipelineHandle _simplePointsPipeline;

    public string Name => nameof(DeferredLightingPass);
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public int Order => 1;

    public void Setup(RenderGraphBuilder builder)
    {
        _hdr = builder.FindTexture("HdrColor");
        _indirect = builder.FindTexture("IndirectColor");
        builder.UseTexture(_hdr, RhiResourceState.RenderTarget);
        builder.UseTexture(_indirect, RhiResourceState.RenderTarget);
        for (int i = 0; i < _inputs.Length; i++)
        {
            _inputs[i] = builder.FindTexture(i == 0 ? "NormalDepth" : MaterialTargets[i - 1]);
            builder.UseTexture(_inputs[i], RhiResourceState.ShaderResource);
        }

        _shadow = builder.FindTexture("ShadowMap");
        builder.UseTexture(_shadow, RhiResourceState.ShaderResource);
        _hasIbl = builder.FindTexture("IblAtlas").IsValid;
        if (_hasIbl)
        {
            _ibl = builder.FindTexture("IblAtlas");
            builder.UseTexture(_ibl, RhiResourceState.ShaderResource);
        }
        _hasGi = builder.FindTexture(ProbeAtlasNames.A).IsValid;
        if (_hasGi)
        {
            _giA = builder.FindTexture(ProbeAtlasNames.A);
            _giB = builder.FindTexture(ProbeAtlasNames.B);
            builder.UseTexture(_giA, RhiResourceState.ShaderResource);
            builder.UseTexture(_giB, RhiResourceState.ShaderResource);
        }
        _localShadow = builder.FindTexture("LocalShadowAtlas");
        _hasLocalShadow = _localShadow.IsValid;
        if (_hasLocalShadow)
        {
            builder.UseTexture(_localShadow, RhiResourceState.ShaderResource);
        }
        _depthCopy = builder.FindTexture("SceneDepthCopy");
        _hairShadow = builder.FindTexture("HairShadowMask");
        _depthNoHair = builder.FindTexture("SceneDepthNoHair");
        if (_depthCopy.IsValid)
        {
            builder.UseTexture(_depthCopy, RhiResourceState.ShaderResource);
        }
        if (_hairShadow.IsValid)
        {
            builder.UseTexture(_hairShadow, RhiResourceState.ShaderResource);
        }
        if (_depthNoHair.IsValid)
        {
            builder.UseTexture(_depthNoHair, RhiResourceState.ShaderResource);
        }
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("Deferred lighting requires a compiler.");
        var requests = RendererBuiltInShaderRequests.DeferredLighting(device.ShaderTarget);
        var simplePointsRequests = RendererBuiltInShaderRequests.DeferredLighting(device.ShaderTarget, simplePoints: true);
        byte[] vertexShader = compiler.Compile(requests[0]).Bytecode;
        byte[] pixelShader = compiler.Compile(requests[1]).Bytecode;
        byte[] simplePointsPixelShader = compiler.Compile(simplePointsRequests[1]).Bytecode;
        RhiPipelineHandle pipeline = CreatePipeline(vertexShader, pixelShader, Name);
        RhiPipelineHandle simplePointsPipeline = CreatePipeline(vertexShader, simplePointsPixelShader, Name + "SimplePoints");
        Dispose();
        _device = device;
        _pipeline = pipeline;
        _simplePointsPipeline = simplePointsPipeline;

        RhiPipelineHandle CreatePipeline(byte[] vertex, byte[] pixel, string debugName) =>
            device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vertex,
            PixelShaderBytecode = pixel,
            VertexEntryPoint = requests[0].EntryPoint,
            PixelEntryPoint = requests[1].EntryPoint,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float, RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.Additive,
            BindingModel = RhiBindingModel.Fullscreen,
            DebugName = debugName
        });
    }

    public void Execute(RenderGraphContext context)
    {
        var cmd = context.CommandList;
        uint width = context.RenderWidth;
        uint height = context.RenderHeight;
        RhiTextureHandle gi = _hasGi
            ? (context.Renderer.GiParity == 0 ? context.GetTexture(_giA) : context.GetTexture(_giB))
            : RhiTextureHandle.Invalid;
        RhiTextureHandle bakedLightmap = context.Renderer.Draws.EnsureBakedLightmapTexture(context.Scene.BakedLightmap);
        context.Renderer.Draws.BindMainLightingResources(cmd, context.GetTexture(_shadow),
            _hasIbl ? context.GetTexture(_ibl) : RhiTextureHandle.Invalid,
            gi,
            _depthCopy.IsValid ? context.GetTexture(_depthCopy) : RhiTextureHandle.Invalid,
            _hairShadow.IsValid ? context.GetTexture(_hairShadow) : RhiTextureHandle.Invalid,
            _depthNoHair.IsValid ? context.GetTexture(_depthNoHair) : RhiTextureHandle.Invalid,
            _hasLocalShadow ? context.GetTexture(_localShadow) : RhiTextureHandle.Invalid,
            bakedLightmap);
        cmd.SetRenderTargets([context.GetTexture(_hdr), context.GetTexture(_indirect)]);
        cmd.SetViewport(new RhiViewport(0, 0, width, height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));
        cmd.SetPipeline(context.Renderer.Draws.HasOnlySimplePointLights ? _simplePointsPipeline : _pipeline);
        var data = new DeferredLightingShader.Parameters
        {
            InverseViewProjection = InvertViewProjection(context.Scene.Camera.ViewProjectionMatrix)
        };
        for (int i = 0; i < _inputs.Length; i++)
        {
            _gbufferTextures[i] = context.GetTexture(_inputs[i]);
        }
        data.NormalDepthIndex = context.Renderer.RhiDevice.GetBindlessIndex(_gbufferTextures[0]).Index;
        data.BaseMetalIndex = context.Renderer.RhiDevice.GetBindlessIndex(_gbufferTextures[1]).Index;
        data.ViewRoughnessIndex = context.Renderer.RhiDevice.GetBindlessIndex(_gbufferTextures[2]).Index;
        data.IncidentIndex = context.Renderer.RhiDevice.GetBindlessIndex(_gbufferTextures[3]).Index;
        var constants = MemoryMarshal.Cast<DeferredLightingShader.Parameters, uint>(
            MemoryMarshal.CreateSpan(ref data, 1));
        for (int i = 0; i < _gbufferTextures.Length; i++)
        {
            cmd.SetTexture((uint)(13 + i), _gbufferTextures[i]);
        }
        cmd.SetRootConstants(0, constants);
        cmd.DrawInstanced(3);
        context.Renderer.IncrementDrawCalls();
    }

    public void Dispose()
    {
        _device?.DestroyPipeline(_pipeline);
        _device?.DestroyPipeline(_simplePointsPipeline);
        _device = null;
    }

    private static Float4x4 InvertViewProjection(Matrix4x4 viewProjection)
    {
        if (!Matrix4x4.Invert(viewProjection, out Matrix4x4 inverse))
        {
            return Float4x4.Identity;
        }

        inverse = Matrix4x4.Transpose(inverse);
        return new Float4x4(
            inverse.M11, inverse.M12, inverse.M13, inverse.M14,
            inverse.M21, inverse.M22, inverse.M23, inverse.M24,
            inverse.M31, inverse.M32, inverse.M33, inverse.M34,
            inverse.M41, inverse.M42, inverse.M43, inverse.M44);
    }
}

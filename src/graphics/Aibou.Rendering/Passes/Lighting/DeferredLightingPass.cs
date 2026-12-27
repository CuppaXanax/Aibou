using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.Rendering.Passes;

internal sealed class DeferredLightingPass : IRenderPass, IManagedPipelinePass
{
    internal static readonly string[] MaterialTargets = ["GBufferBaseMetal", "GBufferViewRoughness", "GBufferIncident"];
    private readonly RenderGraphResourceId[] _inputs = new RenderGraphResourceId[MaterialTargets.Length + 1];
    private readonly RHITextureHandle[] _gbufferTextures = new RHITextureHandle[MaterialTargets.Length + 1];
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
    private IRHIDevice? _device;
    private RHIPipelineHandle _pipeline;
    private RHIPipelineHandle _simplePointsPipeline;

    public string Name => nameof(DeferredLightingPass);
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public int Order => 1;

    public void Setup(RenderGraphBuilder builder)
    {
        _hdr = builder.FindTexture("HdrColor");
        _indirect = builder.FindTexture("IndirectColor");
        builder.UseTexture(_hdr, RHIResourceState.RenderTarget);
        builder.UseTexture(_indirect, RHIResourceState.RenderTarget);
        for (int i = 0; i < _inputs.Length; i++)
        {
            _inputs[i] = builder.FindTexture(i == 0 ? "NormalDepth" : MaterialTargets[i - 1]);
            builder.UseTexture(_inputs[i], RHIResourceState.ShaderResource);
        }

        _shadow = builder.FindTexture("ShadowMap");
        builder.UseTexture(_shadow, RHIResourceState.ShaderResource);
        _hasIbl = builder.FindTexture("IblAtlas").IsValid;
        if (_hasIbl)
        {
            _ibl = builder.FindTexture("IblAtlas");
            builder.UseTexture(_ibl, RHIResourceState.ShaderResource);
        }
        _hasGi = builder.FindTexture(ProbeAtlasNames.A).IsValid;
        if (_hasGi)
        {
            _giA = builder.FindTexture(ProbeAtlasNames.A);
            _giB = builder.FindTexture(ProbeAtlasNames.B);
            builder.UseTexture(_giA, RHIResourceState.ShaderResource);
            builder.UseTexture(_giB, RHIResourceState.ShaderResource);
        }
        _localShadow = builder.FindTexture("LocalShadowAtlas");
        _hasLocalShadow = _localShadow.IsValid;
        if (_hasLocalShadow)
        {
            builder.UseTexture(_localShadow, RHIResourceState.ShaderResource);
        }
        _depthCopy = builder.FindTexture("SceneDepthCopy");
        _hairShadow = builder.FindTexture("HairShadowMask");
        _depthNoHair = builder.FindTexture("SceneDepthNoHair");
        if (_depthCopy.IsValid)
        {
            builder.UseTexture(_depthCopy, RHIResourceState.ShaderResource);
        }
        if (_hairShadow.IsValid)
        {
            builder.UseTexture(_hairShadow, RHIResourceState.ShaderResource);
        }
        if (_depthNoHair.IsValid)
        {
            builder.UseTexture(_depthNoHair, RHIResourceState.ShaderResource);
        }
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("Deferred lighting requires a compiler.");
        var requests = RendererBuiltInShaderRequests.DeferredLighting(device.ShaderTarget);
        var simplePointsRequests = RendererBuiltInShaderRequests.DeferredLighting(device.ShaderTarget, simplePoints: true);
        byte[] vertexShader = compiler.Compile(requests[0]).Bytecode;
        byte[] pixelShader = compiler.Compile(requests[1]).Bytecode;
        byte[] simplePointsPixelShader = compiler.Compile(simplePointsRequests[1]).Bytecode;
        RHIPipelineHandle pipeline = CreatePipeline(vertexShader, pixelShader, Name);
        RHIPipelineHandle simplePointsPipeline = CreatePipeline(vertexShader, simplePointsPixelShader, Name + "SimplePoints");
        Dispose();
        _device = device;
        _pipeline = pipeline;
        _simplePointsPipeline = simplePointsPipeline;

        RHIPipelineHandle CreatePipeline(byte[] vertex, byte[] pixel, string debugName) =>
            device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vertex,
            PixelShaderBytecode = pixel,
            VertexEntryPoint = requests[0].EntryPoint,
            PixelEntryPoint = requests[1].EntryPoint,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float, RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BlendMode = RHIBlendMode.Additive,
            BindingModel = RHIBindingModel.Fullscreen,
            DebugName = debugName
        });
    }

    public void Execute(RenderGraphContext context)
    {
        var cmd = context.CommandList;
        uint width = context.RenderWidth;
        uint height = context.RenderHeight;
        RHITextureHandle gi = _hasGi
            ? (context.Renderer.GiParity == 0 ? context.GetTexture(_giA) : context.GetTexture(_giB))
            : RHITextureHandle.Invalid;
        RHITextureHandle bakedLightmap = context.Renderer.Draws.EnsureBakedLightmapTexture(context.Scene.BakedLightmap);
        context.Renderer.Draws.BindMainLightingResources(cmd, context.GetTexture(_shadow),
            _hasIbl ? context.GetTexture(_ibl) : RHITextureHandle.Invalid,
            gi,
            _depthCopy.IsValid ? context.GetTexture(_depthCopy) : RHITextureHandle.Invalid,
            _hairShadow.IsValid ? context.GetTexture(_hairShadow) : RHITextureHandle.Invalid,
            _depthNoHair.IsValid ? context.GetTexture(_depthNoHair) : RHITextureHandle.Invalid,
            _hasLocalShadow ? context.GetTexture(_localShadow) : RHITextureHandle.Invalid,
            bakedLightmap);
        cmd.SetRenderTargets([context.GetTexture(_hdr), context.GetTexture(_indirect)]);
        cmd.SetViewport(new RHIViewport(0, 0, width, height));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
        cmd.SetPipeline(context.Renderer.Draws.HasOnlySimplePointLights ? _simplePointsPipeline : _pipeline);
        var data = new DeferredLightingShader.Parameters
        {
            InverseViewProjection = InvertViewProjection(context.Scene.Camera.ViewProjectionMatrix)
        };
        for (int i = 0; i < _inputs.Length; i++)
        {
            _gbufferTextures[i] = context.GetTexture(_inputs[i]);
        }
        data.NormalDepthIndex = context.Renderer.RHIDevice.GetBindlessIndex(_gbufferTextures[0]).Index;
        data.BaseMetalIndex = context.Renderer.RHIDevice.GetBindlessIndex(_gbufferTextures[1]).Index;
        data.ViewRoughnessIndex = context.Renderer.RHIDevice.GetBindlessIndex(_gbufferTextures[2]).Index;
        data.IncidentIndex = context.Renderer.RHIDevice.GetBindlessIndex(_gbufferTextures[3]).Index;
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

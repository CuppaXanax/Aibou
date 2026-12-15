using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering.Passes;

/// <summary>Executes programmable full-screen material graphs at one post-process stage.</summary>
internal sealed class CustomPostProcessPass(RendererOptions options, RenderScene scene,
    PostProcessStage stage, RhiFormat outputFormat) : IRenderPass, IManagedPipelinePass
{
    private readonly string _name = $"CustomPostProcessPass.{stage}";
    private readonly string _scratchName = stage switch
    {
        PostProcessStage.BeforeTemporal => "CustomPostBeforeTemporal_Scratch",
        PostProcessStage.BeforeTonemapping => "CustomPostBeforeTonemapping_Scratch",
        _ => "CustomPostAfterTonemapping_Scratch"
    };
    private readonly Dictionary<(ushort ShaderId, ulong GraphContentHash, RhiFormat Format), RhiPipelineHandle> _pipelines = [];
    private readonly RhiTextureHandle[] _targetScratch = new RhiTextureHandle[1];
    private readonly uint[] _constantScratch = new uint[20];
    private IRhiDevice? _device;
    private RenderGraphResourceId _source;
    private RenderGraphResourceId _depthSource;
    private RenderGraphResourceId _target;
    private RenderGraphResourceId _scratch;
    private int _activeCount;
    private RhiFormat _format;

    public string Name => _name;
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public int Order => stage switch
    {
        PostProcessStage.BeforeTemporal => -55,
        PostProcessStage.BeforeTonemapping => -5,
        _ => 0
    };

    public void Setup(RenderGraphBuilder builder)
    {
        _activeCount = CountActiveMaterials(scene.PostProcessMaterials, stage);
        if (_activeCount == 0) return;
        _depthSource = builder.FindTexture("SceneDepthCopy");

        if (stage == PostProcessStage.BeforeTemporal)
        {
            _source = builder.FindTexture("SsrColor");
            if (!_source.IsValid) _source = builder.FindTexture("HdrColor");
            _format = RhiFormat.R16G16B16A16_Float;
        }
        else if (stage == PostProcessStage.BeforeTonemapping)
        {
            _source = PostProcessPass.FindHdrColor(builder, includeRetro: true);
            _format = RhiFormat.R16G16B16A16_Float;
        }
        else
        {
            string sourceName = options.UseFxaaPass ? "LdrTarget"
                : options.UseInternalResolution && !options.UseTemporalUpscaling ? "PostTarget"
                : "PostToneMapped";
            _source = builder.FindTexture(sourceName);
            _format = options.UseFxaaPass || options.UseInternalResolution && !options.UseTemporalUpscaling
                ? RhiFormat.R8G8B8A8_UNorm
                : outputFormat;
            _target = options.UseFxaaPass || options.UseInternalResolution && !options.UseTemporalUpscaling
                ? builder.DeclareTransientTexture("CustomPostAfterTonemapping", CreateTargetDesc("CustomPostAfterTonemapping"))
                : builder.FindTexture("BackBuffer");
        }

        string targetName = stage switch
        {
            PostProcessStage.BeforeTemporal => "CustomPostBeforeTemporal",
            PostProcessStage.BeforeTonemapping => "CustomPostBeforeTonemapping",
            _ => "CustomPostAfterTonemapping"
        };
        if (stage != PostProcessStage.AfterTonemapping)
            _target = builder.DeclareTransientTexture(targetName, CreateTargetDesc(targetName));
        _scratch = builder.DeclareTransientTexture(_scratchName, CreateTargetDesc(_scratchName));
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        if (_depthSource.IsValid) builder.UseTexture(_depthSource, RhiResourceState.ShaderResource);
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
        builder.UseTexture(_scratch, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (_activeCount == 0) return;

        RhiTextureHandle source = ctx.GetTexture(_source);
        RhiTextureHandle output = ctx.GetTexture(_target);
        RhiTextureHandle scratch = ctx.GetTexture(_scratch);
        int ordinal = 0;
        bool outputIsShaderResource = false;
        bool scratchIsShaderResource = false;
        for (int i = 0; i < scene.PostProcessMaterials.Count; i++)
        {
            PostProcessMaterialEntry entry = scene.PostProcessMaterials[i];
            if (!IsActive(entry, stage)) continue;
            ShaderGraph graph = entry.Material.Template.Shader.Graph!;
            ShaderGraphCompilation compilation = entry.Material.Template.Shader.GraphCompilation!;

            bool outputIsTarget = ((_activeCount & 1) != 0) == ((ordinal & 1) == 0);
            RhiTextureHandle target = outputIsTarget ? output : scratch;
            RhiPipelineHandle pipeline = GetPipeline(ctx.Renderer, entry.Material.Template.Shader.Id,
                graph, compilation, _format);
            bool targetIsShaderResource = outputIsTarget ? outputIsShaderResource : scratchIsShaderResource;
            DrawFullscreen(ctx, entry.Material, entry.Weight, source, target, pipeline, targetIsShaderResource);
            source = target;
            if (outputIsTarget) outputIsShaderResource = true;
            else scratchIsShaderResource = true;
            ordinal++;
        }

        if (outputIsShaderResource)
            Transition(ctx.CommandList, output, RhiResourceState.ShaderResource, RhiResourceState.RenderTarget);
        if (scratchIsShaderResource)
            Transition(ctx.CommandList, scratch, RhiResourceState.ShaderResource, RhiResourceState.RenderTarget);
    }

    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null) => _device = renderer.RhiDevice;

    public void Dispose()
    {
        if (_device is not { } device) return;
        foreach (RhiPipelineHandle pipeline in _pipelines.Values)
            if (pipeline.IsValid) device.DestroyPipeline(pipeline);
        _pipelines.Clear();
        _device = null;
    }

    private RhiTextureDesc CreateTargetDesc(string debugName) =>
        new(options.PostWidth, options.PostHeight, _format,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: debugName);

    private RhiPipelineHandle GetPipeline(RendererSubsystem renderer, ushort shaderId, ShaderGraph graph,
        ShaderGraphCompilation compilation, RhiFormat format)
    {
        var key = (shaderId, graph.ContentHash, format);
        if (_pipelines.TryGetValue(key, out RhiPipelineHandle existing)) return existing;

        var oldKey = default((ushort ShaderId, ulong GraphContentHash, RhiFormat Format));
        bool hasOldPipeline = false;
        foreach (var candidate in _pipelines.Keys)
        {
            if (candidate.ShaderId != shaderId || candidate.Format != format) continue;
            oldKey = candidate;
            hasOldPipeline = true;
            break;
        }
        if (hasOldPipeline)
        {
            RhiPipelineHandle replaced = _pipelines[oldKey];
            _pipelines.Remove(oldKey);
            if (replaced.IsValid) _device?.DestroyPipeline(replaced);
        }

        IShaderCompiler compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required for post-process graph materials.");
        (string hlsl, string wgsl) = BuildSources(compilation);
        string shaderName = "CustomPost_" + graph.ContentHash.ToString("X16", CultureInfo.InvariantCulture);
        ShaderCompileResult vs = compiler.Compile(new ShaderCompileRequest(shaderName + "VS",
            BuiltInShaders.SelectSource(renderer.RhiDevice, hlsl, wgsl), "CustomPostVS", ShaderStage.Vertex));
        ShaderCompileResult ps = compiler.Compile(new ShaderCompileRequest(shaderName + "PS",
            BuiltInShaders.SelectSource(renderer.RhiDevice, hlsl, wgsl), "CustomPostPS", ShaderStage.Pixel));
        RhiPipelineHandle pipeline = renderer.RhiDevice.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [format],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = "CustomPostVS",
            PixelEntryPoint = "CustomPostPS",
            DebugName = shaderName
        });
        _pipelines.Add(key, pipeline);
        return pipeline;
    }

    private static (string Hlsl, string Wgsl) BuildSources(ShaderGraphCompilation compilation)
    {
        var hlsl = new StringBuilder(compilation.Hlsl.Length + 1200).Append(compilation.Hlsl);
        hlsl.Append("""

            Texture2D<float4> BindlessTex2D[] : register(t0, space1);
            SamplerState LinearClamp : register(s1, space0);
            cbuffer CustomPostConstants : register(b0, space0) { float4 MaterialCustom[4]; float4 CustomPostWeight; };
            struct CustomPostVertexOut { float4 Position : SV_Position; float2 UV : TEXCOORD0; };
            CustomPostVertexOut CustomPostVS(uint vertexId : SV_VertexID)
            {
                float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
                CustomPostVertexOut output;
                output.Position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
                output.UV = uv;
                return output;
            }
            float4 CustomPostPS(CustomPostVertexOut input) : SV_Target0
            {
                uint width, height;
                uint SceneTexIndex = asuint(CustomPostWeight.y);
                uint DepthTexIndex = asuint(CustomPostWeight.z);
                BindlessTex2D[SceneTexIndex].GetDimensions(width, height);
                float3 color = BindlessTex2D[SceneTexIndex].SampleLevel(LinearClamp, input.UV, 0.0).xyz;
                float sceneDepth = BindlessTex2D[DepthTexIndex].SampleLevel(LinearClamp, input.UV, 0.0).x;
                float3 processed = EvaluatePostProcess(color, sceneDepth, input.UV, float2(width, height),
                    MaterialCustom[0], MaterialCustom[1], MaterialCustom[2], MaterialCustom[3]);
                return float4(lerp(color, processed, CustomPostWeight.x), 1.0);
            }
            """);

        var wgsl = new StringBuilder(compilation.Wgsl.Length + 1400).Append(compilation.Wgsl);
        wgsl.Append("""

            @group(0) @binding(0) var<uniform> CustomPostConstants : array<vec4<f32>, 5>;
            @group(1) @binding(0) var SceneTexture : texture_2d<f32>;
            @group(1) @binding(1) var LinearClamp : sampler;
            @group(1) @binding(2) var SceneDepthTexture : texture_2d<f32>;
            struct CustomPostVertexOut {
                @builtin(position) Position : vec4<f32>,
                @location(0) UV : vec2<f32>,
            };
            @vertex
            fn CustomPostVS(@builtin(vertex_index) vertexId : u32) -> CustomPostVertexOut {
                let uv = vec2<f32>(f32((vertexId << 1u) & 2u), f32(vertexId & 2u));
                var output : CustomPostVertexOut;
                output.Position = vec4<f32>(uv * vec2<f32>(2.0, -2.0) + vec2<f32>(-1.0, 1.0), 0.0, 1.0);
                output.UV = uv;
                return output;
            }
            @fragment
            fn CustomPostPS(input : CustomPostVertexOut) -> @location(0) vec4<f32> {
                let dimensions = textureDimensions(SceneTexture);
                let color = textureSample(SceneTexture, LinearClamp, input.UV).xyz;
                let sceneDepth = textureSampleLevel(SceneDepthTexture, LinearClamp, input.UV, 0.0).x;
                let processed = EvaluatePostProcess(color, sceneDepth, input.UV,
                    vec2<f32>(f32(dimensions.x), f32(dimensions.y)),
                    CustomPostConstants[0], CustomPostConstants[1], CustomPostConstants[2], CustomPostConstants[3]);
                return vec4<f32>(mix(color, processed, CustomPostConstants[4].x), 1.0);
            }
            """);
        return (hlsl.ToString(), wgsl.ToString());
    }

    private void DrawFullscreen(RenderGraphContext ctx, MaterialInstance material, float weight,
        RhiTextureHandle source, RhiTextureHandle target, RhiPipelineHandle pipeline, bool targetIsShaderResource)
    {
        var commandList = ctx.CommandList;
        if (targetIsShaderResource)
            Transition(commandList, target, RhiResourceState.ShaderResource, RhiResourceState.RenderTarget);
        _targetScratch[0] = target;
        commandList.SetRenderTargets(_targetScratch);
        commandList.SetViewport(new RhiViewport(0, 0, options.PostWidth, options.PostHeight));
        commandList.SetScissor(new RhiScissorRect(0, 0, (int)options.PostWidth, (int)options.PostHeight));
        commandList.SetPipeline(pipeline);
        commandList.SetTexture(0, source);
        RhiTextureHandle depthSource = _depthSource.IsValid ? ctx.GetTexture(_depthSource) : source;
        commandList.SetTexture(1, depthSource);
        MemoryMarshal.Cast<MaterialCustomArray, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref material.CustomData, 1)).CopyTo(_constantScratch);
        _constantScratch[16] = BitConverter.SingleToUInt32Bits(weight);
        _constantScratch[17] = ctx.Renderer.RhiDevice.GetBindlessIndex(source).Index;
        _constantScratch[18] = ctx.Renderer.RhiDevice.GetBindlessIndex(depthSource).Index;
        _constantScratch[19] = 0;
        commandList.SetRootConstants(0, _constantScratch);
        commandList.DrawInstanced(3);
        Transition(commandList, target, RhiResourceState.RenderTarget, RhiResourceState.ShaderResource);
        ctx.Renderer.IncrementDrawCalls();
    }

    private static void Transition(IRhiCommandList commandList, RhiTextureHandle texture,
        RhiResourceState before, RhiResourceState after)
    {
        if (before == after) return;
        Span<RhiResourceBarrier> barriers = stackalloc RhiResourceBarrier[1];
        barriers[0] = RhiResourceBarrier.Transition(texture, before, after);
        commandList.ResourceBarrier(barriers);
    }

    private static int CountActiveMaterials(List<PostProcessMaterialEntry> entries, PostProcessStage stage)
    {
        int count = 0;
        for (int i = 0; i < entries.Count; i++)
            if (IsActive(entries[i], stage)) count++;
        return count;
    }

    private static bool IsActive(PostProcessMaterialEntry entry, PostProcessStage stage)
    {
        if (!entry.Enabled || !(entry.Weight > 0f) || entry.Stage != stage ||
            entry.Material.Template.Domain != MaterialDomain.PostProcess)
            return false;
        ShaderAsset shader = entry.Material.Template.Shader;
        return shader.Graph is { Domain: MaterialDomain.PostProcess } && shader.GraphCompilation is not null;
    }
}

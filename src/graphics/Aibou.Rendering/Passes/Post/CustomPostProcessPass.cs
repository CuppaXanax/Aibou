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
    private RhiFormat _outputFormat = outputFormat;
    private RhiDisplayOutputMode _actualOutputMode = RhiDisplayOutputMode.SdrSrgb;

    public string Name => _name;
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => stage switch
    {
        PostProcessStage.BeforeTemporal => -55,
        PostProcessStage.BeforeTonemapping => -5,
        _ => 0
    };

    public void Setup(RenderGraphBuilder builder)
    {
        _activeCount = CountActiveMaterials(scene.PostProcessMaterials, stage);
        if (_activeCount == 0)
        {
            return;
        }

        _depthSource = builder.FindTexture("SceneDepthCopy");

        if (stage == PostProcessStage.BeforeTemporal)
        {
            _source = builder.FindTexture("SsrColor");
            if (!_source.IsValid)
            {
                _source = builder.FindTexture("HdrColor");
            }

            _format = RhiFormat.R16G16B16A16_Float;
        }
        else if (stage == PostProcessStage.BeforeTonemapping)
        {
            _source = PostProcessPass.FindHdrColor(builder, includeRetro: true);
            _format = RhiFormat.R16G16B16A16_Float;
        }
        else
        {
            string sourceName = options.UseSpatialAaPass ? "LdrTarget"
                : options.UseInternalResolution && !options.UseTemporalUpscaling ? "PostTarget"
                : "PostToneMapped";
            _source = builder.FindTexture(sourceName);
            _format = options.UseSpatialAaPass || options.UseInternalResolution && !options.UseTemporalUpscaling
                ? _actualOutputMode == RhiDisplayOutputMode.SdrSrgb
                    ? RhiFormat.R8G8B8A8_UNorm
                    : RhiFormat.R16G16B16A16_Float
                : _outputFormat;
            _target = options.UseSpatialAaPass || options.UseInternalResolution && !options.UseTemporalUpscaling
                ? builder.DeclareTransientTexture("CustomPostAfterTonemapping", CreateTargetDesc("CustomPostAfterTonemapping", builder.PostWidth, builder.PostHeight))
                : builder.FindTexture("BackBuffer");
        }

        string targetName = stage switch
        {
            PostProcessStage.BeforeTemporal => "CustomPostBeforeTemporal",
            PostProcessStage.BeforeTonemapping => "CustomPostBeforeTonemapping",
            _ => "CustomPostAfterTonemapping"
        };
        if (stage != PostProcessStage.AfterTonemapping)
        {
            _target = builder.DeclareTransientTexture(targetName, CreateTargetDesc(targetName, builder.PostWidth, builder.PostHeight));
        }

        _scratch = builder.DeclareTransientTexture(_scratchName, CreateTargetDesc(_scratchName, builder.PostWidth, builder.PostHeight));
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        if (_depthSource.IsValid)
        {
            builder.UseTexture(_depthSource, RhiResourceState.ShaderResource);
        }

        builder.UseTexture(_target, RhiResourceState.RenderTarget);
        builder.UseTexture(_scratch, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (_activeCount == 0)
        {
            return;
        }

        RhiTextureHandle source = ctx.GetTexture(_source);
        RhiTextureHandle output = ctx.GetTexture(_target);
        RhiTextureHandle scratch = ctx.GetTexture(_scratch);
        int ordinal = 0;
        bool outputIsShaderResource = false;
        bool scratchIsShaderResource = false;
        for (int i = 0; i < scene.PostProcessMaterials.Count; i++)
        {
            PostProcessMaterialEntry entry = scene.PostProcessMaterials[i];
            if (!IsActive(entry, stage))
            {
                continue;
            }

            ShaderGraph graph = entry.Material.Template.Shader.Graph!;
            ShaderGraphCompilation compilation = entry.Material.Template.Shader.GraphCompilation!;

            bool outputIsTarget = ((_activeCount & 1) != 0) == ((ordinal & 1) == 0);
            RhiTextureHandle target = outputIsTarget ? output : scratch;
            RhiPipelineHandle pipeline = GetPipeline(ctx.Renderer, entry.Material.Template.Shader.Id,
                graph, compilation, _format);
            bool targetIsShaderResource = outputIsTarget ? outputIsShaderResource : scratchIsShaderResource;
            DrawFullscreen(ctx, entry.Material, entry.Weight, source, target, pipeline, targetIsShaderResource);
            source = target;
            if (outputIsTarget)
            {
                outputIsShaderResource = true;
            }
            else
            {
                scratchIsShaderResource = true;
            }

            ordinal++;
        }

        if (outputIsShaderResource)
        {
            Transition(ctx.CommandList, output, RhiResourceState.ShaderResource, RhiResourceState.RenderTarget);
        }

        if (scratchIsShaderResource)
        {
            Transition(ctx.CommandList, scratch, RhiResourceState.ShaderResource, RhiResourceState.RenderTarget);
        }
    }

    public void Initialize(RendererSubsystem renderer)
    {
        _device = renderer.RhiDevice;
        _outputFormat = renderer.RhiDevice.BackBufferFormat;
        _actualOutputMode = renderer.RhiDevice.ActualDisplayOutputMode;
    }

    public void Dispose()
    {
        if (_device is not { } device)
        {
            return;
        }

        foreach (RhiPipelineHandle pipeline in _pipelines.Values)
        {
            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }
        }

        _pipelines.Clear();
        _device = null;
    }

    private RhiTextureDesc CreateTargetDesc(string debugName, uint width, uint height) =>
        new(width, height, _format,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: debugName);

    private RhiPipelineHandle GetPipeline(RendererSubsystem renderer, ushort shaderId, ShaderGraph graph,
        ShaderGraphCompilation compilation, RhiFormat format)
    {
        var key = (shaderId, graph.ContentHash, format);
        if (_pipelines.TryGetValue(key, out RhiPipelineHandle existing))
        {
            return existing;
        }

        var oldKey = default((ushort ShaderId, ulong GraphContentHash, RhiFormat Format));
        bool hasOldPipeline = false;
        foreach (var candidate in _pipelines.Keys)
        {
            if (candidate.ShaderId != shaderId || candidate.Format != format)
            {
                continue;
            }

            oldKey = candidate;
            hasOldPipeline = true;
            break;
        }
        if (hasOldPipeline)
        {
            RhiPipelineHandle replaced = _pipelines[oldKey];
            _pipelines.Remove(oldKey);
            if (replaced.IsValid)
            {
                _device?.DestroyPipeline(replaced);
            }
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

    private static (string Hlsl, string Wgsl) BuildSources(ShaderGraphCompilation compilation) =>
        ShaderGraphCompiler.BuildPostProcessPassSources(compilation);

    private void DrawFullscreen(RenderGraphContext ctx, MaterialInstance material, float weight,
        RhiTextureHandle source, RhiTextureHandle target, RhiPipelineHandle pipeline, bool targetIsShaderResource)
    {
        var commandList = ctx.CommandList;
        if (targetIsShaderResource)
        {
            Transition(commandList, target, RhiResourceState.ShaderResource, RhiResourceState.RenderTarget);
        }

        _targetScratch[0] = target;
        commandList.SetRenderTargets(_targetScratch);
        commandList.SetViewport(new RhiViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        commandList.SetScissor(new RhiScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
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
        if (before == after)
        {
            return;
        }

        Span<RhiResourceBarrier> barriers = stackalloc RhiResourceBarrier[1];
        barriers[0] = RhiResourceBarrier.Transition(texture, before, after);
        commandList.ResourceBarrier(barriers);
    }

    private static int CountActiveMaterials(List<PostProcessMaterialEntry> entries, PostProcessStage stage)
    {
        int count = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            if (IsActive(entries[i], stage))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsActive(PostProcessMaterialEntry entry, PostProcessStage stage)
    {
        if (!entry.Enabled || !(entry.Weight > 0f) || entry.Stage != stage ||
            entry.Material.Template.Domain != MaterialDomain.PostProcess)
        {
            return false;
        }

        ShaderAsset shader = entry.Material.Template.Shader;
        return shader.Graph is { Domain: MaterialDomain.PostProcess } && shader.GraphCompilation is not null;
    }
}
